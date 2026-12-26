using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Media.Imaging;

namespace Afterglow.Services;

/// <summary>
/// Reads the queue of the user's own Spotify account. The login happens on Spotify's page in the user's browser (Authorization Code with PKCE);
/// Afterglow never sees a password. It only gets a key that can read what plays, which is kept encrypted for this Windows user.
/// </summary>
/// <param name="folder">Null keeps the key in memory only.</param>
public sealed class Spotify(string? folder, HttpMessageHandler? net = null, Action<string>? browse = null)
{
    public sealed record Song(string Title, string Artist, BitmapSource? Cover);
    public sealed record Answer(Song? Playing, IReadOnlyList<Song> Next);
    sealed class Keys { public string ClientId { get; set; } = ""; public string Access { get; set; } = ""; public string Refresh { get; set; } = ""; public DateTime Until { get; set; } }

    /// <summary>What the user enters in Spotify's dashboard. With PKCE Spotify accepts any port of this PC, so the real one is picked freely.</summary>
    public const string RedirectUri = "http://127.0.0.1:8000/callback";
    const string Scope = "user-read-playback-state user-read-currently-playing";
    static readonly TimeSpan Patience = TimeSpan.FromMinutes(5);

    readonly HttpClient _http = new(net ?? new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(15) };
    readonly Dictionary<string, BitmapSource?> _covers = [];
    readonly SemaphoreSlim _refreshing = new(1);
    Keys? _keys = Load(folder);
    DateTime _waitUntil;
    CancellationTokenSource? _login;

    public bool Connected => _keys is not null;
    public bool Waiting => _login is not null;
    /// <summary>What went wrong last, in words for the user; null when all is well.</summary>
    public string? Problem { get; private set; }
    /// <summary>Raised on the thread that called.</summary>
    public event Action? Changed;

    /// <summary>A Client ID is 32 letters and digits. It is no secret.</summary>
    public static bool IsClientId(string? id) => id is { Length: 32 } && id.All(char.IsAsciiLetterOrDigit);

    /// <summary>Opens Spotify's login in the browser and waits for the answer.</summary>
    public async Task ConnectAsync(string clientId)
    {
        clientId = clientId.Trim();
        if (!IsClientId(clientId)) { Say("That is not a Client ID. It has 32 letters and digits."); return; }
        _login?.Cancel();
        using var stop = _login = new CancellationTokenSource(Patience);
        Say(null);
        // Only this PC can reach this address, and it is open only during the login.
        var listener = new TcpListener(IPAddress.Loopback, 0);
        try
        {
            listener.Start();
            string redirect = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/callback", verifier = Random(64), state = Random(24);
            string challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
            string page = "https://accounts.spotify.com/authorize?" + Form(("client_id", clientId), ("response_type", "code"), ("redirect_uri", redirect), ("state", state), ("scope", Scope), ("code_challenge_method", "S256"), ("code_challenge", challenge));
            if (browse is not null) browse(page); else Process.Start(new ProcessStartInfo(page) { UseShellExecute = true });
            string? code = await Listen(listener, state, stop.Token);
            if (code is null) { Say("Spotify did not get your permission, so nothing is connected."); return; }
            var made = await Token(clientId, "", ("grant_type", "authorization_code"), ("code", code), ("redirect_uri", redirect), ("client_id", clientId), ("code_verifier", verifier));
            if (made is null) { Say("Spotify refused the login. Check the Client ID and the redirect address."); return; }
            Keep(made);
            Say(null);
        }
        catch (OperationCanceledException) { if (_login == stop) Say("The login took too long. Try again."); }
        catch (Exception ex) when (ex is HttpRequestException or SocketException or IOException or System.ComponentModel.Win32Exception) { Log.Write("Spotify login: " + ex.Message); Say("Spotify could not be reached. Check your internet connection."); }
        finally
        {
            listener.Stop();
            if (_login == stop) { _login = null; Changed?.Invoke(); }
        }
    }

    public void Disconnect()
    {
        _login?.Cancel();
        _keys = null;
        _covers.Clear();
        try { if (folder is not null) File.Delete(FileOf(folder)); } catch (Exception ex) { Log.Write("Spotify", ex); }
        Say(null);
    }

    void Say(string? problem) { Problem = problem; Changed?.Invoke(); }

