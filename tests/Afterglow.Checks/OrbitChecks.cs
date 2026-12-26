using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Media.Imaging;
using Afterglow.Core;
using Afterglow.Services;
using Afterglow.Views;

/// <summary>The songs around the moon: what is remembered, what Spotify's queue adds, and how it looks.</summary>
static class OrbitChecks
{
    sealed class Player : MediaSource
    {
        public override Task StartAsync() => Task.CompletedTask;
        public override Volume Volume { get; } = new DemoVolume();
        public override void PlayPause() => SetPlaying(!IsPlaying);
        public override void Next() { }
        public override void Previous() { }
        public void Song(string title, string artist, BitmapSource? art = null, double at = 0)
        {
            Clock.Reset(at); SetDuration(48); SetTrack(new Track(title, artist, "", "test")); SetPlaying(true);
            if (art is not null) SetArt(ArtworkLoader.FromBitmap(art));
        }
    }

    /// <summary>Plays the part of Spotify's servers. Nothing here goes to the internet.</summary>
    sealed class FakeSpotify : HttpMessageHandler
    {
        public string? Challenge, Refresh = "r1", Access = "a1"; public int Tokens, Asked; public string Now = "Glass Harbour"; public HttpStatusCode Status = HttpStatusCode.OK; public bool Refuse;
        public List<string> Hosts = []; public string[] Next = ["Paper Lanterns", "Salt & Neon", "Northbound", "A Very Long Song Title That Goes On and On (Extended Version)", "Glass Harbour", "Low Tide", "Seventh"];
        public string? Bad;
        public byte[] Picture = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage m, CancellationToken stop)
        {
            lock (Hosts) Hosts.Add(m.RequestUri!.Host);
            HttpResponseMessage Json(string s, HttpStatusCode c = HttpStatusCode.OK) => new(c) { Content = new StringContent(s, Encoding.UTF8, "application/json") };
            if (m.RequestUri!.Host == "accounts.spotify.com")
            {
                Tokens++;
                var f = (await m.Content!.ReadAsStringAsync(stop)).Split('&').Select(p => p.Split('=')).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1].Replace('+', ' ')));
                if (Refuse) return Json("{\"error\":\"invalid_grant\"}", HttpStatusCode.BadRequest);
                if (f["grant_type"] == "authorization_code")
                {
                    string made = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(f["code_verifier"]))).TrimEnd('=').Replace('+', '-').Replace('/', '_');
                    if (made != Challenge || f["code"] != "the code" || f["code_verifier"].Length is < 43 or > 128 || f.ContainsKey("client_secret")) { Bad = "exchange"; return Json("{}", HttpStatusCode.BadRequest); }
                }
                else if (f["refresh_token"] != Refresh) { Bad = "refresh"; return Json("{}", HttpStatusCode.BadRequest); }
                Access = "a" + (Tokens + 1); Refresh = "r" + (Tokens + 1);
                return Json($"{{\"access_token\":\"{Access}\",\"token_type\":\"Bearer\",\"expires_in\":3600,\"refresh_token\":\"{Refresh}\"}}");
            }
            if (m.RequestUri.Host == "i.scdn.co") return new(HttpStatusCode.OK) { Content = new ByteArrayContent(Picture) };
            Asked++;
            if (m.Headers.Authorization?.Parameter != Access) return Json("{}", HttpStatusCode.Unauthorized);
            if (Status != HttpStatusCode.OK) return Json("{}", Status);
            string One(string t) => $"{{\"name\":\"{t}\",\"artists\":[{{\"name\":\"Mira Vale\"}},{{\"name\":\"Tidewater\"}}],\"album\":{{\"images\":[{{\"url\":\"https://i.scdn.co/image/big\",\"width\":640}},{{\"url\":\"https://i.scdn.co/image/{Uri.EscapeDataString(t)}\",\"width\":300}},{{\"url\":\"https://i.scdn.co/image/s\",\"width\":64}}]}}}}";
            return Json($"{{\"currently_playing\":{One(Now)},\"queue\":[{string.Join(",", Next.Select(One))}]}}");
        }
    }

    static async Task<string> Visit(string url) { using var h = new HttpClient(); using var r = await h.GetAsync(url); return (int)r.StatusCode + await r.Content.ReadAsStringAsync(); }

    public static async Task RunAsync(Action<string, bool, string> check, string? dir)
    {
        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        int broken = 0;
        Parallel.For(0, 16, new ParallelOptions { MaxDegreeOfParallelism = 16 }, _ =>
        {
            for (int i = 0; i < 1500; i++) try { using var one = Sky.Open("thumb-earth.jpg"); if (one.ReadByte() != 0xFF) Interlocked.Increment(ref broken); } catch { Interlocked.Increment(ref broken); }
        });
        check("many parts can load the same picture at once", broken == 0, $"{broken} of 24000 failed");
        LyricsWindow.Quiet = true;
        var covers = SideControls.Covers.Select(c => c.Image).ToArray();
        string folder = Path.Combine(Path.GetTempPath(), "afterglow-orbit-" + Guid.NewGuid().ToString("N"));
        try
        {
            // ---- what is remembered ----
            string songs = Path.Combine(folder, "history");
            var history = new SongHistory(songs);
            Track T(string t) => new(t, "Mira Vale", "", "test");
            for (int i = 0; i < 45; i++) { history.Played(T("Song " + i)); if (i % 9 == 8) history.Painted(T("Song " + i), covers[i % covers.Length]); }
            check("the last 40 songs are remembered, the newest first", history.Songs.Count == 40 && history.Songs[0].Title == "Song 44", $"{history.Songs.Count}");
            history.Played(T("Song 44"));
            history.Played(T("Song 26"));
            check("a song that plays again moves to the front instead of being there twice", history.Songs.Count == 40 && history.Songs[0].Title == "Song 26" && history.Songs.Count(s => s.Title == "Song 26") == 1, "");
            history.Painted(T("Another"), covers[0]);
            await history.Saved;
            var again = new SongHistory(songs);
            check("they are still there after a restart, with their covers", again.Songs.Select(s => s.Title).SequenceEqual(history.Songs.Select(s => s.Title)) && again.CoverOf(again.Songs[0]) is { PixelWidth: >= 100 } && again.CoverOf(again.Songs[1]) is not null && again.CoverOf(again.Songs[2]) is null, "");
            again.Clear();
            await again.Saved;
            check("\"Clear the list\" keeps only the song that plays, on disk too", new SongHistory(songs).Songs.Count == 1 && Directory.GetFiles(Path.Combine(songs, "covers")).Length == 1, $"{Directory.GetFiles(Path.Combine(songs, "covers")).Length} covers");
            File.WriteAllText(Path.Combine(songs, "songs.json"), "[{\"Title\":\"A\",\"Cover\":\"..\\\\..\\\\x.jpg\"},null,{\"Title\":nope");
            check("a damaged file does no harm", new SongHistory(songs).Songs.Count == 0, "");

            // ---- the login ----
            var fake = new FakeSpotify();
            using (var ms = new MemoryStream()) { var e = new JpegBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(covers[1])); e.Save(ms); fake.Picture = ms.ToArray(); }
            const string Id = "0123456789abcdef0123456789abcdef";
            Dictionary<string, string> asked = [];
            string? opened = null; bool allow = true; string strangers = "";
            async void Browser(string url)
            {
                opened = url;
                asked = new Uri(url).Query[1..].Split('&').Select(p => p.Split('=')).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));
                fake.Challenge = asked["code_challenge"];
                string back = asked["redirect_uri"];
                strangers = (await Visit(back + "?code=stolen&state=wrong"))[..3] + (await Visit(new Uri(back).GetLeftPart(UriPartial.Authority) + "/favicon.ico"))[..3];
                await Visit(back + (allow ? "?code=the%20code&state=" : "?error=access_denied&state=") + Uri.EscapeDataString(asked["state"]));
            }
            var spotify = new Spotify(folder, fake, Browser);
            await spotify.ConnectAsync("my password");
            check("anything that is not a Client ID is refused before a page opens", opened is null && !spotify.Connected && spotify.Problem is not null, "");
            allow = false;
            await spotify.ConnectAsync(Id);
            check("saying no on Spotify's page connects nothing", !spotify.Connected && !spotify.Waiting && fake.Tokens == 0 && spotify.Problem is not null, spotify.Problem ?? "");
            allow = true;
            await spotify.ConnectAsync(Id);
            check("the login is Spotify's own page, with a one-time code challenge, for reading and choosing what plays and nothing else", opened!.StartsWith("https://accounts.spotify.com/authorize?") && asked["code_challenge_method"] == "S256" && asked["redirect_uri"].StartsWith("http://127.0.0.1:") && asked["redirect_uri"].EndsWith("/callback") && asked["scope"] == "user-read-playback-state user-read-currently-playing user-modify-playback-state", "");
            check("only an answer that carries our secret counts", strangers == "404404", strangers);
            check("then it is connected", spotify.Connected && fake.Bad is null && spotify.Problem is null, $"{fake.Bad} {spotify.Problem}");
            string kept = Encoding.Latin1.GetString(File.ReadAllBytes(Path.Combine(folder, "spotify.bin")));
            check("the key is encrypted on disk", !kept.Contains(fake.Access!) && !kept.Contains("access", StringComparison.OrdinalIgnoreCase) && !kept.Contains(Id), "");

            // ---- the queue ----
            var second = new Spotify(folder, fake);
            var q = await second.QueueAsync();
            check("after a restart it is still connected and reads the queue", q?.Playing?.Title == "Glass Harbour" && q.Next.Count == 6 && q.Next[0] is { Title: "Paper Lanterns", Artist: "Mira Vale, Tidewater", Cover: not null }, $"{q?.Next.Count}");
            fake.Access = "changed";
            q = await second.QueueAsync();
            check("a key that has run out is renewed by itself", q is not null && fake.Bad is null && fake.Tokens == 2, $"{fake.Tokens} {fake.Bad}");
            fake.Status = HttpStatusCode.TooManyRequests; int n = fake.Asked;
            await second.QueueAsync(); await second.QueueAsync(); await second.QueueAsync();
            check("when Spotify says \"too often\", it waits", fake.Asked == n + 1, $"{fake.Asked - n}");
            check("it talks to Spotify only", fake.Hosts.Distinct().All(h => h is "accounts.spotify.com" or "api.spotify.com" or "i.scdn.co"), string.Join(", ", fake.Hosts.Distinct()));

            // ---- together ----
            fake.Status = HttpStatusCode.OK;
            var live = new Spotify(folder, fake);
            var media = new Player();
            var settings = new Settings { InMemoryOnly = true, Orbit = true };
            string[] names = ["Low Tide", "Ember Street", "Halfway to Morning", "Seventh", "The Long Way Back Home Tonight", "Velvet Static", "Glass Harbour"];
            var past = new SongHistory(null);
            for (int i = 0; i < names.Length - 1; i++) { past.Played(new Track(names[i], "Mira Vale", "", "test")); past.Painted(new Track(names[i], "Mira Vale", "", "test"), covers[i % covers.Length]); }
            var plain = new SongList(media, settings, past, new Spotify(null, fake));
            var win = new LyricsWindow(media, settings, new ColorFade(MediaSource.Now, new ColorPair(System.Windows.Media.Color.FromRgb(230, 60, 160), System.Windows.Media.Color.FromRgb(60, 150, 240))), () => { }) { Songs = plain };
            win.SetLyrics(await Views.Words(), LyricsState.Found);
            media.Song("Glass Harbour", "Mira Vale", covers[0], 12);
            win.OpenOn(new Display("fake", "", -20000, -20000, 1920, 1080, 1, true));
            win.AskLyrics();
            await Task.Delay(3200);
            void Save(LyricsWindow w, string name) { if (dir is not null) Views.Save((FrameworkElement)w.Content, Path.Combine(dir, $"orbit-{name}.png"), 0.7); }
            var shown = win.Orbit.Shown.ToList();
            check("the current song is brightest, with the earlier ones above it", plain.Items[plain.Current].Title == "Glass Harbour" && !plain.Ahead && shown[^1].Song.Title == "Glass Harbour" && shown[^1].Opacity == 1 && shown.Take(shown.Count - 1).All(s => s.Opacity < 0.7) && shown.Count >= 5, string.Join(", ", shown.Select(s => $"{s.Song.Title} {s.Angle:0}° {s.Opacity:0.00}")));
            Save(win, "played");
            double before = shown[^1].Angle;
            media.Song("Paper Lanterns", "Mira Vale", covers[1], 0);
            await Task.Delay(450);
            double mid = win.Orbit.Shown.First(s => s.Song.Title == "Glass Harbour").Angle;
            Save(win, "turning");
            await Task.Delay(1200);
            shown = win.Orbit.Shown.ToList();
            double after = shown.First(s => s.Song.Title == "Glass Harbour").Angle;
            check("a new song turns the list by one place, smoothly", mid > before + 0.5 && mid < after - 0.5 && Math.Abs(after - before - 15.5) < 0.1 && shown[^1].Song.Title == "Paper Lanterns" && shown[^1].Song.Cover is not null, $"{before:0.0}° {mid:0.0}° {after:0.0}°");
            settings.Orbit = false; settings.Update();
            await Task.Delay(700);
            check("off is off", ((UIElement)win.FindName("OrbitLayer")).Visibility == Visibility.Collapsed, "");
            win.Close();

            settings = new Settings { InMemoryOnly = true, Orbit = true, Background = LyricsBackground.Space, Style = LyricsStyle.Poster };
            media = new Player();
            var list = new SongList(media, settings, past, live);
            media.Song("Glass Harbour", "Mira Vale", covers[0], 13);
            async Task<LyricsWindow> Open(int w, int h, double scale, LyricsStyle style)
            {
                settings.Style = style;
                var x = new LyricsWindow(media, settings, new ColorFade(MediaSource.Now, ColorPair.Default), () => { }) { Songs = list };
                x.SetLyrics(await Views.Words(), LyricsState.Found);
                x.OpenOn(new Display("fake", "", -20000, -20000, w, h, scale, true));
                x.AskLyrics();
                await Task.Delay(2600);
                return x;
            }
            win = await Open(1920, 1080, 1, LyricsStyle.Poster);
            shown = win.Orbit.Shown.ToList();
            int here = shown.FindIndex(s => s.Song.Title == "Glass Harbour" && s.Opacity == 1);
            check("with Spotify the songs to come are below the current one", list.Ahead && here > 0 && shown.Count - here >= 3 && shown[here + 1].Song.Title == "Paper Lanterns", string.Join(", ", shown.Select(s => $"{s.Song.Title} {s.Angle:0}° {s.Opacity:0.00}")));
            Save(win, "queue");
            fake.Now = "Paper Lanterns"; fake.Next = ["Salt & Neon", "Northbound", "Low Tide"];
            media.Song("Paper Lanterns", "Mira Vale, Tidewater", covers[2], 0);
            await Task.Delay(100);
            check("the next song moves up at once, before Spotify answers", list.Items[list.Current].Title == "Paper Lanterns" && list.Items[list.Current + 1].Title == "Salt & Neon", "");
            fake.Now = "Something else";
            await Task.Delay(1700);
            check("a queue that belongs to another player is not shown", !list.Ahead && list.Items[list.Current].Title == "Paper Lanterns", "");
            win.Close();
            foreach (var (w, h, scale, style) in new[] { (1366, 768, 1.0, LyricsStyle.Fisheye), (2160, 3840, 2.0, LyricsStyle.Chat), (3440, 1440, 1.25, LyricsStyle.Constellation) })
            {
                settings.Clock = w switch { 1366 => ClockPlace.TopRight, 2160 => ClockPlace.BottomRight, _ => ClockPlace.BottomLeft };
                win = await Open(w, h, scale, style);
                var clock = (FrameworkElement)win.FindName("CornerClock");
                var root = (FrameworkElement)win.Content;
                var at = clock.TransformToAncestor(root).TransformBounds(new Rect(0, 0, clock.ActualWidth, clock.ActualHeight));
                bool right = settings.Clock != ClockPlace.BottomLeft, top = settings.Clock != ClockPlace.BottomRight;
                check($"{w}: the small clock is in its corner, and not on the song list", clock.IsVisible && ((FrameworkElement)win.FindName("ClockPanel")).Visibility == Visibility.Hidden && (right ? at.Right > root.ActualWidth * 0.95 && at.Right <= root.ActualWidth : at.Left < root.ActualWidth * 0.05) && (top ? at.Bottom < root.ActualHeight * 0.16 : at.Top > root.ActualHeight * 0.88), $"{at:0}");
                Save(win, $"{w}-{style}");
                win.Close();
            }
            live.Disconnect();
            check("\"Disconnect\" removes the key", !live.Connected && !File.Exists(Path.Combine(folder, "spotify.bin")) && !list.Ahead, "");
            fake.Refuse = false;
        }
        finally { try { Directory.Delete(folder, true); } catch (IOException) { } }
    }
}
