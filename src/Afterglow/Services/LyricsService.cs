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
        _http = new HttpClient(handler ?? new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
        {
            BaseAddress = new Uri("https://lrclib.net/api/"),
            Timeout = TimeSpan.FromSeconds(12),
        };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Afterglow/1.0");
    }

    public async Task<Result> GetAsync(Track track, double duration, CancellationToken cancel)
    {
        string file = Path.Combine(_folder, CacheName(track, duration));
        var hit = await ReadCache(file);
        // Lyrics saved by an older version may be a spelled-out or translated version, so those are looked up once more.
        if (hit is not null && (hit.Picked || hit.Lrc is null || !SongLanguage.IsLatin(SongLanguage.Of(hit.Lrc)))) return new(hit.Lrc is null ? Outcome.None : Outcome.Found, hit.Lrc);
        try
        {
            var (lrc, sure) = await Fetch(track, duration, cancel);
            lrc ??= hit?.Lrc;
            await WriteCache(file, new Cached(lrc, DateTime.UtcNow, sure));
            return new(lrc is null ? Outcome.None : Outcome.Found, lrc);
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

    /// <returns>The lyrics, and whether the other versions could be compared.</returns>
    async Task<(string? Lrc, bool Sure)> Fetch(Track track, double duration, CancellationToken cancel)
    {
        string title = CleanTitle(track.Title), artist = CleanArtist(track.Artist);
        var versions = new List<SongLanguage.Version>();
        bool sure = true;

        // Both at once: the exact match on title, artist, album and duration, and all versions with this title.
        var search = Search($"search?track_name={Esc(title)}&artist_name={Esc(artist)}", cancel);
        _ = search.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted);
        if (await Exact(track, duration, cancel) is { } exact) versions.Add(new(exact, 0, true));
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
            using var response = await _http.GetAsync(url, cancel);
            if (response.StatusCode != HttpStatusCode.NotFound && response.StatusCode != HttpStatusCode.BadRequest)
            {
                response.EnsureSuccessStatusCode();
                var entry = JsonSerializer.Deserialize<Entry>(await response.Content.ReadAsStringAsync(cancel));
                if (!string.IsNullOrWhiteSpace(entry?.Synced)) return entry.Synced;
            }
        }

        return null;
    }

    async Task<List<Entry>> Search(string url, CancellationToken cancel)
    {
        using var response = await _http.GetAsync(url, cancel);
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest) return [];
        response.EnsureSuccessStatusCode();
        return JsonSerializer.Deserialize<List<Entry>>(await response.Content.ReadAsStringAsync(cancel)) ?? [];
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
