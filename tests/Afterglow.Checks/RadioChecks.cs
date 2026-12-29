using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Afterglow.Core;
using Afterglow.Dj;
using Afterglow.Services;
using Afterglow.Views;
using Track = Afterglow.Core.Track;

/// <summary>The random DJ for Spotify, against a pretend Spotify. Silent, off screen, and nothing goes to the internet.</summary>
static class RadioChecks
{
    sealed class Player : MediaSource
    {
        public override Task StartAsync() => Task.CompletedTask;
        public override Volume Volume { get; } = new DemoVolume();
        public override void PlayPause() => SetPlaying(!IsPlaying);
        public Action? Forward;
        public override void Next() => Forward?.Invoke();
        public override void Previous() { }
        public void Song(string title, string artist, string app = "Spotify.exe") { Clock.Reset(0); SetDuration(180); SetTrack(new Track(title, artist, "", app)); SetPlaying(true); }
    }

    /// <summary>Has 60 songs of every artist, and 30 results for most mashups, of which some are something else.</summary>
    sealed class Server : HttpMessageHandler
    {
        public List<string> Queue = [], List = [], Asked = [], Log = []; public string Now = ""; public byte[] Picture = [];
        public bool Active = true, Empty, Offline, Slow; public string Devices = "[]", Strange = "";
        static readonly string[] English = DjLanguage.All.First(l => l.Name == "English").Singers;
        readonly Dictionary<string, (string Title, string Artist)> _known = [];
        public event Action<string, string>? Playing;
        public (string Title, string Artist) Of(string uri) => _known[uri];
        string Make(string title, string artist) { string uri = "spotify:track:" + string.Concat((title + artist).Select(c => char.IsAsciiLetterOrDigit(c) ? c.ToString() : ((int)c).ToString("x"))); _known[uri] = (title, artist); return uri; }
        void Play(string uri) { Now = uri; Playing?.Invoke(Of(uri).Title, Of(uri).Artist); }
        public void Forward() { var from = Queue.Count > 0 ? Queue : List; if (from.Count == 0) return; string u = from[0]; from.RemoveAt(0); Play(u); }
        public IEnumerable<string> Coming => Queue.Concat(List);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage m, CancellationToken stop)
        {
            HttpResponseMessage Json(string s, HttpStatusCode c = HttpStatusCode.OK) => new(c) { Content = new StringContent(s, Encoding.UTF8, "application/json"), RequestMessage = m };
            var u = m.RequestUri!;
            if (Offline) throw new HttpRequestException("no network");
            if (u.Host == "accounts.spotify.com") return Json("{\"access_token\":\"a\",\"expires_in\":3600,\"refresh_token\":\"r\",\"scope\":\"user-read-playback-state user-read-currently-playing user-modify-playback-state\"}");
            if (u.Host == "i.scdn.co") return new(HttpStatusCode.OK) { Content = new ByteArrayContent(Picture) };
            if (u.Host != "api.spotify.com") Strange += u + " ";
            string what = $"{m.Method} {u.AbsolutePath["/v1/".Length..]}", body = m.Content is null ? "" : await m.Content.ReadAsStringAsync(stop);
            var q = u.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=')).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));
            Log.Add(what);
            switch (what)
            {
                case "GET search":
                    if (Slow) await Task.Delay(300, stop);
                    int from = int.Parse(q["offset"]);
                    if (int.Parse(q["limit"]) != 10 || q["type"] != "track") Strange += u + " ";
                    lock (Asked) Asked.Add(q["q"]);
                    var made = new List<string>();
                    if (!Empty) lock (_known) for (int i = from; i < from + 10; i++)
                    {
                        if (Regex.Match(q["q"], "^artist:\"(.+)\"$") is { Success: true } a)
                        {
                            if (i >= 60) break;
                            string by = a.Groups[1].Value;
                            made.Add(i % 10 == 3 ? Make($"Tune {i / 2}", "Some Cover Band") : i % 10 == 5 ? Make($"Tune {i} (Karaoke Version)", by) : i % 10 == 7 ? Make($"Tune {i - 1} - Remastered", by) : i % 10 == 9 && English.Contains(by) ? Make($"Tune {i}", by + ", Arijit Singh") : Make($"Tune {i}", by));
                        }
                        // Marathi has no mashups at all, and the others have few.
                        else if (i < 30 && !q["q"].Contains("marathi", StringComparison.OrdinalIgnoreCase)) made.Add(i % 3 == 0 ? Make($"Hits {i}", "Various") : i % 3 == 1 && English.Any(q["q"].Contains) ? Make($"{q["q"]} x Bollywood {i}", "DJ Teststreet") : Make($"{q["q"]} {i} (Mashup)", "DJ Teststreet"));
                    }
                    string One(string uri) => $"{{\"name\":{JsonSerializer.Serialize(Of(uri).Title)},\"uri\":\"{uri}\",\"artists\":[{{\"name\":{JsonSerializer.Serialize(Of(uri).Artist)}}}],\"album\":{{\"images\":[{{\"url\":\"https://i.scdn.co/image/x\",\"width\":300}}]}}}}";
                    lock (_known) return Json($"{{\"tracks\":{{\"items\":[{string.Join(",", made.Select(One))}]}}}}");
                case "GET me/player/devices": return Json($"{{\"devices\":{Devices}}}");
            }
            if (!Active && !q.ContainsKey("device_id")) return Json("{}", HttpStatusCode.NotFound);
            switch (what)
            {
                case "POST me/player/next": Forward(); break;
                case "POST me/player/queue": Queue.Add(q["uri"]); break;
                case "PUT me/player/play":
                    var uris = JsonDocument.Parse(body).RootElement.GetProperty("uris").EnumerateArray().Select(e => e.GetString()!).ToList();
                    (List, Active) = ([.. uris.Skip(1)], true);
                    Play(uris[0]);
                    break;
                default: Strange += what + " "; break;
            }
            return new(HttpStatusCode.NoContent) { RequestMessage = m };
        }
    }

    static async Task Answer(string url)
    {
        var q = new Uri(url).Query[1..].Split('&').Select(p => p.Split('=')).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));
        using var h = new HttpClient();
        (await h.GetAsync(q["redirect_uri"] + "?code=x&state=" + Uri.EscapeDataString(q["state"]))).Dispose();
    }

    public static async Task RunAsync(Action<string, bool, string> check, string? pictures)
    {
        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LyricsWindow.Quiet = true;
        var web = new Server();
        using (var ms = new MemoryStream()) { var e = new JpegBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(SideControls.Covers[1].Image)); e.Save(ms); web.Picture = ms.ToArray(); }
        var spotify = new Spotify(null, web, u => _ = Answer(u)) { Pause = TimeSpan.FromMilliseconds(2) };
        var player = new Player { Forward = web.Forward };
        web.Playing += (t, a) => player.Song(t, a);
        var s = new Settings { InMemoryOnly = true, Orbit = false };
        var dj = new SpotifyDj(spotify, player, s, new Random(4));
        static async Task<bool> Until(Func<bool> done, double seconds = 4) { for (int i = 0; i < seconds * 100; i++) { if (done()) return true; await Task.Delay(10); } return done(); }
        string[] Titles() => [.. dj.Next.Select(p => p.Song.Uri!)];

        await dj.StartAsync();
        check("without a connection it says so and asks for nothing", !dj.On && dj.Problem is not null && web.Log.Count == 0, dj.Problem ?? "");
        await spotify.ConnectAsync("0123456789abcdef0123456789abcdef");

        // ---- which songs ----
        (s.Dj.Languages, s.Dj.SpotifyMix) = (["Hindi", "Korean"], SpotifyMix.Songs);
        await dj.StartAsync();
        var all = dj.Next.Prepend(dj.Current!).ToList();
        check("Start plays a random mix of songs", dj.On && all.Count == SpotifyDj.First && web.Now == all[0].Song.Uri && Titles().SequenceEqual(web.Coming), $"{all.Count} songs, {dj.Problem}");
        check("only from the languages that were chosen", all.Select(p => p.Language).Distinct().Order().SequenceEqual(["Hindi", "Korean"]) && all.All(p => DjLanguage.All.First(l => l.Name == p.Language).Singers.Contains(p.Song.Artist)), string.Join(", ", all.Select(p => p.Song.Artist).Distinct()));
        check("no karaoke, and no song twice in another version", all.All(p => !p.Song.Title.Contains("Karaoke")) && all.Select(p => p.Song.Artist + p.Song.Title.Replace(" - Remastered", "")).Distinct().Count() == all.Count, "");
        check("it does not ask Spotify more than it needs", web.Asked.Count == 8, $"{web.Asked.Count} searches");
        check("many artists come along", all.Select(p => p.Song.Artist).Distinct().Count() >= 6, $"{all.Select(p => p.Song.Artist).Distinct().Count()} artists in {all.Count} songs");
        check("the languages take turns", all.Zip(all.Skip(1)).Count(p => p.First.Song.Artist == p.Second.Song.Artist) <= 2, string.Join(", ", all.Select(p => p.Song.Artist)));

        // ---- going on ----
        var heard = new List<string> { web.Now };
        bool same = true;
        for (int i = 0; i < 70; i++)
        {
            web.Forward();
            heard.Add(web.Now);
            await Until(() => Titles().SequenceEqual(web.Coming), 1);
            same &= dj.Current?.Song.Uri == web.Now && Titles().SequenceEqual(web.Coming);
        }
        check("it never runs out, never repeats, and always knows what comes next", dj.On && same && heard.Distinct().Count() == 71 && web.Coming.Any(), $"{heard.Distinct().Count()} different of {heard.Count}, {web.Asked.Count} searches");
        check("adding songs needs few searches", web.Asked.Count <= 40, $"{web.Asked.Count}");

        // ---- mashups ----
        (s.Dj.Languages, s.Dj.SpotifyMix) = (["Tamil", "Spanish", "English"], SpotifyMix.Mashups);
        int queued = web.Queue.Count;
        await dj.StartAsync();
        var fresh = dj.Next.Prepend(dj.Current!).ToList();
        check("Mashups plays finished mashups only", dj.On && fresh.Count >= 10 && fresh.All(p => p.Mashup && p.Song.Title.Contains("Mashup")), $"{fresh.Count}: {string.Join(", ", fresh.Take(3).Select(p => p.Song.Title))}");
        check("songs of the old mix that Spotify still has in its queue are not shown", queued > 2 && Titles().SequenceEqual(web.List), $"{queued} were in the queue");
        var first = dj.Next[0];
        web.Forward();
        check("and passed over when they come", dj.On && await Until(() => dj.Current == first) && web.Queue.Count == 0 && web.Now == first.Song.Uri, $"{dj.Current?.Song.Title}, {web.Queue.Count} left");

        // ---- only English ----
        dj.Calm = TimeSpan.FromMilliseconds(80);
        (s.Dj.Languages, s.Dj.SpotifyMix) = (["Hindi"], SpotifyMix.Both);
        await dj.StartAsync();
        for (int i = 0; i < 22; i++) { web.Forward(); await Task.Delay(5); }
        await Until(() => web.Queue.Count >= 8);
        int hindi = web.Queue.Count;
        s.Dj.Languages = ["Hindi", "English"];
        check("one more language does not break off the mix", !dj.Rechoose(), "");
        s.Dj.Languages = ["English"];
        bool told = dj.Rechoose(); dj.Rechoose();
        check("choosing only English during a Hindi mix starts a new one by itself", told && await Until(() => !dj.Busy && dj.Current?.Language == "English"), dj.Current?.Reason ?? "");
        var played = new List<DjPick>();
        for (int i = 0; i < 60; i++) { web.Forward(); await Until(() => dj.Current?.Song.Uri == web.Now, 1); await Task.Delay(3); played.Add(dj.Current!); }
        check("then 60 songs, all of them English", hindi >= 8 && dj.On && played.All(p => p.Language == "English" && !p.Song.Artist.Contains("Arijit") && !p.Song.Title.Contains("Bollywood")) && played.Any(p => p.Mashup) && played.Any(p => !p.Mashup), $"{hindi} Hindi ones were waiting; {played.Count(p => p.Mashup)} mashups; {played.FirstOrDefault(p => p.Song.Title.Contains("Bollywood"))?.Song.Title}");
        s.Dj.Languages = ["Hindi"];
        await dj.StartAsync();
        for (int i = 0; i < 22; i++) { web.Forward(); await Task.Delay(5); }
        await Until(() => web.Queue.Count >= 8);
        dj.Stop(); s.Dj.Languages = ["English"];
        await dj.StartAsync();
        web.Forward();
        check("the same after Stop, when the old songs are still in Spotify's queue", await Until(() => dj.On && dj.Current?.Song.Uri == web.Now && dj.Current.Language == "English" && web.Queue.Count == 0), $"{dj.Current?.Reason}, {web.Queue.Count} left");
        var en = DjLanguage.All.First(l => l.Name == "English"); var hi = DjLanguage.All.First(l => l.Name == "Hindi");
        bool Fit(string title, string artist, DjLanguage l, bool mashup = true) => Tongue.Fits(new Spotify.Song(title, artist, null), l, mashup);
        check("English mashups are told from others", Fit("Dua Lipa & The Weeknd Mashup", "Carneyval", en) && Fit("Ed Sheeran Mashup", "Someone", en) && !Fit("Love Mashup 2024", "DJ Someone", en) && !Fit("Ed Sheeran x Arijit Singh Mashup", "Someone", en)
            && !Fit("Tum Hi Ho / Shape of You (Mashup)", "Ed Sheeran", en) && !Fit("Hindi English Mashup", "Dua Lipa", en) && !Fit("Dua Lipa \u092E\u0948\u0936\u0905\u092A", "Someone", en) && !Fit("Coldplay x BTS Mashup", "BTS", en), "");
        check("and songs too", Fit("Yellow", "Coldplay", en, false) && !Fit("Sapphire (feat. Arijit Singh)", "Ed Sheeran", en, false) && Fit("Hindi Mashup", "DJ", hi) && Fit("Love Mashup", "DJ", hi) && !Fit("Punjabi Mashup", "DJ", hi), "");
        s.Dj.Languages = ["Tamil", "Spanish", "English"];
        s.Dj.SpotifyMix = SpotifyMix.Both; web.Queue.Clear(); dj.Leave();
        await dj.StartAsync();
        all = [.. dj.Next.Prepend(dj.Current!)];
        check("Both plays songs and mashups", all.Count(p => p.Mashup) is > 5 && all.Count(p => !p.Mashup) > 5, $"{all.Count(p => p.Mashup)} mashups of {all.Count}");
        (s.Dj.Languages, s.Dj.SpotifyMix) = (["Marathi"], SpotifyMix.Mashups);
        web.Asked.Clear();
        await dj.StartAsync();
        check("a language without mashups is said, and what plays goes on", dj.Problem?.Contains("another language") == true && web.Asked.Count <= 48 && web.Now != "", $"{dj.Problem} ({web.Asked.Count} searches)");
        s.Dj.Languages = []; s.Dj.SpotifyMix = SpotifyMix.Songs; web.Queue.Clear(); dj.Leave();
        var many = new HashSet<string>();
        for (int i = 0; i < 7; i++) { await dj.StartAsync(); foreach (var p in dj.Next.Prepend(dj.Current!)) many.Add(p.Language); }
        check("no choice means all languages", many.Count >= 4 && many.Count <= DjLanguage.All.Length, $"{many.Count} of {DjLanguage.All.Length} in 7 mixes");

        // ---- the user is in charge ----
        player.Song("My own song", "Me"); player.Song("Video", "Somebody", "chrome.exe");
        check("a song of the user's own in between changes nothing", dj.On, "");
        player.Song("My own song 2", "Me"); player.Song("My own song 3", "Me");
        int asked = web.Asked.Count;
        check("after three it understands that the user listens to something else", !dj.On && dj.Next.Count == 0, "");
        player.Song("My own song 4", "Me"); await Task.Delay(30);
        check("and then it leaves Spotify alone", web.Asked.Count == asked, "");
        await dj.StartAsync(); dj.Stop();
        check("Stop pauses Spotify", !dj.On && !player.IsPlaying, "");
        web.Slow = true;
        var late = dj.StartAsync(); await Task.Delay(50); dj.Leave(); web.Log.Clear(); await late;
        check("switching off while it still chooses starts nothing", !dj.On && !dj.Busy && !web.Log.Contains("PUT me/player/play"), "");
        web.Slow = false;

        // ---- trouble ----
        web.Active = false;
        await dj.StartAsync();
        check("if Spotify does not answer, it says what to do", !dj.On && dj.Problem?.Contains("Press Play once") == true, dj.Problem ?? "");
        int woken = 0;
        spotify.Wake = () => { woken++; return Task.FromResult(false); };
        await dj.StartAsync();
        check("when it can't be woken either, it says the same and does not go on trying", !dj.On && dj.Problem?.Contains("Press Play once") == true && woken == 1, $"{woken}");
        // Spotify needs a moment, and plays the song of last time until then.
        spotify.Wake = () => { woken++; async void Later() { player.Song("The song of last time", "Someone"); await Task.Delay(60); web.Active = true; } Later(); return Task.FromResult(true); };
        web.Log.Clear();
        await dj.StartAsync();
        check("Spotify that is open but asleep is woken up, and then the mix plays", dj.On && dj.Problem is null && woken == 2 && web.Now == dj.Current!.Song.Uri && player.Track!.Title == dj.Current.Song.Title, $"{dj.Problem} after {web.Log.Count(l => l == "PUT me/player/play")} tries");
        dj.Leave(); web.Active = false;
        spotify.Wake = () => { async void Later() { await Task.Delay(40); web.Devices = $"[{{\"id\":\"this\",\"name\":\"{Environment.MachineName}\",\"type\":\"Computer\"}}]"; } Later(); return Task.FromResult(true); };
        await dj.StartAsync();
        check("the same when it was closed and has just opened", dj.On && dj.Problem is null, dj.Problem ?? "");
        dj.Leave(); web.Active = false; web.Devices = "[]"; woken = 0;
        spotify.Wake = () => { woken++; return Task.FromResult(true); };
        web.Log.Clear();
        string? alone = await spotify.PlayAsync(new Spotify.Song("Tune 1", "Arijit Singh", null, "spotify:track:abc"), false);
        check("a song chosen by hand wakes it as well, and it gives up after a while", alone == Spotify.NoPlayer && woken == 1 && web.Log.Count(l => l == "PUT me/player/play") == 20, $"{alone}");
        spotify.Wake = null;
        web.Devices = $"[{{\"id\":\"tv\",\"name\":\"TV\",\"type\":\"TV\"}},{{\"id\":\"this\",\"name\":\"{Environment.MachineName}\",\"type\":\"Computer\"}}]";
        await dj.StartAsync();
        check("if Spotify is open but quiet, it starts there", dj.On && dj.Problem is null, dj.Problem ?? "");
        dj.Leave(); web.Offline = true;
        await dj.StartAsync();
        check("without the internet it says so", !dj.On && dj.Problem == Spotify.Offline, dj.Problem ?? "");
        web.Offline = false; web.Empty = true;
        await dj.StartAsync();
        check("when nothing is found it says so", !dj.On && dj.Problem?.Contains("no songs") == true, dj.Problem ?? "");
        web.Empty = false;
        check("it only asks Spotify what it should", web.Strange == "", web.Strange);

        var keep = JsonSerializer.Deserialize<DjSettings>(JsonSerializer.Serialize(new DjSettings { Languages = ["Hindi", "Klingon", "Hindi"], SpotifyMix = SpotifyMix.Mashups }))!;
        keep.Clamp();
        var none = JsonSerializer.Deserialize<DjSettings>("{\"Languages\":null}")!; none.Clamp();
        check("the choice is kept, and strange ones are left out", keep.Languages.SequenceEqual(["Hindi"]) && keep.SpotifyMix == SpotifyMix.Mashups && none.Languages.Count == 0, "");
        check("no language is there twice", DjLanguage.All.Select(l => l.Name).Distinct().Count() == DjLanguage.All.Length && DjLanguage.All.All(l => l.Singers.Length >= 5 && l.Singers.Concat(l.Words).All(x => x.Trim().Length > 0)), $"{DjLanguage.All.Length} languages");

        // ---- the window ----
        s.Dj.Languages = [];
        var media = new MediaSwitch(player);
        using var mode = new DjMode(s, media, player, null, () => new SilentOutput(), null) { Spotify = dj, Deck = new SpotifyDeck(player, media, new SongBook(null), s.Dj, _ => false, null) };
        mode.Turn(true);
        int skips = 0, setups = 0;
        var desk = new DjWindow(mode, s, () => { }, () => { skips++; web.Forward(); }, () => setups++);
        desk.Place(s);
        desk.Show();
        desk.Room!.Go(2);
        var page = desk.Room.Radio!;
        void Click(ButtonBase b) { if (b is ToggleButton t) t.IsChecked = b is RadioButton || t.IsChecked != true; b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }
        void Shot(string name) { if (pictures is null) return; desk.UpdateLayout(); Views.Save((FrameworkElement)VisualTreeHelper.GetParent(desk.Root), Path.Combine(pictures, name + ".png"), 1, Color.FromRgb(0x13, 0x12, 0x19)); }
        check("the random mix has its own page", page.Start.IsVisible && page.Start.Content is "Start the DJ" && page.Languages["All languages"].IsChecked == true, $"{page.Start.Content}");
        await Task.Delay(200); Shot("radio-1-before");
        Click(page.Languages["Hindi"]); Click(page.Languages["Punjabi"]); Click(page.Mixes[SpotifyMix.Mashups]);
        check("the page says in words what plays", page.Plays.Contains("Hindi and Punjabi songs"), page.Plays);
        check("languages and mashups can be chosen", s.Dj.Languages.SequenceEqual(["Hindi", "Punjabi"]) && s.Dj.SpotifyMix == SpotifyMix.Mashups && page.Languages["All languages"].IsChecked == false && page.Languages["Hindi"].IsChecked == true, string.Join(", ", s.Dj.Languages));
        Click(page.Mixes[SpotifyMix.Both]);
        Click(page.Start);
        await Until(() => dj.On && !dj.Busy);
        await Task.Delay(300);
        check("Start the DJ plays, and shows what plays and what comes", dj.On && page.Said.StartsWith("Now: " + dj.Current!.Song.Title) && page.Rows == 20 && page.Upcoming.IsVisible && page.Skip.IsVisible && page.Stop.IsVisible && page.Start.Content is "New mix", page.Said);
        check("the desk for own files says who plays", desk.OtherText.Text.StartsWith("The DJ is playing on Spotify"), desk.OtherText.Text);
        Shot("radio-2-playing");
        string was = web.Now;
        Click(page.Skip);
        check("Skip goes to the next one", skips == 1 && web.Now != was && page.Said.Contains(dj.Current!.Song.Title), page.Said);
        Click(page.Languages["All languages"]);
        check("All languages takes the choice back", s.Dj.Languages.Count == 0 && page.Languages["Hindi"].IsChecked == false && page.Languages["All languages"].IsChecked == true, "");
        Click(page.Stop);
        check("Stop ends it", !dj.On && !page.Skip.IsVisible && page.Rows == 0 && page.Start.Content is "Start the DJ", $"{page.Rows}");
        await dj.StartAsync();
        mode.Turn(false);
        check("switching DJ Mode off ends it too, and the music goes on", !dj.On && player.IsPlaying, "");
        spotify.Disconnect();
        Click(page.Start);
        check("without a connection the button leads to it", setups == 1 && page.Start.Content is "Connect Spotify", $"{page.Start.Content}");
        Shot("radio-3-connect");
        desk.Close();
    }
}
