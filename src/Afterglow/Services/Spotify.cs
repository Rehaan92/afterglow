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
/// Reads the queue of the user's own Spotify account, finds songs and plays the one the user chooses. The login happens on Spotify's page in the user's browser (Authorization Code with PKCE);
/// Afterglow never sees a password. It only gets a key that can read and change what plays, which is kept encrypted for this Windows user.
/// </summary>
/// <param name="folder">Null keeps the key in memory only.</param>
public sealed class Spotify(string? folder, HttpMessageHandler? net = null, Action<string>? browse = null)
{
    /// <param name="Uri">Spotify's own name for the song.</param>
    public sealed record Song(string Title, string Artist, BitmapSource? Cover, string? Uri = null)
    {
        /// <summary>Where the cover is, for a song that was read without it.</summary>
        public string? Picture { get; init; }
    }
    public sealed record Answer(Song? Playing, IReadOnlyList<Song> Next);
    sealed class Keys { public string ClientId { get; set; } = ""; public string Access { get; set; } = ""; public string Refresh { get; set; } = ""; public DateTime Until { get; set; } /* What the user allowed; empty in keys from before songs could be chosen. */ public string Scope { get; set; } = ""; }

    /// <summary>What the user enters in Spotify's dashboard. With PKCE Spotify accepts any port of this PC, so the real one is picked freely.</summary>
    public const string RedirectUri = "http://127.0.0.1:8000/callback";
    const string MayPlay = "user-modify-playback-state", Scope = "user-read-playback-state user-read-currently-playing " + MayPlay;
    internal const string Again = "To choose songs here, connect Spotify once more.", NoPlayer = "Open Spotify on this PC and press Play there once, then choose the song again.", Offline = "Spotify could not be reached. Check your internet connection.";
    static readonly TimeSpan Patience = TimeSpan.FromMinutes(5);

    readonly HttpClient _http = new(net ?? new SocketsHttpHandler { AllowAutoRedirect = false, PooledConnectionIdleTimeout = TimeSpan.FromMinutes(10) }) { Timeout = TimeSpan.FromSeconds(15) };
    readonly Dictionary<string, BitmapSource?> _covers = [];
    readonly SemaphoreSlim _refreshing = new(1);
    Keys? _keys = Load(folder);
    readonly Dictionary<string, IReadOnlyList<Song>> _found = [];
    /// <summary>Spotify asked for a pause; and the same for the queue only.</summary>
    DateTime _waitUntil, _queueUntil;
    CancellationTokenSource? _login;

