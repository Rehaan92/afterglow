using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Afterglow.Core;
using Afterglow.Services;
using Afterglow.Views;
using Track = Afterglow.Core.Track;
using Page = Afterglow.Core.Page;

/// <summary>Choosing a song inside Afterglow, against a pretend Spotify that really keeps a queue.</summary>
static class SongChecks
{
    sealed class Player : MediaSource
    {
        public override Task StartAsync() => Task.CompletedTask;
        public override Volume Volume { get; } = new DemoVolume();
        public override void PlayPause() => SetPlaying(!IsPlaying);
        /// <summary>The Spotify app on this PC, when it is there.</summary>
        public Action? Forward; public string App = "test";
        public override void Next() => Forward?.Invoke();
        public override void Previous() { }
        SongGuess? _guess; bool _guesses; Track? _was;
        /// <summary>From now on it shows a chosen song before it plays, as the real one does.</summary>
        public bool Guesses { set { _guesses = value; _guess ??= new SongGuess(Now); } }
        public override bool Guessing => _guess?.Song is not null;
        public override void Expect(string title, string artist, BitmapSource? cover, IReadOnlyList<string>? passing = null)
        {
            if (!_guesses || Track is null) return;
            var song = new Track(title, artist, "", App);
            if (_guess!.Song is null) _was = Track;
            _guess.Start(song, Track, passing); SetTrack(song);
        }
        public override void Unexpect() { if (Guessing) { _guess!.Stop(); SetTrack(_was); } }
        public void Report(string title, string artist) { var t = new Track(title, artist, "Album", App); if (_guess!.Hear(t) != SongGuess.Answer.Old) SetTrack(t); }
        public void Song(string title, string artist, BitmapSource? art = null) { if (_guesses) return; Clock.Reset(5); SetDuration(180); SetTrack(new Track(title, artist, "", App)); SetPlaying(true); if (art is not null) SetArt(ArtworkLoader.FromBitmap(art)); }
    }

