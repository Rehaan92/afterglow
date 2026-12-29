using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Afterglow.Core;

namespace Afterglow.Services;

/// <summary>Finds time-synced lyrics on LRCLIB (free, no account) and keeps them on disk.</summary>
public sealed partial class LyricsService
{
    public enum Outcome { Found, None, Offline }
    public readonly record struct Result(Outcome Outcome, string? Lrc);

    sealed record Entry(
        [property: JsonPropertyName("trackName")] string? Title,
        [property: JsonPropertyName("artistName")] string? Artist,
        [property: JsonPropertyName("duration")] double? Duration,
        [property: JsonPropertyName("syncedLyrics")] string? Synced);
    /// <param name="Picked">True since the language of the song decides between several versions.</param>
    sealed record Cached(string? Lrc, DateTime Saved, bool Picked = false);

    static readonly TimeSpan RetryMissing = TimeSpan.FromDays(3);
    readonly HttpClient _http;
    readonly string _folder;

    public LyricsService(string? folder = null, HttpMessageHandler? handler = null)
    {
        _folder = folder ?? Path.Combine(Log.DataFolder, "lyrics");
        _http = new HttpClient(handler ?? new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5), AutomaticDecompression = DecompressionMethods.All })
        {
            BaseAddress = new Uri("https://lrclib.net/api/"),
            Timeout = TimeSpan.FromSeconds(12),
        };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Afterglow/1.0");
    }

    /// <summary>What was found since the app started, newest last, so that a song that comes next or again has its words at once.</summary>
    readonly List<(Track Song, double Duration, string Lrc)> _ready = [];

    /// <summary>Words that are there already. The player may write the artist or the album differently than Spotify's list did.</summary>
    /// <param name="duration">0 when the length is not known yet.</param>
    public (string Lrc, double Duration)? Ready(Track track, double duration = 0)
    {
        string title = Simplify(track.Title);
        if (title.Length == 0) return null;
        var by = Names(track.Artist);
        for (int i = _ready.Count - 1; i >= 0; i--)
            if (_ready[i] is var r && Simplify(r.Song.Title) == title && (duration <= 0 || Math.Abs(r.Duration - duration) < 1.5) && Names(r.Song.Artist) is var names && (by.Count == 0 && names.Count == 0 || by.Intersect(names).Any())) return (r.Lrc, r.Duration);
        return null;
    }
    static List<string> Names(string artist) => [.. artist.Split([',', ';', '&']).Append(CleanArtist(artist)).Select(Simplify).Where(n => n.Length > 0).Distinct()];

    Result Keep(Track track, double duration, string? lrc)
    {
        if (lrc is null) return new(Outcome.None, null);
        if (duration > 0)
        {
            _ready.RemoveAll(r => r.Song.Key == track.Key && Math.Abs(r.Duration - duration) < 1.5);
            _ready.Add((track, duration, lrc));
            if (_ready.Count > 40) _ready.RemoveAt(0);
        }
        return new(Outcome.Found, lrc);
    }

    /// <param name="early">Gets words that are very likely right while the service is still busy with the other versions.</param>
    public async Task<Result> GetAsync(Track track, double duration, CancellationToken cancel, Action<string>? early = null)
    {
        if (duration > 0 && Ready(track, duration) is { } there) return new(Outcome.Found, there.Lrc);
        string file = Path.Combine(_folder, CacheName(track, duration));
        var hit = await ReadCache(file);
        // Lyrics saved by an older version may be a spelled-out or translated version, so those are looked up once more.
        if (hit is not null && (hit.Picked || hit.Lrc is null || !SongLanguage.IsLatin(SongLanguage.Of(hit.Lrc)))) return Keep(track, duration, hit.Lrc);
        try
        {
            var (lrc, sure) = await Fetch(track, duration, cancel, early);
            lrc ??= hit?.Lrc;
            await WriteCache(file, new Cached(lrc, DateTime.UtcNow, sure));
            return sure ? Keep(track, duration, lrc) : new(lrc is null ? Outcome.None : Outcome.Found, lrc);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or IOException)
        {
            Log.Write("Lyrics lookup failed: " + ex.Message);
            if (hit?.Lrc is { } old) return new(Outcome.Found, old);
            return new(Outcome.Offline, null);
        }
    }

    /// <summary>How long to wait for other versions when an exact match is there already.</summary>
    internal static TimeSpan Patience { get; set; } = TimeSpan.FromSeconds(3);
    /// <summary>The service sometimes lets a question hang. After this it is asked once more, and the first answer counts.</summary>
    internal static TimeSpan Hanging { get; set; } = TimeSpan.FromSeconds(2.5);
    /// <summary>How long an exact match waits for the other versions before it is shown.</summary>
    internal static TimeSpan Glance { get; set; } = TimeSpan.FromSeconds(0.7);

    /// <summary>The text of the answer, or null when the service knows nothing.</summary>
    async Task<string?> Ask(string url, CancellationToken cancel)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        async Task<string?> Once()
        {
            using var response = await _http.GetAsync(url, stop.Token);
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest) return null;
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsStringAsync(stop.Token);
        }
        var first = Once();
        Quiet(first);
        try
        {
            if (await Task.WhenAny(first, Task.Delay(Hanging, stop.Token)) == first) return await first;
            cancel.ThrowIfCancellationRequested();
            var second = Once();
            Quiet(second);
            var one = await Task.WhenAny(first, second);
            // One that failed says nothing as long as the other can still answer.
            return await (one.IsCompletedSuccessfully ? one : one == first ? second : first);
        }
        finally { stop.Cancel(); }
    }

    static void Quiet(Task t) => t.ContinueWith(x => x.Exception, TaskContinuationOptions.OnlyOnFaulted);

    /// <returns>The lyrics, and whether the other versions could be compared.</returns>
    async Task<(string? Lrc, bool Sure)> Fetch(Track track, double duration, CancellationToken cancel, Action<string>? early)
    {
        string title = CleanTitle(track.Title), artist = CleanArtist(track.Artist);
        var versions = new List<SongLanguage.Version>();
        bool sure = true;

        // Both at once: the exact match on title, artist, album and duration, and all versions with this title.
        var search = Search($"search?track_name={Esc(title)}&artist_name={Esc(artist)}", cancel);
        var match = Exact(track, duration, cancel);
        Quiet(search);
        Quiet(match);
        string? exact = null;
        await Task.WhenAny(match, search);
        // When the other versions are there first, they do not wait long for the exact one.
        if (!match.IsCompletedSuccessfully && search.IsCompletedSuccessfully && Fitting(search.Result, title, track.Artist, duration).Any())
            try { exact = await match.WaitAsync(Glance, cancel); }
            catch (Exception ex) when (ex is HttpRequestException or TimeoutException or JsonException || ex is OperationCanceledException && !cancel.IsCancellationRequested) { sure = false; }
        else exact = await match;
        if (exact is not null)
        {
            versions.Add(new(exact, 0, true));
            if (early is not null && !search.IsCompleted && SongLanguage.Of(exact) != SongLanguage.Spelled && await Task.WhenAny(search, Task.Delay(Glance, cancel)) != search && !cancel.IsCancellationRequested) early(exact);
        }
        try { versions.AddRange(Fitting(await (versions.Count > 0 ? search.WaitAsync(Patience, cancel) : search), title, track.Artist, duration)); }
        catch (Exception ex) when (versions.Count > 0 && ex is HttpRequestException or TimeoutException or JsonException || versions.Count > 0 && ex is OperationCanceledException && !cancel.IsCancellationRequested) { sure = false; }

        // Only spelled in Latin letters? A search gives twenty answers at most, so look closer for the song's own letters.
        if (sure && versions.Count > 0 && versions.All(v => SongLanguage.IsLatin(SongLanguage.Of(v.Lrc))) && versions.Any(v => SongLanguage.Of(v.Lrc) == SongLanguage.Spelled))
            foreach (string more in new[] { From().Match(track.Title) is { Success: true } film ? film.Groups[1].Value : CleanAlbum(track.Album), artist }.Where(m => m.Length > 0 && !m.Equals(title, StringComparison.OrdinalIgnoreCase)).Distinct())
            {
                try { versions.AddRange(Fitting(await Search($"search?q={Esc(title + " " + more)}", cancel), title, track.Artist, duration)); }
                catch (Exception ex) when (ex is HttpRequestException or JsonException || ex is OperationCanceledException && !cancel.IsCancellationRequested) { sure = false; break; }
                if (versions.Any(v => !SongLanguage.IsLatin(SongLanguage.Of(v.Lrc)))) break;
            }
        if (versions.Count > 0) return (SongLanguage.Pick(versions, track.Title, track.Artist), sure);

        // Video sites put "Artist - Title" in the title field.
        int dash = title.IndexOf(" - ", StringComparison.Ordinal);
        if (dash > 0)
        {
            string a = title[..dash].Trim(), t = title[(dash + 3)..].Trim();
            versions.AddRange(Fitting(await Search($"search?track_name={Esc(t)}&artist_name={Esc(a)}", cancel), t, a, duration));
        }
        return (SongLanguage.Pick(versions, title, artist), true);
    }

    async Task<string?> Exact(Track track, double duration, CancellationToken cancel)
    {
        if (duration > 0 && track.Artist.Length > 0)
        {
            var url = $"get?track_name={Esc(track.Title)}&artist_name={Esc(track.Artist)}&album_name={Esc(track.Album)}&duration={Math.Round(duration)}";
            if (await Ask(url, cancel) is { } text && JsonSerializer.Deserialize<Entry>(text)?.Synced is { } synced && !string.IsNullOrWhiteSpace(synced)) return synced;
        }

        return null;
    }

    async Task<List<Entry>> Search(string url, CancellationToken cancel)
    {
        if (await Ask(url, cancel) is not { } text) return [];
        // It can be half a megabyte, which must not hold up the moving words.
        return await Task.Run(() => JsonSerializer.Deserialize<List<Entry>>(text), cancel) ?? [];
    }

    /// <summary>The versions that are really of this song.</summary>
    static IEnumerable<SongLanguage.Version> Fitting(List<Entry> entries, string title, string artist, double duration)
    {
        string t = Simplify(title);
        // One of several artists is enough: a film song may be listed under its composer or its singer.
        var names = artist.Split([',', ';', '&']).Append(CleanArtist(artist)).Select(Simplify).Where(n => n.Length > 0).Distinct().ToList();
        var fit = entries
            .Where(e => !string.IsNullOrWhiteSpace(e.Synced))
            .Where(e => { var x = Simplify(CleanTitle(e.Title ?? "")); return x.Length > 0 && t.Length > 0 && (x.Contains(t) || t.Contains(x)); })
            .Where(e => { var x = Simplify(e.Artist ?? ""); return names.Count == 0 || names.Any(a => x.Contains(a) || (x.Length > 0 && a.Contains(x))); })
            // A different length usually means a different edit, whose timing would be wrong.
            .Where(e => duration <= 0 || e.Duration is null || Math.Abs(e.Duration.Value - duration) <= 4)
            .ToList();
        // Some say themselves that they are not the original.
        var plain = fit.Where(e => !Changed().IsMatch(e.Title ?? "")).ToList();
        return (plain.Count > 0 ? plain : fit).Select(e => new SongLanguage.Version(e.Synced!, duration > 0 && e.Duration is { } d ? Math.Abs(d - duration) : 0));
    }

    [GeneratedRegex(@"\s*[\(\[][^\)\]]*\b(feat|ft|with|official|video|audio|lyrics?|visuali[sz]er|remaster(ed)?|explicit|clean|hd|hq|4k|mv|m/v)\b[^\)\]]*[\)\]]", RegexOptions.IgnoreCase)]
    private static partial Regex Bracketed();
    [GeneratedRegex("""\s*[\(\[]\s*from\s+["'\u201C\u2018]([^"\u201D\u2019]+?)["'\u201D\u2019]?\s*[\)\]]""", RegexOptions.IgnoreCase)]
    private static partial Regex From();
    [GeneratedRegex(@"\b(romani[sz]ed|romaji|transliterat\w*|translat\w*)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Changed();
    [GeneratedRegex(@"\s+-\s+((\d{4}\s+)?remaster(ed)?(\s+\d{4})?|single version|album version|radio edit|mono|stereo|bonus track).*$", RegexOptions.IgnoreCase)]
    private static partial Regex Suffix();
    [GeneratedRegex(@"\s+(feat\.?|ft\.?)\s+.*$", RegexOptions.IgnoreCase)]
    private static partial Regex Featuring();

    internal static string CleanTitle(string s) => Featuring().Replace(Suffix().Replace(Bracketed().Replace(From().Replace(s, ""), ""), ""), "").Trim();

    /// <summary>"Film (Original Motion Picture Soundtrack)" is just "Film".</summary>
    internal static string CleanAlbum(string s) => Regex.Replace(s, @"\s*[\(\[].*$|\s+-\s+(single|ep)$", "", RegexOptions.IgnoreCase).Trim();

    internal static string CleanArtist(string s)
    {
        s = Featuring().Replace(s, "").Trim();
        if (s.EndsWith(" - Topic", StringComparison.OrdinalIgnoreCase)) s = s[..^8];
        if (s.EndsWith("VEVO", StringComparison.Ordinal)) s = s[..^4];
        int comma = s.IndexOfAny([',', ';']);
        return (comma > 0 ? s[..comma] : s).Trim();
    }

    static string Simplify(string s) =>
        new(s.Normalize(NormalizationForm.FormD).Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    static string Esc(string s) => Uri.EscapeDataString(s);

    static string CacheName(Track t, double duration)
    {
        var id = $"{t.Key}|{t.Album.ToLowerInvariant()}|{Math.Round(duration)}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id)))[..32] + ".json";
    }

    static async Task<Cached?> ReadCache(string file)
    {
        try
        {
            if (!File.Exists(file)) return null;
            var c = JsonSerializer.Deserialize<Cached>(await File.ReadAllTextAsync(file));
            // "No lyrics" is only remembered for a few days: people add new ones all the time.
            return c is null || (c.Lrc is null && DateTime.UtcNow - c.Saved > RetryMissing) ? null : c;
        }
        catch { return null; }
    }

    async Task WriteCache(string file, Cached entry)
    {
        try
        {
            Directory.CreateDirectory(_folder);
            await File.WriteAllTextAsync(file, JsonSerializer.Serialize(entry));
        }
        catch (Exception ex) { Log.Write("Lyrics cache", ex); }
    }
}
