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
    sealed record Cached(string? Lrc, DateTime Saved);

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
        if (await ReadCache(file) is { } hit) return new(hit.Lrc is null ? Outcome.None : Outcome.Found, hit.Lrc);
        try
        {
            string? lrc = await Fetch(track, duration, cancel);
            await WriteCache(file, new Cached(lrc, DateTime.UtcNow));
            return new(lrc is null ? Outcome.None : Outcome.Found, lrc);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or IOException)
        {
            Log.Write("Lyrics lookup failed: " + ex.Message);
            return new(Outcome.Offline, null);
        }
    }

    async Task<string?> Fetch(Track track, double duration, CancellationToken cancel)
    {
        string title = CleanTitle(track.Title), artist = CleanArtist(track.Artist);

        // 1. Exact match on title, artist, album and duration.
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

        // 2. Search with a tidied title, then accept the closest version of the same song.
        var found = await Search($"search?track_name={Esc(title)}&artist_name={Esc(artist)}", cancel);
        if (Best(found, title, artist, duration) is { } match) return match;

        // 3. Video sites put "Artist - Title" in the title field.
        int dash = title.IndexOf(" - ", StringComparison.Ordinal);
        if (dash > 0)
        {
            string a = title[..dash].Trim(), t = title[(dash + 3)..].Trim();
            return Best(await Search($"search?track_name={Esc(t)}&artist_name={Esc(a)}", cancel), t, a, duration);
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

    static string? Best(List<Entry> entries, string title, string artist, double duration)
    {
        string t = Simplify(title), a = Simplify(artist);
        return entries
            .Where(e => !string.IsNullOrWhiteSpace(e.Synced))
            .Where(e => { var x = Simplify(CleanTitle(e.Title ?? "")); return x.Length > 0 && t.Length > 0 && (x.Contains(t) || t.Contains(x)); })
            .Where(e => { var x = Simplify(e.Artist ?? ""); return a.Length == 0 || x.Contains(a) || (x.Length > 0 && a.Contains(x)); })
            // A different length usually means a different edit, whose timing would be wrong.
            .Where(e => duration <= 0 || e.Duration is null || Math.Abs(e.Duration.Value - duration) <= 4)
            .OrderBy(e => duration > 0 && e.Duration is { } d ? Math.Abs(d - duration) : 0)
            .FirstOrDefault()?.Synced;
    }

    [GeneratedRegex(@"\s*[\(\[][^\)\]]*\b(feat|ft|with|official|video|audio|lyrics?|visuali[sz]er|remaster(ed)?|explicit|clean|hd|hq|4k|mv|m/v)\b[^\)\]]*[\)\]]", RegexOptions.IgnoreCase)]
    private static partial Regex Bracketed();
    [GeneratedRegex(@"\s+-\s+((\d{4}\s+)?remaster(ed)?(\s+\d{4})?|single version|album version|radio edit|mono|stereo|bonus track).*$", RegexOptions.IgnoreCase)]
    private static partial Regex Suffix();
    [GeneratedRegex(@"\s+(feat\.?|ft\.?)\s+.*$", RegexOptions.IgnoreCase)]
    private static partial Regex Featuring();

    internal static string CleanTitle(string s) => Featuring().Replace(Suffix().Replace(Bracketed().Replace(s, ""), ""), "").Trim();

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