    sealed class Server : HttpMessageHandler
    {
        public string Now = "Glass Harbour"; public List<string> Next = []; public int Queued;          // the first ones of Next were queued by the user
        public string Scope = "user-read-playback-state user-read-currently-playing user-modify-playback-state"; public bool SayScope = true, Active = true, Offline; public int Lag;
        public string Devices = "[]"; public string? Refuse; public HttpStatusCode With = HttpStatusCode.Forbidden; public byte[] Picture = []; public string Strange = "";
        public string[] Shop = ["Lighthouse", "Lighthouse Keeper", "Glass Harbour", "Paper Lanterns", "Halfway to Morning"];
        public List<string> Log = []; List<string>? _old;
        public event Action<string>? Playing;
        public static string Uri(string t) => "spotify:track:" + string.Concat(t.Where(char.IsAsciiLetterOrDigit));
        string Name(string uri) => Shop.Concat(Next).Append(Now).First(t => Uri(t) == uri);
        void Play(string t) { Now = t; Playing?.Invoke(t); }
        public void Skip() { Play(Next[0]); Next.RemoveAt(0); }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage m, CancellationToken stop)
        {
            HttpResponseMessage Json(string s, HttpStatusCode c = HttpStatusCode.OK) => new(c) { Content = new StringContent(s, Encoding.UTF8, "application/json"), RequestMessage = m };
            string One(string t) => $"{{\"name\":\"{t}\",\"duration_ms\":201500,\"uri\":\"{Uri(t)}\",\"artists\":[{{\"name\":\"Mira Vale\"}},{{\"name\":\"Tidewater\"}}],\"album\":{{\"images\":[{{\"url\":\"https://i.scdn.co/image/{System.Uri.EscapeDataString(t)}\",\"width\":300}}]}}}}";
            var u = m.RequestUri!;
            if (Offline) throw new HttpRequestException("no network");
            if (u.Host == "accounts.spotify.com") return Json($"{{\"access_token\":\"a\",\"expires_in\":3600,\"refresh_token\":\"r\"{(SayScope ? $",\"scope\":\"{Scope}\"" : "")}}}");
            if (u.Host == "i.scdn.co") return new(HttpStatusCode.OK) { Content = new ByteArrayContent(Picture) };
            if (u.Host != "api.spotify.com" || m.Headers.Authorization?.Parameter != "a") Strange += u + " ";
            string what = $"{m.Method} {u.AbsolutePath["/v1/".Length..]}", body = m.Content is null ? "" : await m.Content.ReadAsStringAsync(stop);
            var q = u.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=')).ToDictionary(p => p[0], p => System.Uri.UnescapeDataString(p[1]));
            Log.Add(what);
            if (Refuse is not null && what != "GET me/player/queue") { var r = Json(Refuse, With); if (With == HttpStatusCode.TooManyRequests) r.Headers.RetryAfter = new(TimeSpan.FromSeconds(170)); return r; }
            switch (what)
            {
                case "GET me/player/queue":
                    var seen = Lag > 0 && _old is not null ? _old : Next;
                    if (_old is not null && --Lag <= 0) _old = null;
                    return Json($"{{\"currently_playing\":{One(Now)},\"queue\":[{string.Join(",", seen.Select(One))}]}}");
                case "GET search":
                    if (q["type"] != "track" || int.Parse(q["limit"]) is < 1 or > 10) return Json("{}", HttpStatusCode.BadRequest);
                    var words = q["q"].ToLowerInvariant().Split(' ');
                    return Json($"{{\"tracks\":{{\"items\":[{string.Join(",", Shop.Where(t => t.ToLowerInvariant().Split(' ').Any(w => words.Contains(w))).Select(One))}]}}}}");
                case "GET me/player/devices": return Json($"{{\"devices\":{Devices}}}");
            }
            if (!Scope.Contains("modify")) return Json("{\"error\":{\"status\":403,\"message\":\"Insufficient client scope\"}}", HttpStatusCode.Forbidden);
            if (!Active && !q.ContainsKey("device_id")) return Json("{\"error\":{\"status\":404,\"message\":\"Player command failed: No active device found\",\"reason\":\"NO_ACTIVE_DEVICE\"}}", HttpStatusCode.NotFound);
            switch (what)
            {
                case "POST me/player/next": Play(Next[0]); Next.RemoveAt(0); Queued = Math.Max(0, Queued - 1); break;
                case "POST me/player/queue": if (Lag > 0) _old = [.. Next]; Next.Insert(Queued++, Name(q["uri"])); break;
                case "PUT me/player/play":
                    if (q.TryGetValue("device_id", out var d)) Log.Add("on " + d);
                    var uris = JsonDocument.Parse(body).RootElement.GetProperty("uris").EnumerateArray().Select(e => Name(e.GetString()!)).ToList();
                    Next = [.. Next.Take(Queued), .. uris.Skip(1)];
                    Play(uris[0]); Active = true;
                    break;
                default: Strange += what + " "; break;
            }
            return new(HttpStatusCode.NoContent) { RequestMessage = m };
        }
        public int Count(string what) => Log.Count(l => l == what);
    }

    static async Task Answer(string url)
    {
        var q = new Uri(url).Query[1..].Split('&').Select(p => p.Split('=')).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));
        using var h = new HttpClient();
        (await h.GetAsync(q["redirect_uri"] + "?code=x&state=" + Uri.EscapeDataString(q["state"]))).Dispose();
    }

    public static async Task RunAsync(Action<string, bool, string> check, string? dir)
    {
        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LyricsWindow.Quiet = true;
        SongPicker.Patience = TimeSpan.FromMilliseconds(60);
        const string Id = "0123456789abcdef0123456789abcdef";
        var covers = SideControls.Covers.Select(c => c.Image).ToArray();
        var web = new Server();
        using (var ms = new MemoryStream()) { var e = new JpegBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(covers[1])); e.Save(ms); web.Picture = ms.ToArray(); }
        string folder = Path.Combine(Path.GetTempPath(), "afterglow-songs-" + Guid.NewGuid().ToString("N"));
        Spotify.Song S(string t, bool uri = true) => new(t, "Mira Vale", null, uri ? Server.Uri(t) : null);
        void Set(string now, string[] next, int queued = 0) { (web.Now, web.Next, web.Queued, web.Active, web.Lag, web.Refuse) = (now, [.. next], queued, true, 0, null); web.Log.Clear(); }
        try
        {
            // ---- permission ----
            (web.Scope, web.SayScope) = ("user-read-playback-state user-read-currently-playing", false);
            int pages = 0;
            var old = new Spotify(folder, web, u => { pages++; _ = Answer(u); }) { Pause = TimeSpan.FromMilliseconds(5) };
            await old.ConnectAsync(Id);
            string? said = await old.PlayAsync(S("Lighthouse"), false);
            check("a connection from before may read only, and says what to do", old.Connected && !old.CanPlay && said == Spotify.Again && web.Log.Count == 0, said ?? "");
            (web.Scope, web.SayScope) = ("user-read-playback-state user-read-currently-playing user-modify-playback-state", true);
            await old.ConnectAsync(old.ClientId!);
            var spotify = new Spotify(folder, web) { Pause = TimeSpan.FromMilliseconds(5) };
            check("connecting once more allows it, also after a restart", old.CanPlay && spotify.CanPlay && pages == 2, "");

            // ---- finding ----
            var (found, problem) = await spotify.SearchAsync("  lighthouse ");
            check("a search finds songs with their artists and covers", problem is null && found.Count == 2 && found[0] is { Title: "Lighthouse", Artist: "Mira Vale, Tidewater", Cover: not null, Uri: "spotify:track:Lighthouse" }, $"{found.Count} {problem}");
            int n = web.Count("GET search");
            await spotify.SearchAsync("Lighthouse");
            check("the same search is not sent twice", web.Count("GET search") == n, "");
            check("odd words do no harm", (await spotify.SearchAsync("&limit=50 \"%\u00E9#")).Problem is null && (await spotify.SearchAsync(new string('x', 5000))).Problem is null, "");

            // ---- playing ----
            string[] queue = ["Paper Lanterns", "Salt & Neon", "Northbound", "Low Tide"];
            Set("Glass Harbour", queue);
            said = await spotify.PlayAsync(S("Northbound"), true);
            check("a song to come: Spotify goes forward exactly to it", said is null && web.Now == "Northbound" && web.Next.SequenceEqual(["Low Tide"]) && web.Count("POST me/player/next") == 3, $"{said} {web.Now}");
            foreach (int lag in new[] { 0, 2 })
            {
                Set("Glass Harbour", queue); web.Lag = lag;
                said = await spotify.PlayAsync(S("Lighthouse"), false);
                check($"a song that was found plays now, and the playlist goes on after it{(lag > 0 ? ", also when Spotify is slow" : "")}", said is null && web.Now == "Lighthouse" && web.Next.SequenceEqual(queue), $"{said} {web.Now}: {string.Join(", ", web.Next)}");
            }
            Set("Glass Harbour", ["My Own Pick", .. queue], 1);
            said = await spotify.PlayAsync(S("Lighthouse"), false);
            check("songs that the user has queued stay queued", said is null && web.Now == "Lighthouse" && web.Next[0] == "My Own Pick" && web.Next.TakeLast(4).SequenceEqual(queue), $"{said} {web.Now}: {string.Join(", ", web.Next)}");
            Set("Glass Harbour", queue); web.Lag = 1;
            said = await spotify.PlayAsync(S("Northbound"), false);
            check("a found song that comes later in the playlist anyway skips nothing", said is null && web.Now == "Northbound" && web.Next.SequenceEqual(queue), $"{said} {web.Now}: {string.Join(", ", web.Next)}");
            Set("Glass Harbour", queue);
            said = await spotify.PlayAsync(S("Halfway to Morning", false), false);
            check("a song that has played is found by its name", said is null && web.Now == "Halfway to Morning" && web.Next.SequenceEqual(queue), $"{said} {web.Now}");
            Set("Glass Harbour", queue);
            said = await spotify.PlayAsync(new Spotify.Song("Holiday video", "Someone", null), false);
            check("one that Spotify does not have changes nothing", said?.Contains("Holiday video") == true && web.Now == "Glass Harbour" && web.Next.SequenceEqual(queue), said ?? "");
            Set("Glass Harbour", queue);
            said = await spotify.PlayAsync(new Spotify.Song("Paper Lanterns", "Somebody Else", null), false);
            check("neither does the same title by someone else", said is not null && web.Now == "Glass Harbour", said ?? "");

            // ---- when nothing plays yet ----
            string Device(string id, string name, string type, bool closed = false) => $"{{\"id\":\"{id}\",\"name\":\"{name}\",\"type\":\"{type}\",\"is_restricted\":{(closed ? "true" : "false")}}}";
            Set("Glass Harbour", []); web.Active = false;
            web.Devices = $"[{Device("tv", "Living room", "TV")},{Device("other", "Old laptop", "Computer")},{Device("this", Environment.MachineName, "Computer")}]";
            said = await spotify.PlayAsync(S("Lighthouse"), false);
            check("if Spotify is open but quiet, it starts on this PC", said is null && web.Now == "Lighthouse" && web.Log.Contains("on this"), $"{said} {string.Join(", ", web.Log)}");
            Set("Glass Harbour", []); web.Active = false; web.Devices = $"[{Device("tv", "Living room", "TV")},{Device("phone", "Phone", "Smartphone")}]";
            said = await spotify.PlayAsync(S("Lighthouse"), false);
            check("never on a TV or a phone somewhere else", said == Spotify.NoPlayer && web.Now == "Glass Harbour", said ?? "");
            int woken = 0;
            web.Active = false; web.Devices = "[]";
            spotify.Wake = () => { woken++; return Task.FromResult(false); };
            said = await spotify.PlayAsync(new("Lighthouse", "Mira Vale", null, Server.Uri("Lighthouse")), false);
            check("without Spotify on this PC it says what to do", said == Spotify.NoPlayer && woken == 1, said ?? "");
            spotify.Wake = () => { woken++; async void Later() { await Task.Delay(40); web.Active = true; } Later(); return Task.FromResult(true); };
            said = await spotify.PlayAsync(new("Lighthouse", "Mira Vale", null, Server.Uri("Lighthouse")), false);
            check("Spotify that is open but asleep is woken up, and then the song plays", said is null && woken == 2 && web.Now == "Lighthouse", said ?? web.Now);
            spotify.Wake = null;

            // ---- when it does not work ----
            async Task<string?> Failing(string? body, HttpStatusCode code) { Set("Glass Harbour", queue); (web.Refuse, web.With) = (body, code); var s = await spotify.PlayAsync(S("Lighthouse"), false); web.Refuse = null; return s; }
            string? premium = await Failing("{\"error\":{\"status\":403,\"message\":\"Player command failed: Premium required\",\"reason\":\"PREMIUM_REQUIRED\"}}", HttpStatusCode.Forbidden), other = await Failing("{\"error\":{\"message\":\"Restriction violated\"}}", HttpStatusCode.Forbidden), broken = await Failing("<html>", HttpStatusCode.BadGateway);
            web.Offline = true; string? off = await spotify.PlayAsync(S("Lighthouse"), false), offSearch = (await spotify.SearchAsync("something new")).Problem; web.Offline = false;
            string? wait = await Failing("{}", HttpStatusCode.TooManyRequests), still = await spotify.PlayAsync(S("Lighthouse"), false);
            check("each problem is said in plain words", premium!.Contains("Premium") && other!.Contains("right now") && broken!.Contains("problem") && off == Spotify.Offline && offSearch == Spotify.Offline && wait!.Contains("3 minutes") && still == wait && web.Now == "Glass Harbour", $"{premium} | {other} | {broken} | {off} | {wait}");
            check("it only asks Spotify what it should", web.Strange == "", web.Strange);

            // ---- the window ----
            spotify = new Spotify(folder, web, u => { pages++; _ = Answer(u); }) { Pause = TimeSpan.FromMilliseconds(5) };
            Set("Glass Harbour", queue);
            var media = new Player();
            var settings = new Settings { InMemoryOnly = true, Orbit = false };
            var past = new SongHistory(null);
            foreach (var (t, i) in new[] { "Halfway to Morning", "Velvet Static", "The Long Way Back Home Tonight, Again and Again and Again" }.Select((t, i) => (t, i))) { past.Played(new Track(t, "Mira Vale", "", "test")); past.Painted(new Track(t, "Mira Vale", "", "test"), covers[(i + 2) % covers.Length]); }
            var songs = new SongList(media, settings, past, spotify);
            media.Song("Glass Harbour", "Mira Vale", covers[0]);
            web.Playing += t => media.Song(t, "Mira Vale, Tidewater", covers[^1]);
            async Task Until(Func<bool> done) { for (int i = 0; i < 100 && !done(); i++) await Task.Delay(40); await Task.Delay(40); }
            void Click(ButtonBase b) => b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            void Save(Window w, string name) { if (dir is not null) Views.Save((FrameworkElement)w.Content, Path.Combine(dir, $"songs-{name}.png"), 1); }
            web.Log.Clear();
            await Task.Delay(200);
            check("with the song list off and the window closed, Spotify is left alone", web.Log.Count == 0, string.Join(", ", web.Log));

            var win = new LyricsWindow(media, settings, new ColorFade(MediaSource.Now, ColorPair.Default), () => { }) { Songs = songs };
            win.SetLyrics(await Views.Words(), LyricsState.Found);
            win.OpenOn(new Display("fake", "", -20000, -20000, 1366, 768, 1, true));
            Click((Button)win.FindName("CoverSongs"));
            var picker = SongPicker.Current!;
            await Until(() => picker.Rows.Count == 7);
            check("the Songs button shows the songs to come and the ones that have played", picker.Rows.Count == 7 && picker.Rows.Count(r => r.Head.StartsWith("Up next")) == 4 && picker.Rows[4].Line.Title.StartsWith("The Long Way") && picker.Missing is null, $"{picker.Rows.Count}");
            Save(picker, "start");
            void Again() { Click((Button)win.FindName("SongsButton")); picker = SongPicker.Current!; }
            win.AskCover(); int led = 0; songs.Picked += () => led++;
            Click(picker.Rows[1].Row); Click(picker.Rows[2].Row);
            await Until(() => SongPicker.Current is null && web.Now == "Salt & Neon");
            check("a click plays that song, and a second click meanwhile does not skip further", web.Now == "Salt & Neon" && web.Next[0] == "Northbound" && led == 1, web.Now);
            check("the window closes and the lyrics are there at once, without the cover first", SongPicker.Current is null && win.Page == Page.Lyrics, $"{win.Page}");
            win.AskCover();
            Click((Button)win.FindName("CoverNext"));
            check("Next leads to the lyrics too", win.Page == Page.Lyrics, $"{win.Page}");
            Again();
            await Until(() => picker.Rows.Count > 0);

            n = web.Count("GET search");
            foreach (var typed in new[] { "l", "ligh", "lighthouse" }) { picker.Box.Text = typed; await Task.Delay(10); }
            await Until(() => picker.Ready);
            check("typing searches once, when the typing pauses", web.Count("GET search") == n + 1 && picker.Rows.Count == 2 && picker.Rows.All(r => r.Head == "Found on Spotify"), $"{web.Count("GET search") - n} {picker.Rows.Count}");
            Save(picker, "found");
            string[] rest = [.. web.Next];
            Click(picker.Rows[0].Row);
            await Until(() => SongPicker.Current is null && web.Now == "Lighthouse");
            check("a found song plays, and the playlist goes on", web.Now == "Lighthouse" && web.Next.SequenceEqual(rest), $"{web.Now}");
            Again();
            picker.Box.Text = "zzz";
            await Until(() => picker.Ready);
            check("nothing found is said", picker.Rows.Count == 0 && picker.Message.Contains("nothing"), picker.Message);
            picker.Box.Text = "";
            check("an empty box brings the lists back", picker.Rows.Count > 0 && picker.Rows[0].Head.StartsWith("Up next") && picker.Message == "", "");
            (web.Refuse, web.With) = ("{\"error\":{\"reason\":\"PREMIUM_REQUIRED\"}}", HttpStatusCode.Forbidden);
            Click(picker.Rows[0].Row);
            await Until(() => picker.Ready);
            check("a problem is shown in the window", picker.Message.Contains("Premium"), picker.Message);
            Save(picker, "problem");
            web.Refuse = null;
            picker.Close();
            web.Log.Clear();
            await Task.Delay(1500);
            check("closed is closed: nothing is asked any more", web.Log.Count == 0 && !songs.Choosing && SongPicker.Current is null, string.Join(", ", web.Log));

            // ---- the songs around the moon ----
            Set("Glass Harbour", queue);
            past.Clear();
            media.Song("Glass Harbour", "Mira Vale", covers[0]);
            settings.Orbit = true; settings.Update();
            win.AskLyrics();
            await Until(() => songs.Ahead && win.Orbit.Shown.Any(s => s.Song.Title == "Salt & Neon") && !win.Orbit.Turning);
            await Task.Delay(1300);
            FrameworkElement? Row(string title) => win.Orbit.Children.OfType<StackPanel>().FirstOrDefault(p => All<TextBlock>(p).Any(t => t.Text == title));
            bool Hit(string title)
            {
                var row = Row(title); if (row is null) return false;
                var cover = row is StackPanel p ? (FrameworkElement)p.Children[1] : row;
                var root = (UIElement)win.Content;
                var at = cover.TransformToAncestor((System.Windows.Media.Visual)root).Transform(new Point(cover.ActualWidth / 2, cover.ActualHeight / 2));
                for (var o = root.InputHitTest(at) as DependencyObject; o is not null; o = System.Windows.Media.VisualTreeHelper.GetParent(o)) if (o == row) return true;
                return false;
            }
            win.Orbit.IsHitTestVisible = true;
            check("the songs around the moon can be clicked, all but the current one", Hit("Paper Lanterns") && Hit("Salt & Neon") && !Hit("Glass Harbour"), string.Join(", ", win.Orbit.Children.OfType<StackPanel>().Select(p => $"{All<TextBlock>(p).ElementAtOrDefault(p.Children[1] is Border { Child: TextBlock } ? 1 : 0)?.Text} {p.Opacity:0.00} {p.IsHitTestVisible}")));
            Row("Salt & Neon")!.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
            await Until(() => web.Now == "Salt & Neon");
            check("and a click plays that one", web.Now == "Salt & Neon" && web.Next.SequenceEqual(["Northbound", "Low Tide"]) && SongPicker.Current is null, web.Now);
            Save(win, "lyrics");

            // ---- a chosen song is shown before Spotify has it ----
            Set("Glass Harbour", queue);
            media.Song("Low Tide", "Mira Vale");
            past.Clear();                                    // keeps the song that plays
            media.Song("Glass Harbour", "Mira Vale", covers[0]);
            await Until(() => songs.Ahead && songs.Next.Count == 4);
            media.Guesses = true;
            var play = songs.PlayAsync("Salt & Neon", "Mira Vale, Tidewater", Server.Uri("Salt & Neon"), true);
            check("a chosen song is shown before Spotify plays it", media.Track is { Title: "Salt & Neon", Artist: "Mira Vale" } && songs.Items[songs.Current].Title == "Salt & Neon" && songs.Next[0].Title == "Northbound", $"{media.Track} {web.Now}");
            await play;
            media.Report("Glass Harbour", "Mira Vale"); media.Report("Paper Lanterns", "Mira Vale");
            check("a late word about the old song, or one on the way, changes nothing", media.Track?.Title == "Salt & Neon" && media.Guessing, "");
            media.Report("Salt & Neon", "Mira Vale");
            check("the player confirms it, and it is in the list once", !media.Guessing && past.Songs.Count(e => e.Title == "Salt & Neon") == 1 && past.Songs[0].Title == "Salt & Neon", string.Join(", ", past.Songs.Select(e => e.Title)));
            var list = past.Songs.Select(e => e.Title + e.Artist).ToList();
            (web.Refuse, web.With) = ("{}", HttpStatusCode.Forbidden);
            string? no = await songs.PlayAsync("Lighthouse", "Mira Vale", Server.Uri("Lighthouse"), false);
            web.Refuse = null;
            check("a song that Spotify refuses disappears again, from the list too", no is not null && media.Track?.Title == "Salt & Neon" && past.Songs.Select(e => e.Title + e.Artist).SequenceEqual(list), $"{media.Track?.Title}: {string.Join(", ", past.Songs.Select(e => e.Title))}");
            await Until(() => songs.Next.Count > 0 && songs.Next[0].Title == "Northbound");
            songs.Skip(true); songs.Skip(true);
            check("Next shows the next song at once, also twice quickly", media.Track?.Title == "Low Tide", media.Track?.Title ?? "");
            media.Report("Salt & Neon", "Mira Vale"); media.Report("Northbound", "Mira Vale");
            check("while the player catches up nothing flickers", media.Track?.Title == "Low Tide", media.Track?.Title ?? "");
            media.Report("Something Else", "Another");
            check("if something else plays, that is shown", media.Track?.Title == "Something Else" && past.Songs[0].Title == "Something Else" && past.Songs.Count(e => e.Title == "Low Tide") == 1, string.Join(", ", past.Songs.Select(e => e.Title)));
            // ---- the Spotify app on this PC is told directly ----
            async Task Here()
            {
                (media.Guesses, media.App) = (false, "SpotifyAB.SpotifyMusic!Spotify");
                Set("Low Tide", ["Glass Harbour", .. queue]);
                media.Song("Low Tide", "Mira Vale");
                Set("Glass Harbour", queue);
                media.Song("Glass Harbour", "Mira Vale", covers[0]);
                await Until(() => songs.Ahead && songs.Next.Count == 4 && songs.Soon.Count == 3);
                media.Guesses = true;
                media.Forward = () => { web.Skip(); media.Report(web.Now, "Mira Vale"); };
                web.Log.Clear();
            }
            await Here();
            check("the next songs are known with their lengths, for their lyrics", songs.Soon.Select(s => s.Song.Title).SequenceEqual(["Paper Lanterns", "Salt & Neon", "Northbound"]) && songs.Soon.All(s => s.Length == 201.5 && s.Song.Artist == "Mira Vale"), string.Join(", ", songs.Soon));
            var watch = System.Diagnostics.Stopwatch.StartNew();
            no = await songs.PlayAsync("Salt & Neon", "Mira Vale, Tidewater", Server.Uri("Salt & Neon"), true);
            check("a song to come starts without asking Spotify's servers", no is null && web.Now == "Salt & Neon" && media.Track?.Title == "Salt & Neon" && !media.Guessing && web.Log.Count == 0 && media.Expected.Length == 201.5, $"{watch.ElapsedMilliseconds} ms, {web.Now} {string.Join(", ", web.Log)}");
            await Here();
            web.Next = ["Low Tide", "Paper Lanterns", "Northbound", "Salt & Neon"];
            no = await songs.PlayAsync("Northbound", "Mira Vale", Server.Uri("Northbound"), true);
            check("if the queue was changed in Spotify meanwhile, the right song plays all the same", no is null && web.Now == "Northbound", $"{no} {web.Now}");
            // The app on this PC is at the next song already, but Spotify's servers still name the one before.
            await Here();
            SongList.Behind = TimeSpan.FromMilliseconds(100);
            media.Forward = () => media.Report("Paper Lanterns", "Mira Vale");
            songs.Skip(true);
            media.Report("Paper Lanterns", "Mira Vale");
            await Until(() => web.Count("GET me/player/queue") >= 2);
            check("while Spotify's servers are behind, what comes next stays known", songs.Next.Count == 3 && songs.Next[0].Title == "Salt & Neon", string.Join(", ", songs.Next.Select(s => s.Title)));
            web.Skip();
            int lately = web.Count("GET me/player/queue");
            await Until(() => web.Count("GET me/player/queue") > lately);
            await Task.Delay(200);
            check("and it is asked again until they have caught up", songs.Next.Count == 3 && songs.Next[0].Title == "Salt & Neon", string.Join(", ", songs.Next.Select(s => s.Title)));
            (media.Guesses, media.App, media.Forward) = (false, "test", null);

            media.Song("Low Tide", "Mira Vale");
            past.Clear();

            // ---- the wheel ----
            for (int i = 0; i < 20; i++) past.Played(new Track("Old song " + i, "Mira Vale", "", "test"));
            Set("Glass Harbour", [.. queue, "Fifth", "Sixth", "Seventh", "Eighth", "Ninth"]);
            media.Song("Glass Harbour", "Mira Vale", covers[0]);
            await Until(() => songs.Ahead);
            await Task.Delay(1300);
            void Wheel(int delta) => win.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, delta) { RoutedEvent = UIElement.PreviewMouseWheelEvent });
            string Top() => win.Orbit.Shown.OrderByDescending(s => s.Opacity).First().Song.Title;
            web.Log.Clear();
            Wheel(-120);
            await Task.Delay(120);
            double part = win.Orbit.Shown.First(s => s.Song.Title == "Paper Lanterns").Angle;
            await Task.Delay(400);
            double there = win.Orbit.Shown.First(s => s.Song.Title == "Paper Lanterns").Angle;
            check("the mouse wheel turns the songs, smoothly, and plays nothing yet", Top() == "Paper Lanterns" && Math.Abs(there - 44) < 0.1 && part < there - 0.05 && part > there - 15.5 && !web.Log.Any(l => l.StartsWith("P")), $"{Top()} {part:0.0} {there:0.0}");
            for (int i = 0; i < 4; i++) Wheel(-30);
            await Task.Delay(400);
            check("small steps of a touchpad add up", win.Orbit.Chosen?.Title == "Salt & Neon", win.Orbit.Chosen?.Title ?? "");
            for (int i = 0; i < 5; i++) { Wheel(-120); await Task.Delay(30); }
            await Task.Delay(500);
            check("it reaches songs further down the queue than are usually shown", win.Orbit.Chosen?.Title == "Seventh" && Top() == "Seventh", win.Orbit.Chosen?.Title ?? "");
            var (bar, orbitEdge) = ((FrameworkElement)win.FindName("Controls"), OrbitList.Reach * ((FrameworkElement)win.Content).ActualHeight / 1080);
            var place = bar.TransformToAncestor((System.Windows.Media.Visual)win.Content).TransformBounds(new Rect(0, 0, bar.ActualWidth, bar.ActualHeight));
            check("the buttons at the bottom are beside the songs", place.Left >= orbitEdge && place.Right <= ((FrameworkElement)win.Content).ActualWidth, $"{place.Left:0} {orbitEdge:0} {place.Right:0}");
            Save(win, "wheel");
            for (int i = 0; i < 60; i++) Wheel(120);
            await Task.Delay(500);
            check("and back through all that were played, stopping at the end", win.Orbit.Chosen == songs.Items[0] && songs.Items.Count > 28 && win.Orbit.Shown.All(s => s.Angle < 45), $"{win.Orbit.Chosen?.Title} {songs.Items.Count}");
            Save(win, "wheel-end");
            win.Orbit.Rest();
            await Task.Delay(1000);
            check("left alone, it turns back to the song that plays", Top() == "Glass Harbour" && !songs.Whole && !win.Orbit.Browsed && web.Now == "Glass Harbour", Top());
            Wheel(-120); Wheel(-120); Wheel(-120);
            await Task.Delay(400);
            win.Orbit.Choose();
            await Until(() => web.Now == "Northbound");
            await Task.Delay(1500);
            check("a click on the moon plays the song it was turned to, with its lyrics", web.Now == "Northbound" && Top() == "Northbound" && !win.Orbit.Browsed && win.Page == Page.Lyrics && web.Next[0] == "Low Tide", $"{web.Now} {Top()} {win.Page}");
            media.PlayPause();
            await Task.Delay(1500);
            Wheel(-120);
            check("a pause still shows the cover, and there the wheel does nothing", win.Page == Page.Cover && !win.Orbit.Browsed, $"{win.Page}");
            media.PlayPause();

            // ---- with two screens the songs are on the other one ----
            Set("Glass Harbour", queue);
            media.Song("Glass Harbour", "Mira Vale", covers[0]);
            LyricsWindow Two(ScreenRole role, int x, Func<LyricsWindow?>? find = null)
            {
                var w = new LyricsWindow(media, settings, new ColorFade(MediaSource.Now, ColorPair.Default), () => { }) { Role = role, Songs = songs, FindStage = find, ShowActivated = false };
                w.OpenOn(new Display("fake" + role, "", x, -20000, 1366, 768, 1, true));
                return w;
            }
            var lyricsScreen = Two(ScreenRole.Stage, -24000);
            var controls = Two(ScreenRole.Controls, -28000, () => lyricsScreen);
            await Until(() => songs.Ahead && songs.Next.Count == 4 && lyricsScreen.Orbit.Chosen?.Title == "Glass Harbour");
            MouseWheelEventArgs Down() => new(Mouse.PrimaryDevice, 0, -120) { RoutedEvent = UIElement.PreviewMouseWheelEvent };
            lyricsScreen.RaiseEvent(Down());
            string? first = lyricsScreen.Orbit.Chosen?.Title;
            controls.RaiseEvent(Down());
            check("two screens: the wheel turns over the lyrics and over the controls", first == "Paper Lanterns" && lyricsScreen.Orbit.Chosen?.Title == "Salt & Neon" && lyricsScreen.Orbit.IsHitTestVisible, $"{first} {lyricsScreen.Orbit.Chosen?.Title}");
            lyricsScreen.Orbit.Choose();
            await Until(() => web.Now == "Salt & Neon");
            check("and a click there plays the song", web.Now == "Salt & Neon" && lyricsScreen.Page == Page.Lyrics && controls.Page == Page.Cover, web.Now);
            lyricsScreen.Close(); controls.Close();

            // ---- without a connection, and with an old one ----
            spotify.Disconnect();
            Click((Button)win.FindName("SongsButton"));
            picker = SongPicker.Current!;
            bool asked = false; SongPicker.SetUp = () => asked = true;
            check("without Spotify the window says what is needed", picker.Missing?.Contains("connect Spotify first") == true && !picker.Box.IsEnabled && picker.Rows.Count == 0, picker.Missing ?? "");
            Save(picker, "first");
            Click(picker.ConnectButton);
            check("and leads to the steps", asked && SongPicker.Current is null, "");
            win.OpenPanel(); win.Panel!.Go("Song list");
            await Task.Delay(500);
            Save(win, "steps");
            (web.Scope, web.SayScope) = ("user-read-playback-state user-read-currently-playing", true);
            await spotify.ConnectAsync(Id);
            await Task.Delay(100);
            Save(win, "again-panel");
            win.ClosePanel(false);
            SongPicker.Open(songs, media, win);
            picker = SongPicker.Current!;
            Save(picker, "again");
            check("an old connection needs one press only", picker.Missing?.Contains("once more") == true && picker.ConnectButton.Content.Equals("Connect once more"), picker.Missing ?? "");
            web.Scope = "user-read-playback-state user-read-currently-playing user-modify-playback-state";
            bool aside = false; spotify.Changed += () => aside |= spotify.Waiting && !picker.Topmost;
            int before = pages;
            Click(picker.ConnectButton);
            await Until(() => spotify.CanPlay && !spotify.Waiting && picker.Rows.Count > 0);
            check("after that the songs are there, and the window was out of the browser's way", pages == before + 1 && picker.Missing is null && picker.Rows.Count > 0 && aside && picker.Topmost, $"{pages - before} {picker.Rows.Count} {aside}");
            picker.Close();
            win.Close();

            // ---- the other ways in ----
            int opened = 0;
            using (var menu = new StyleMenu(settings, new(() => { }, () => { }, () => { }, () => { }, () => { }, () => { }, () => { }, () => null, () => opened++))) menu.Items.OfType<System.Windows.Forms.ToolStripMenuItem>().First(i => i.Text == "Choose a song").PerformClick();
            var player = new PlayerWindow(media, () => { }, () => { }) { Songs = () => opened++, ShowActivated = false, Left = -20000, Top = -20000, WindowStartupLocation = WindowStartupLocation.Manual };
            player.Show();
            await Task.Delay(500);
            Click((Button)player.FindName("SongsButton"));
            Save(player, "player");
            player.Close();
            check("the tray menu and the player open it too", opened == 2, $"{opened}");
        }
        finally { try { Directory.Delete(folder, true); } catch (IOException) { } }
    }

    static IEnumerable<T> All<T>(DependencyObject o) where T : DependencyObject => LogicalTreeHelper.GetChildren(o).OfType<DependencyObject>().SelectMany(c => (c is T t ? [t] : Array.Empty<T>()).Concat(All<T>(c)));
}