    public bool Connected => _keys is not null;
    /// <summary>Whether the user has allowed Afterglow to change what plays.</summary>
    public bool CanPlay => _keys?.Scope.Split(' ').Contains(MayPlay) == true;
    /// <summary>The Client ID of the connection there is, for connecting once more.</summary>
    public string? ClientId => _keys?.ClientId;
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
            (_waitUntil, _queueUntil) = (default, default);
            Say(null);
        }
        catch (OperationCanceledException) { if (_login == stop) Say("The login took too long. Try again."); }
        catch (Exception ex) when (ex is HttpRequestException or SocketException or IOException or System.ComponentModel.Win32Exception) { Log.Write("Spotify login: " + ex.Message); Say(Offline); }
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
        _found.Clear();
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
    public async Task<Answer?> QueueAsync(int most = 6)
    {
        if (DateTime.UtcNow < _queueUntil || await Send(HttpMethod.Get, "me/player/queue") is not { } reply) return null;
        using (reply)
        {
            if (reply.StatusCode == HttpStatusCode.Forbidden) { _queueUntil = DateTime.UtcNow.AddMinutes(10); Say("Spotify does not let this account read the queue. That needs Spotify Premium."); return null; }
            if (reply.StatusCode != HttpStatusCode.OK) return null;
            if (Problem is not null) Say(null);
            using var json = JsonDocument.Parse(await reply.Content.ReadAsStringAsync());
            var playing = json.RootElement.TryGetProperty("currently_playing", out var now) ? await Read(now, false) : null;
            return new Answer(playing, json.RootElement.TryGetProperty("queue", out var queue) ? await Songs(queue, most, true) : []);
        }
    }

    async Task<IReadOnlyList<Song>> Songs(JsonElement list, int most, bool covers) =>
        list.ValueKind == JsonValueKind.Array ? (await Task.WhenAll(list.EnumerateArray().Take(most).Select(e => Read(e, covers)))).OfType<Song>().ToList() : [];

    /// <summary>Asks Spotify, with a fresh key when the old one has run out. Null when there is no connection, or Spotify wants a pause.</summary>
    async Task<HttpResponseMessage?> Send(HttpMethod method, string path, object? body = null)
    {
        if (_keys is null || DateTime.UtcNow < _waitUntil) return null;
        if (_keys.Until < DateTime.UtcNow.AddMinutes(1) && !await Renew()) return null;
        async Task<HttpResponseMessage> Once()
        {
            using var ask = new HttpRequestMessage(method, "https://api.spotify.com/v1/" + path);
            ask.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _keys?.Access);
            // Spotify wants a length also when there is nothing to send.
            if (method != HttpMethod.Get) ask.Content = new StringContent(body is null ? "" : JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
            return await _http.SendAsync(ask);
        }
        var reply = await Once();
        if (reply.StatusCode == HttpStatusCode.Unauthorized) { reply.Dispose(); if (!await Renew()) return null; reply = await Once(); }
        if (reply.StatusCode != HttpStatusCode.TooManyRequests) return reply;
        _waitUntil = DateTime.UtcNow + (reply.Headers.RetryAfter?.Delta is { } d ? TimeSpan.FromSeconds(Math.Clamp(d.TotalSeconds, 5, 3600)) : TimeSpan.FromMinutes(2));
        reply.Dispose();
        return null;
    }

    // ---- choosing a song ----

    /// <summary>Songs that fit the words, best first. Problem says in words for the user why there are none.</summary>
    public async Task<(IReadOnlyList<Song> Songs, string? Problem)> SearchAsync(string words)
    {
        words = string.Join(' ', words.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (words.Length == 0) return ([], null);
        if (words.Length > 200) words = words[..200];
        // Spotify counts every search, so the same one is not sent twice.
        if (_found.TryGetValue(words.ToLowerInvariant(), out var there)) return (there, null);
        return await Try<(IReadOnlyList<Song>, string?)>(async () =>
        {
            // Ten is the most that Spotify gives at once.
            using var reply = await Send(HttpMethod.Get, "search?" + Form(("q", words), ("type", "track"), ("limit", "10")));
            if (await Trouble(reply) is { } problem) return ([], problem);
            using var json = JsonDocument.Parse(await reply!.Content.ReadAsStringAsync());
            var songs = json.RootElement.TryGetProperty("tracks", out var t) && t.TryGetProperty("items", out var items) ? await Songs(items, 10, true) : [];
            if (_found.Count > 40) _found.Clear();
            return (_found[words.ToLowerInvariant()] = songs, null);
        }, p => ([], p));
    }

    /// <summary>Ten songs that fit the words, from any place in the results. The covers are left out: see PaintAsync.</summary>
    public Task<(IReadOnlyList<Song> Songs, string? Problem)> FindAsync(string words, int from) => Try<(IReadOnlyList<Song>, string?)>(async () =>
    {
        using var reply = await Send(HttpMethod.Get, "search?" + Form(("q", words), ("type", "track"), ("limit", "10"), ("offset", from.ToString(System.Globalization.CultureInfo.InvariantCulture))));
        if (await Trouble(reply) is { } problem) return ([], problem);
        using var json = JsonDocument.Parse(await reply!.Content.ReadAsStringAsync());
        return (json.RootElement.TryGetProperty("tracks", out var t) && t.TryGetProperty("items", out var items) ? await Songs(items, 10, false) : [], null);
    }, p => ([], p));

    public async Task<BitmapSource?> PaintAsync(Song song) => song.Cover ?? (song.Picture is { } url ? await Cover(url) : null);

    /// <summary>Plays these songs one after another, instead of what plays now. Returns what went wrong in words for the user, or null.</summary>
    public Task<string?> PlayAllAsync(IReadOnlyList<Song> songs) => Try(async () =>
    {
        if (!CanPlay) return Again;
        string[] uris = [.. songs.Select(s => s.Uri).Where(CanAsk).OfType<string>()];
        if (uris.Length == 0) return "Spotify found no songs.";
        string? problem = await Do(HttpMethod.Put, "me/player/play", new { uris });
        return problem == NoPlayer ? await Start(uris) : problem;
    }, p => p);

    /// <summary>Puts a song behind the ones that were added before.</summary>
    public Task<string?> AddAsync(Song song) => Try(async () =>
        !CanPlay ? Again : !CanAsk(song.Uri) ? "Spotify can't play that." : await Do(HttpMethod.Post, "me/player/queue?uri=" + Uri.EscapeDataString(song.Uri!)), p => p);

    /// <summary>Plays a song now, and lets what was going to come next follow it. Returns what went wrong in words for the user, or null.</summary>
    /// <param name="ahead">It was chosen from the songs to come, so Spotify goes forward to it.</param>
    public Task<string?> PlayAsync(Song song, bool ahead) => Try(async () =>
    {
        if (!CanPlay) return Again;
        if (song.Uri is null)
        {
            // A song from the list on this PC, which only knows its name.
            var (songs, problem) = await SearchAsync($"{song.Title} {song.Artist}");
            if (problem is not null) return problem;
            if (songs.FirstOrDefault(s => Alike(s, song)) is not { } match) return $"Spotify has no song \u201C{song.Title}\u201D by {(song.Artist.Length > 0 ? song.Artist : "this artist")}.";
            (song, ahead) = (match, false);
        }
        var before = await Coming();
        int at = Place(before, song);
        if (ahead && at >= 0 || at == 0) return await Forward(at + 1);
        // Files on the user's PC and the like can be skipped to, but not asked for.
        if (!CanAsk(song.Uri)) return "That song is not in the queue any more.";

        // Behind the current song and then one forward: that way the playlist that is playing goes on afterwards.
        if (await Do(HttpMethod.Post, "me/player/queue?uri=" + Uri.EscapeDataString(song.Uri!)) is { } refused)
            return refused == NoPlayer ? await Start(song.Uri!) : refused;
        var now = before;
        int place = -1;
        for (int i = 0; i < 5 && place < 0; i++)
        {
            await Task.Delay(i == 0 ? Pause / 2 : Pause);
            now = await Coming();
            place = Place(now, song);
            // Spotify may not have noticed yet.
            if (at >= 0 && place >= at) place = -1;
        }
        if (place == 0) return await Forward(1);
        // Songs that the user has queued come first. They stay queued, and the chosen song is started directly.
        string[] uris = [song.Uri!, .. now.Skip(place + 1).Select(s => s.Uri).Where(CanAsk).OfType<string>().Where(u => u != song.Uri)];
        return await Do(HttpMethod.Put, "me/player/play", new { uris });
    }, p => p);

    /// <summary>Time for Spotify to take in what it was told. The checks make it short.</summary>
    internal TimeSpan Pause { get; set; } = TimeSpan.FromMilliseconds(250);

    async Task<string?> Forward(int steps)
    {
        for (int i = 0; i < steps; i++)
        {
            if (i > 0) await Task.Delay(Pause);
            if (await Do(HttpMethod.Post, "me/player/next") is { } problem) return problem;
        }
        return null;
    }

    /// <summary>
    /// Gets Spotify going on this PC, by opening it or pressing Play in it; false when that can't be done. After a while without music Spotify
    /// no longer tells its servers that it is there, even though it is open, and then nobody can start a song in it from outside.
    /// </summary>
    public Func<Task<bool>>? Wake { get; set; }

    /// <summary>Spotify has not played for a while: starts it on this PC, waking it up if that is needed.</summary>
    async Task<string?> Start(params string[] uris)
    {
        string? problem = await StartHere(uris);
        if (problem != NoPlayer || Wake is not { } wake) return problem;
        Log.Write("Spotify is asleep. Waking it up.");
        if (!await wake()) return problem;
        for (int i = 0; i < 20 && problem == NoPlayer; i++)
        {
            await Task.Delay(Pause * 4);
            problem = await Do(HttpMethod.Put, "me/player/play", new { uris });
            if (problem == NoPlayer) problem = await StartHere(uris);
        }
        Log.Write(problem is null ? "Spotify is awake." : "Spotify did not wake up: " + problem);
        return problem;
    }

    /// <summary>On this PC only, never on a speaker or a phone somewhere else.</summary>
    async Task<string?> StartHere(string[] uris)
    {
        using var reply = await Send(HttpMethod.Get, "me/player/devices");
        if (await Trouble(reply) is { } problem) return problem;
        using var json = JsonDocument.Parse(await reply!.Content.ReadAsStringAsync());
        if (!json.RootElement.TryGetProperty("devices", out var list) || list.ValueKind != JsonValueKind.Array) return NoPlayer;
        var here = list.EnumerateArray().Where(d => Text(d, "id") is { Length: > 0 } && Text(d, "type") is "Computer" && !(d.TryGetProperty("is_restricted", out var r) && r.ValueKind == JsonValueKind.True)).ToList();
        string? id = here.Where(d => string.Equals(Text(d, "name"), Environment.MachineName, StringComparison.OrdinalIgnoreCase)).Concat(here).Select(d => Text(d, "id")).FirstOrDefault();
        return id is null ? NoPlayer : await Do(HttpMethod.Put, "me/player/play?device_id=" + Uri.EscapeDataString(id), new { uris });
    }

    async Task<string?> Do(HttpMethod method, string path, object? body = null)
    {
        using var reply = await Send(method, path, body);
        return await Trouble(reply);
    }

    /// <summary>The songs to come, as many as Spotify tells.</summary>
    async Task<IReadOnlyList<Song>> Coming()
    {
        using var reply = await Send(HttpMethod.Get, "me/player/queue");
        if (reply?.StatusCode != HttpStatusCode.OK) return [];
        using var json = JsonDocument.Parse(await reply.Content.ReadAsStringAsync());
        return json.RootElement.TryGetProperty("queue", out var queue) ? await Songs(queue, 50, false) : [];
    }

    static bool CanAsk(string? uri) => uri?.Split(':') is ["spotify", "track" or "episode", { Length: > 0 } id] && id.All(char.IsAsciiLetterOrDigit);
    /// <summary>The same recording can have another name in another country, so title and artist count too.</summary>
    static int Place(IReadOnlyList<Song> songs, Song song)
    {
        for (int i = 0; i < songs.Count; i++) if (songs[i].Uri == song.Uri) return i;
        for (int i = 0; i < songs.Count; i++) if (Same(songs[i].Title, song.Title) && Same(songs[i].Artist, song.Artist)) return i;
        return -1;
    }
    static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
    /// <summary>Windows often names only the first artist, Spotify all of them.</summary>
    static bool Alike(Song found, Song wanted) => Same(found.Title, wanted.Title) && (wanted.Artist.Trim().Length == 0 || found.Artist.Split(", ").Any(a => wanted.Artist.Contains(a.Trim(), StringComparison.OrdinalIgnoreCase)) || found.Artist.Contains(wanted.Artist.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>What an answer means for the user, or null when all is well.</summary>
    async Task<string?> Trouble(HttpResponseMessage? reply)
    {
        if (reply is null)
        {
            if (_keys is null) return "Spotify is not connected.";
            double left = Math.Ceiling((_waitUntil - DateTime.UtcNow).TotalMinutes);
            return left > 0 ? $"Spotify asks Afterglow to wait. Try again in {(left == 1 ? "a minute" : $"{left:0} minutes")}." : Offline;
        }
        if (reply.IsSuccessStatusCode) return null;
        string text = await reply.Content.ReadAsStringAsync();
        Log.Write($"Spotify answered {(int)reply.StatusCode} to {reply.RequestMessage?.RequestUri?.AbsolutePath}");
        return reply.StatusCode switch
        {
            HttpStatusCode.NotFound => NoPlayer,
            HttpStatusCode.Unauthorized => Again,
            HttpStatusCode.Forbidden when text.Contains("PREMIUM", StringComparison.OrdinalIgnoreCase) => "Spotify only lets Premium accounts choose songs from another app.",
            HttpStatusCode.Forbidden when text.Contains("scope", StringComparison.OrdinalIgnoreCase) => Again,
            HttpStatusCode.Forbidden => "Spotify does not allow that right now. Try again in a moment.",
            _ => "Spotify has a problem. Try again in a moment.",
        };
    }

    static async Task<T> Try<T>(Func<Task<T>> what, Func<string, T> failed)
    {
        try { return await what(); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException) { Log.Write("Spotify: " + ex.Message); return failed(Offline); }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException) { Log.Write("Spotify", ex); return failed("Spotify has a problem. Try again in a moment."); }
    }

    static string? Text(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    /// <summary>A song or an episode of a podcast.</summary>
    async Task<Song?> Read(JsonElement e, bool cover)
    {
        if (Text(e, "name") is not { Length: > 0 } title) return null;
        string artist = e.TryGetProperty("artists", out var artists) && artists.ValueKind == JsonValueKind.Array ? string.Join(", ", artists.EnumerateArray().Select(a => Text(a, "name")).OfType<string>()) : e.TryGetProperty("show", out var show) ? Text(show, "name") ?? "" : "";
        var owner = e.TryGetProperty("album", out var album) ? album : e;
        string? url = null;
        // The smallest picture that is still sharp enough
        if (owner.ValueKind == JsonValueKind.Object && owner.TryGetProperty("images", out var images) && images.ValueKind == JsonValueKind.Array)
            url = images.EnumerateArray().Select(i => (Url: Text(i, "url"), Width: i.TryGetProperty("width", out var w) && w.ValueKind == JsonValueKind.Number ? w.GetInt32() : 300)).Where(i => i.Url is not null).OrderBy(i => i.Width < 100 ? 10000 - i.Width : i.Width).Select(i => i.Url).FirstOrDefault();
        return new Song(title, artist, url is null || !cover ? null : await Cover(url), Text(e, "uri")) { Picture = url };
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
        if (_covers.Count > 150) _covers.Clear();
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
            // Spotify does not always repeat what was allowed.
            if (made is { Scope: "" }) made.Scope = old.Scope;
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
            Scope = Text(root, "scope") ?? "",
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