    /// <summary>Answers the browser when Spotify sends it back here. Anything that does not carry our state is ignored.</summary>
    static async Task<string?> Listen(TcpListener listener, string state, CancellationToken stop)
    {
        while (true)
        {
            using var client = await listener.AcceptTcpClientAsync(stop);
            try
            {
                using var short_ = CancellationTokenSource.CreateLinkedTokenSource(stop);
                short_.CancelAfter(5000);
                var stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII, false, 4096, true);
                string? first = await reader.ReadLineAsync(short_.Token);
                for (string? l = first; !string.IsNullOrEmpty(l);) l = await reader.ReadLineAsync(short_.Token);
                var parts = (first ?? "").Split(' ');
                var query = new Dictionary<string, string>();
                bool ours = parts.Length >= 2 && parts[0] == "GET" && parts[1].StartsWith("/callback?", StringComparison.Ordinal);
                if (ours)
                    foreach (var pair in parts[1][10..].Split('&'))
                        if (pair.Split('=', 2) is [var k, var v]) query[k] = Uri.UnescapeDataString(v.Replace('+', ' '));
                ours &= query.GetValueOrDefault("state") is { } s && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(s), Encoding.UTF8.GetBytes(state));
                string? code = ours ? query.GetValueOrDefault("code") : null;
                string text = !ours ? "Not found" : code is not null ? "Afterglow is connected to Spotify. You can close this page." : "Afterglow was not connected. You can close this page.";
                string html = $"<!doctype html><meta charset=utf-8><title>Afterglow</title><body style=\"background:#0c0b11;color:#fff;font:20px Segoe UI,sans-serif;display:grid;place-items:center;height:90vh\"><p>{text}</p>";
                await stream.WriteAsync(Encoding.UTF8.GetBytes($"HTTP/1.1 {(ours ? "200 OK" : "404 Not Found")}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {Encoding.UTF8.GetByteCount(html)}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n{html}"), short_.Token);
                if (ours) return code;
            }
            catch (Exception ex) when (ex is IOException or UriFormatException || ex is OperationCanceledException && !stop.IsCancellationRequested) { }
        }
    }

    /// <summary>What plays and what comes next, or null when that is not known.</summary>
    public async Task<Answer?> QueueAsync()
    {
        if (_keys is null || DateTime.UtcNow < _waitUntil) return null;
        if (_keys.Until < DateTime.UtcNow.AddMinutes(1) && !await Renew()) return null;
        var reply = await Get();
        if (reply.StatusCode == HttpStatusCode.Unauthorized) { reply.Dispose(); if (!await Renew()) return null; reply = await Get(); }
        using (reply)
        {
            if (reply.StatusCode == HttpStatusCode.TooManyRequests)
            {
                _waitUntil = DateTime.UtcNow + (reply.Headers.RetryAfter?.Delta is { } d ? TimeSpan.FromSeconds(Math.Clamp(d.TotalSeconds, 5, 3600)) : TimeSpan.FromMinutes(2));
                return null;
            }
            if (reply.StatusCode == HttpStatusCode.Forbidden) { _waitUntil = DateTime.UtcNow.AddMinutes(10); Say("Spotify does not let this account read the queue. That needs Spotify Premium."); return null; }
            if (reply.StatusCode != HttpStatusCode.OK) return null;
            if (Problem is not null) Say(null);
            using var json = JsonDocument.Parse(await reply.Content.ReadAsStringAsync());
            var playing = json.RootElement.TryGetProperty("currently_playing", out var now) ? await Read(now, false) : null;
            var next = new List<Song>();
            if (json.RootElement.TryGetProperty("queue", out var queue) && queue.ValueKind == JsonValueKind.Array)
                foreach (var q in queue.EnumerateArray().Take(6)) if (await Read(q, true) is { } song) next.Add(song);
            return new Answer(playing, next);
        }
    }

    async Task<HttpResponseMessage> Get()
    {
        using var ask = new HttpRequestMessage(HttpMethod.Get, "https://api.spotify.com/v1/me/player/queue");
        ask.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _keys?.Access);
        return await _http.SendAsync(ask);
    }

    /// <summary>A song or an episode of a podcast.</summary>
    async Task<Song?> Read(JsonElement e, bool cover)
    {
        static string? Text(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        if (Text(e, "name") is not { Length: > 0 } title) return null;
        string artist = e.TryGetProperty("artists", out var artists) && artists.ValueKind == JsonValueKind.Array ? string.Join(", ", artists.EnumerateArray().Select(a => Text(a, "name")).OfType<string>()) : e.TryGetProperty("show", out var show) ? Text(show, "name") ?? "" : "";
        if (!cover) return new Song(title, artist, null);
        var owner = e.TryGetProperty("album", out var album) ? album : e;
        string? url = null;
        // The smallest picture that is still sharp enough
        if (owner.ValueKind == JsonValueKind.Object && owner.TryGetProperty("images", out var images) && images.ValueKind == JsonValueKind.Array)
            url = images.EnumerateArray().Select(i => (Url: Text(i, "url"), Width: i.TryGetProperty("width", out var w) && w.ValueKind == JsonValueKind.Number ? w.GetInt32() : 300)).Where(i => i.Url is not null).OrderBy(i => i.Width < 100 ? 10000 - i.Width : i.Width).Select(i => i.Url).FirstOrDefault();
        return new Song(title, artist, url is null ? null : await Cover(url));
    }

    async Task<BitmapSource?> Cover(string url)
    {
        if (_covers.TryGetValue(url, out var there)) return there;
        // Pictures only ever come from Spotify's own servers.
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != "https" || !(u.Host.EndsWith(".scdn.co") || u.Host.EndsWith(".spotifycdn.com"))) return null;
        BitmapSource? made = null;
        try
        {
            using var reply = await _http.GetAsync(u);
            if (reply.IsSuccessStatusCode && reply.Content.Headers.ContentLength is null or < 2_000_000)
            {
                var bytes = await reply.Content.ReadAsByteArrayAsync();
                var b = new BitmapImage();
                b.BeginInit();
                (b.CacheOption, b.CreateOptions, b.DecodePixelWidth, b.StreamSource) = (BitmapCacheOption.OnLoad, BitmapCreateOptions.IgnoreColorProfile, 128, new MemoryStream(bytes));
                b.EndInit();
                b.Freeze();
                made = b;
            }
        }
        catch (Exception ex) { Log.Write("Spotify cover: " + ex.Message); return null; }
        if (_covers.Count > 60) _covers.Clear();
        return _covers[url] = made;
    }

    // ---- keys ----

    async Task<bool> Renew()
    {
        await _refreshing.WaitAsync();
        try
        {
            if (_keys is not { } old) return false;
            // Someone else has just done it.
            if (DateTime.UtcNow - _renewed < TimeSpan.FromSeconds(10)) return true;
            var made = await Token(old.ClientId, old.Refresh, ("grant_type", "refresh_token"), ("refresh_token", old.Refresh), ("client_id", old.ClientId));
            if (_keys != old) return _keys is not null;
            if (made is null)
            {
                // The permission was taken back, or it has expired.
                Disconnect();
                Say("Spotify asks you to connect again.");
                return false;
            }
            _renewed = DateTime.UtcNow;
            Keep(made);
            return true;
        }
        finally { _refreshing.Release(); }
    }
    DateTime _renewed;

    /// <summary>Null when Spotify says no. A connection that fails throws.</summary>
    async Task<Keys?> Token(string clientId, string refresh, params (string, string)[] fields)
    {
        using var reply = await _http.PostAsync("https://accounts.spotify.com/api/token", new FormUrlEncodedContent(fields.Select(f => new KeyValuePair<string, string>(f.Item1, f.Item2))));
        if ((int)reply.StatusCode is >= 400 and < 500 and not 429) { Log.Write($"Spotify answered {(int)reply.StatusCode} to the login"); return null; }
        reply.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await reply.Content.ReadAsStringAsync());
        var root = json.RootElement;
        return new Keys
        {
            ClientId = clientId, Access = root.GetProperty("access_token").GetString()!, Until = DateTime.UtcNow.AddSeconds(root.GetProperty("expires_in").GetInt32()),
            Refresh = root.TryGetProperty("refresh_token", out var r) && r.GetString() is { Length: > 0 } next ? next : refresh,
        };
    }

    void Keep(Keys keys)
    {
        _keys = keys;
        if (folder is null) return;
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(FileOf(folder), ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(keys), null, DataProtectionScope.CurrentUser));
        }
        catch (Exception ex) { Log.Write("Spotify", ex); }
    }

    static Keys? Load(string? folder)
    {
        try
        {
            if (folder is null || !File.Exists(FileOf(folder))) return null;
            return JsonSerializer.Deserialize<Keys>(ProtectedData.Unprotect(File.ReadAllBytes(FileOf(folder)), null, DataProtectionScope.CurrentUser)) is { Refresh.Length: > 0 } k ? k : null;
        }
        catch (Exception ex) { Log.Write("Spotify", ex); return null; }
    }

    static string FileOf(string folder) => Path.Combine(folder, "spotify.bin");
    static string Base64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    static string Random(int bytes) => Base64Url(RandomNumberGenerator.GetBytes(bytes))[..Math.Min(bytes * 4 / 3, 128)];
    static string Form(params (string, string)[] fields) => string.Join("&", fields.Select(f => $"{f.Item1}={Uri.EscapeDataString(f.Item2)}"));
}
