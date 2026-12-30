using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows.Media;
using System.Windows.Threading;
using Afterglow.Core;
using Afterglow.Services;
using NAudio.Wave;

// Usage:
//   dotnet run --project tests/Afterglow.Checks              logic checks (fast, offline)
//   dotnet run --project tests/Afterglow.Checks -- media     plays a quiet test song and reads it back through Windows
//   dotnet run --project tests/Afterglow.Checks -- lyrics    one live LRCLIB lookup (prints counts only)
//   dotnet run --project tests/Afterglow.Checks -- views DIR draws every view to PNG files, off screen (add windows, lyrics or stars for a part)
//   dotnet run --project tests/Afterglow.Checks -- cover     the cover page with pauses, skips and missing lyrics, off screen
//   dotnet run --project tests/Afterglow.Checks -- stars     the constellation on the real window: nothing may ever overlap
//   dotnet run --project tests/Afterglow.Checks -- fisheye [DIR]  the bent words with fast, long and foreign songs on four screens
//   dotnet run --project tests/Afterglow.Checks -- chat [DIR]     the message bubbles, map cards and typing dots, likewise
//   dotnet run --project tests/Afterglow.Checks -- icons [DIR]    every matching icon on one sheet
//   dotnet run --project tests/Afterglow.Checks -- controls  the side buttons, volume and background picture, off screen
//   dotnet run --project tests/Afterglow.Checks -- panel     the quick light panel, off screen
//   dotnet run --project tests/Afterglow.Checks -- screens   awkward words on screens of all shapes, over bright and dark covers
//   dotnet run --project tests/Afterglow.Checks -- displays  two displays: every role, unplugging, plugging in, and staying in time
//   dotnet run --project tests/Afterglow.Checks -- two [DIR]  two-screen mode with its Edit panel: changes during a song, dragging, pausing, swapping, unplugging
//   dotnet run --project tests/Afterglow.Checks -- space [DIR [planets|rest]]  every planet, view, motion and filter, and the solar system
//   dotnet run --project tests/Afterglow.Checks -- poster [DIR]           the Poster style on several screens
//   dotnet run --project tests/Afterglow.Checks -- match [DIR]            the space background that is chosen for each song
//   dotnet run --project tests/Afterglow.Checks -- ring [DIR]             the round visualizer: frequencies, smoothness, pictures
//   dotnet run --project tests/Afterglow.Checks -- edit DIR                a picture of the whole Edit panel
//   dotnet run --project tests/Afterglow.Checks -- desktop [DIR]  the lyrics over the desktop: click-through, place, size, every style
//   dotnet run --project tests/Afterglow.Checks -- menu [DIR]     every choice of the tray menu
//   dotnet run --project tests/Afterglow.Checks -- fonts [DIR]    every font, small and large, in every style
//   dotnet run --project tests/Afterglow.Checks -- app --demo --tray   the whole app with its shortcuts, off screen
//   Afterglow.Checks store FILE                              inside the Store package only: its folder, start-up switch and media access
//   dotnet run --project tests/Afterglow.Checks -- speed     frame rate, CPU use and window behaviour, off screen

static class Program
{
    static int _failed, _passed;

    static void Check(string name, bool ok, string detail = "")
    {
        if (ok) _passed++; else _failed++;
        Console.WriteLine($"{(ok ? "  ok  " : " FAIL ")} {name}{(detail.Length > 0 ? "  [" + detail + "]" : "")}");
    }

    [STAThread]
    static int Main(string[] args)
    {
        Afterglow.Views.LyricsWindow.Survive = false;      // an error must be seen here
        switch (args.FirstOrDefault())
        {
            case "media": Run(MediaRoundTrip); break;
            case "player": Run(() => FakePlayer.RunAsync(args.Length > 1 ? int.Parse(args[1]) : 30)); break;
            case "lyrics": Run(LiveLyrics); break;
            case "languages": Run(LiveLanguages); break;
            case "views": Run(() => Views.DrawAsync(args.Length > 1 ? args[1] : ".", args.Length > 2 ? args[2] : "")); break;
            case "bench": Bench.Run(); break;
            case "stars": Run(() => Stars.WindowAsync(Check)); break;
            case "screens": Run(() => Stars.ScreensAsync(Check, args.Length > 1 ? args[1] : null)); break;
            case "fisheye": Run(() => Styles.FisheyeAsync(Check, args.Length > 1 ? args[1] : null, args.Length > 2 ? int.Parse(args[2]) : null)); break;
            case "chat": Run(() => Styles.ChatAsync(Check, args.Length > 1 ? args[1] : null, args.Length > 2 ? int.Parse(args[2]) : null)); break;
            case "poster": Run(() => Styles.PosterAsync(Check, args.Length > 1 ? args[1] : null)); break;
            case "icons": Run(() => Styles.IconsAsync(Check, args.Length > 1 ? args[1] : null)); break;
            case "controls": Run(() => SideControls.WindowAsync(Check)); break;
            case "panel": Run(() => PanelChecks.RunAsync(Check, args.Length > 1 ? args[1] : null)); break;
            case "store": Run(() => StoreChecks.RunAsync(Check)); break;
            case "cover": Run(() => Cover.WindowAsync(Check)); break;
            case "two": Run(() => TwoChecks.RunAsync(Check, args.Length > 1 ? args[1] : null)); break;
            case "space": Run(() => SpaceChecks.RunAsync(Check, args.Length > 1 ? args[1] : null, args.Length > 2 ? args[2] : "")); break;
            case "ring": Run(() => RingChecks.RunAsync(Check, args.Length > 1 ? args[1] : null)); break;
            case "orbit": Run(() => OrbitChecks.RunAsync(Check, args.Length > 1 ? args[1] : null)); break;
            case "songs": Run(() => SongChecks.RunAsync(Check, args.Length > 1 ? args[1] : null)); break;
            case "wallpaper": Run(() => WallpaperChecks.RunAsync(Check, args.Length > 1 ? args[1] : null)); break;
            case "picker": Run(() => PickerChecks.RunAsync(Check, args.Length > 1 ? args[1] : null)); break;
            case "match": Run(() => MatchChecks.RunAsync(Check, args.Length > 1 ? args[1] : null)); break;
            case "paused": Run(() => Views.PausedAsync(Check)); break;
            case "inside": Run(() => Views.InsideAsync(Check, args.Length > 1 ? args[1] : null)); break;
            case "behind": Run(() => WallpaperChecks.BehindAsync(Check)); break;
            case "edit": Run(() => RingChecks.PanelAsync(args[1])); break;
            case "sharp": Run(() => SpaceChecks.SharpAsync(args[1])); break;
            case "thumbs": Run(() => SpaceChecks.ThumbsAsync(args[1])); break;
            case "shader": ShaderMaker.Run(args[1], args[2]); break;
            case "sheet": SkyMaker.Sheet(args[1], int.Parse(args[2]), int.Parse(args[3]), args[4..]); break;
            case "sky": SkyMaker.Run(args[1], args[2], args.Length > 3 ? args[3] : ""); break;
            case "displays": Run(() => ScreenChecks.RunAsync(Check, args.Length > 1 ? args[1] : null)); break;
            case "desktop": Run(() => DesktopChecks.RunAsync(Check, args.Length > 1 ? args[1] : null)); break;
            case "menu": Run(() => MenuChecks.RunAsync(Check, args.Length > 1 ? args[1] : null)); break;
            case "scripts": Run(() => Styles.ScriptsAsync(Check, args.Length > 1 ? args[1] : null, args.Length > 2 ? args[2] : "")); break;
            case "fonts": Run(() => Styles.FontsAsync(Check, args.Length > 1 ? args[1] : null, args.Length > 2 ? args[2] : "")); break;
            case "start": StartChecks.Run(); break;
            case "skip": SkipChecks.Run(Check, args.Length > 1 && int.TryParse(args[1], out int rounds) ? rounds : 5); break;
            case "app": Cover.App(Check); break;
            case "speed": Run(() => args.Length > 1 ? Views.SpeedAllAsync(Check, args[1]) : Views.SpeedAsync(Check)); break;
            default: Logic(); Cover.Logic(Check); Emojis.Logic(Check); Lights.Logic(Check); Stars.Logic(Check); SideControls.Logic(Check); TwoChecks.Logic(Check); Styles.Logic(Check); MatchChecks.Logic(Check); break;
        }
        Console.WriteLine($"{_passed} passed, {_failed} failed");
        return _failed == 0 ? 0 : 1;
    }

    static void Run(Func<Task> work)
    {
        var d = Dispatcher.CurrentDispatcher;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(d));
        Exception? error = null;
        async void Go() { try { await work(); } catch (Exception ex) { error = ex; } finally { d.InvokeShutdown(); } }
        d.BeginInvoke(Go);
        Dispatcher.Run();
        if (error is not null) Check("no exception", false, error.ToString());
    }

    static void Logic()
    {
        // --- song clock
        double now = 0;
        var clock = new PlaybackClock(() => now) { Duration = 200 };
        clock.Report(10); clock.SetPlaying(true);
        now = 2; Check("clock runs", Math.Abs(clock.Position - 12) < 1e-6);
        clock.Report(12.3);
        Check("small correction is not a jump", Math.Abs(clock.Position - 12) < 1e-6);
        double last = clock.Position; bool mono = true;
        for (int i = 0; i < 300; i++) { now += 0.0167; mono &= clock.Position >= last; last = clock.Position; }
        Check("clock converges", Math.Abs(clock.Position - (12.3 + now - 2)) < 0.01);
        clock.Report(clock.Position - 0.45); last = clock.Position;
        for (int i = 0; i < 300; i++) { now += 0.0167; mono &= clock.Position >= last; last = clock.Position; }
        Check("clock never runs backwards when corrected", mono);
        clock.Report(90); Check("seek jumps", Math.Abs(clock.Position - 90) < 1e-6);
        clock.SetPlaying(false); now += 50; Check("pause holds", Math.Abs(clock.Position - 90) < 1e-6);
        clock.SetPlaying(true); now += 1; Check("resume continues", Math.Abs(clock.Position - 91) < 1e-6);
        now += 500; Check("clock stops at the end", clock.Position == 200);

        // --- lyrics
        var lines = LrcParser.Parse("[ti:x]\n[00:10.50]one two three\n[00:12.00]\n[00:20.00][00:30.00]again now\n", 40);
        Check("lrc lines", lines.Count == 3 && lines[0].Start == 10.5 && lines[2].Start == 30, $"{lines.Count}");
        Check("blank line ends the previous one", lines[0].End == 12);
        Check("estimated words fit the line", lines[0].Words[0].Start == 10.5 && lines[0].Words[^1].End <= 12);
        Check("longer words last longer", Dur(lines[0].Words[2]) > Dur(lines[0].Words[1]));
        var tagged = LrcParser.Parse("[00:05.00]<00:05.00>slow <00:06.50>fast <00:07.00>end");
        Check("word tags are used", tagged[0].Words.Count == 3 && tagged[0].Words[1].Start == 6.5 && tagged[0].Words[1].End == 7);
        Check("offset tag", Math.Abs(LrcParser.Parse("[offset:500]\n[00:10.00]hi")[0].Start - 9.5) < 1e-9);
        var slow = LrcParser.Estimate("just a few", 0, 60);
        Check("words don't stretch over a long pause", slow[^1].End < 4, $"{slow[^1].End:0.0}s");
        Check("text without spaces is split", LrcParser.Estimate("\u4F60\u597D\u4E16\u754C\u4F60\u597D\u4E16", 0, 4).Count == 3);

        var tl = LyricsTimeline.FromLrc(DemoMedia.Lyrics, 48)!;
        Check("only a few words at a time", tl.Phrases.All(p => p.Words.Count is >= 1 and <= 4), $"{tl.Phrases.Count} phrases");
        Check("phrases in order, no overlap", tl.Phrases.Zip(tl.Phrases.Skip(1)).All(z => z.First.End <= z.Second.Start + 1e-9));
        Check("find: before, during, gap", tl.Find(0) == -1 && tl.Find(3.01) == 0 && tl.Find(26) == -1);
        Check("empty lyrics", LyricsTimeline.FromLrc("") is null && LyricsTimeline.FromLrc("no tags here") is null);

        // --- icon fonts
        foreach (var name in new[] { "Segoe Fluent Icons", "Segoe MDL2 Assets" })
        {
            var face = new Typeface(name);
            if (!face.TryGetGlyphTypeface(out var g) || !g.FamilyNames.Values.Contains(name)) { Console.WriteLine($"       ({name} is not installed here)"); continue; }
            var missing = new[] { WordIcons.MusicNote, "\uE892", "\uE893", "\uE768", "\uE769", "\uE8BB", "\uE713" }.Where(s => !g.CharacterToGlyphMap.ContainsKey(s[0])).Select(s => $"{(int)s[0]:X}").ToList();
            Check($"all icons exist in {name}", missing.Count == 0, string.Join(",", missing));
        }

        // --- colours
        var red = Palette.Extract(Pixels(i => i % 5 == 0 ? ((byte)20, (byte)60, (byte)230) : ((byte)225, (byte)30, (byte)30)));
        Check("two dominant colours", red.A.R > 200 && red.B.B > 200, $"{red.A} {red.B}");
        var mono1 = Palette.Extract(Pixels(_ => (30, 200, 60)));
        Check("one-colour cover still gives two", Palette.HueDistance(Hue(mono1.A), Hue(mono1.B)) > 30);
        var grey = Palette.Extract(Pixels(i => ((byte)(i % 256), (byte)(i % 256), (byte)(i % 256))));
        Check("grey cover works", grey.A != grey.B);
        Check("dark blue becomes readable", Palette.Luminance(Palette.ForText(Color.FromRgb(0, 0, 200))) >= 0.3);
        double ft = 0;
        var fade = new ColorFade(() => ft, new(Colors.Red, Colors.Red));
        fade.To(new(Colors.Blue, Colors.Blue)); ft = 0.5; var mid = fade.Current.A; ft = 1.01;
        Check("colours fade over one second", mid.R is > 100 and < 160 && fade.Current.A == Colors.Blue && !fade.Active);

        // --- bass detection
        var kick = Meter(t => t % 0.5 < 0.08 ? 0.5 * Math.Sin(2 * Math.PI * 60 * t) : 0);
        Check("kick drum pulses", kick.Hit > 0.7 && kick.Idle < 0.15, $"hit {kick.Hit:0.00}, rest {kick.Idle:0.00}");
        var quiet = Meter(t => t % 0.5 < 0.08 ? 0.01 * Math.Sin(2 * Math.PI * 60 * t) : 0);
        Check("works at low volume", quiet.Hit > 0.7, $"hit {quiet.Hit:0.00}");
        var voice = Meter(t => (t % 0.5 < 0.08 ? 0.3 * Math.Sin(2 * Math.PI * 60 * t) : 0) + 0.3 * Math.Sin(2 * Math.PI * 1000 * t));
        Check("ignores higher sounds", voice.Idle < 0.15, $"rest {voice.Idle:0.00}");

        // --- security software that takes its time and then says no
        {
            var (read, write) = (AutoStart.Read, AutoStart.Write);
            try
            {
                string? there = "\"C:\\old\\Afterglow.exe\" --tray"; int writes = 0;
                AutoStart.Read = () => there;
                AutoStart.Write = _ => { writes++; Thread.Sleep(1500); throw new UnauthorizedAccessException(); };
                var took = System.Diagnostics.Stopwatch.StartNew();
                var repair = AutoStart.Repair();
                double waited = took.Elapsed.TotalMilliseconds;
                repair.Wait();
                Check("a blocked start with Windows does not hold up the app", waited < 200 && writes == 1 && !repair.IsFaulted, $"{waited:0} ms, {writes} tries");
                AutoStart.Write = c => { writes++; there = c; };
                AutoStart.Repair().Wait();
                Check("start with Windows follows a moved .exe", there!.Contains(Environment.ProcessPath!) && writes == 2, there);
                AutoStart.Repair().Wait();
                there = null; AutoStart.Repair().Wait();
                Check("and is left alone when it is right already, or off", writes == 2 && there is null, $"{writes} writes");
            }
            finally { (AutoStart.Read, AutoStart.Write) = (read, write); }
        }

        // --- start with Windows (left alone if the real app has it switched on)
        if (!AutoStart.Enabled)
        {
            try
            {
                AutoStart.Enabled = true;
                bool on = AutoStart.Enabled;
                AutoStart.Enabled = false;
                Check("start with Windows can be switched on and off", on && !AutoStart.Enabled);
            }
            catch (UnauthorizedAccessException) { Console.WriteLine("       (start with Windows: blocked here, probably by security software)"); }
        }

        // --- LRCLIB client against canned replies
        Check("title clean-up", LyricsService.CleanTitle("Song (feat. X) - Remastered 2011") == "Song" && LyricsService.CleanTitle("Song (Part 2)") == "Song (Part 2)");
        Check("artist clean-up", LyricsService.CleanArtist("Some Band - Topic") == "Some Band" && LyricsService.CleanArtist("A, B") == "A");
        LyricsClient().GetAwaiter().GetResult();
    }

    static async Task LyricsClient()
    {
        var folder = Path.Combine(Path.GetTempPath(), "afterglow-check-" + Guid.NewGuid().ToString("N"));
        var track = new Track("Tune", "Band", "Record", "x");
        try
        {
            var web = new FakeWeb { Reply = u => u.Contains("/get?") ? (HttpStatusCode.OK, """{"syncedLyrics":"[00:01.00]la"}""") : (HttpStatusCode.NotFound, "") };
            var r = await new LyricsService(folder, web).GetAsync(track, 180, default);
            Check("exact match", r is { Outcome: LyricsService.Outcome.Found } && web.Urls.Any(u => u.Contains("album_name=Record") && u.Contains("duration=180")));
            var offline = new FakeWeb { Reply = _ => throw new HttpRequestException("offline") };
            r = await new LyricsService(folder, offline).GetAsync(track, 180, default);
            Check("cache works without internet", r.Outcome == LyricsService.Outcome.Found && offline.Urls.Count == 0);
            r = await new LyricsService(folder, offline).GetAsync(track with { Title = "Other" }, 180, default);
            Check("no internet is reported, not cached", r.Outcome == LyricsService.Outcome.Offline && Directory.GetFiles(folder).Length == 1);
            var search = new FakeWeb { Reply = u => u.Contains("/get?") ? (HttpStatusCode.NotFound, "") : (HttpStatusCode.OK,
                """[{"trackName":"Third","artistName":"Band","duration":240,"syncedLyrics":"[00:01.00]long"},{"trackName":"Third","artistName":"Band","duration":181,"syncedLyrics":"[00:01.00]right"},{"trackName":"Third","artistName":"Nobody","duration":180,"syncedLyrics":"[00:01.00]wrong"}]""") };
            r = await new LyricsService(folder, search).GetAsync(track with { Title = "Third" }, 180, default);
            Check("search picks same artist and length", r.Lrc?.EndsWith("right") == true);
            var none = new FakeWeb { Reply = _ => (HttpStatusCode.NotFound, "") };
            r = await new LyricsService(folder, none).GetAsync(track with { Title = "Fourth" }, 180, default);
            Check("no lyrics", r.Outcome == LyricsService.Outcome.None);
            await Languages(folder);
            await Hanging(folder);
            await DeadAddress();
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    /// <summary>One of the addresses of a service is dead, as happened to the lyrics service on 29 December 2026.</summary>
    static async Task DeadAddress()
    {
        var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            // Reserved for examples, so nothing ever answers there.
            var (dead, alive) = (IPAddress.Parse("192.0.2.1"), IPAddress.Loopback);
            var clock = Stopwatch.StartNew();
            using (var s = await Net.Race([dead, alive], port, default)) Check("a dead address does not hold up the one that works", s.Connected && clock.Elapsed.TotalSeconds < 2, $"{clock.Elapsed.TotalSeconds:0.00} s");
            using var stop = new CancellationTokenSource(400);
            clock.Restart();
            bool ended = false;
            try { (await Net.Race([dead], port, stop.Token)).Dispose(); } catch (Exception ex) when (ex is OperationCanceledException or System.Net.Sockets.SocketException) { ended = true; }
            Check("without any that works it ends when it is told to", ended && clock.Elapsed.TotalSeconds < 2, $"{clock.Elapsed.TotalSeconds:0.00} s");
            listener.Stop();
            clock.Restart();
            ended = false;
            try { (await Net.Race([alive], port, default)).Dispose(); } catch (System.Net.Sockets.SocketException) { ended = true; }
            Check("a refused connection is an error", ended, $"{clock.Elapsed.TotalSeconds:0.00} s");
        }
        finally { listener.Stop(); }
    }

    /// <summary>A lyrics service that is slow or does not answer.</summary>
    static async Task Hanging(string folder)
    {
        var (was, look) = (LyricsService.Hanging, LyricsService.Glance);
        (LyricsService.Hanging, LyricsService.Glance) = (TimeSpan.FromSeconds(0.2), TimeSpan.FromSeconds(0.1));
        try
        {
            static string One(string lrc) => System.Text.Json.JsonSerializer.Serialize(new { trackName = "Slow", artistName = "Band", duration = 180, syncedLyrics = lrc });
            (HttpStatusCode, string) Both(string u) => (HttpStatusCode.OK, u.Contains("/get?") ? One(English) : $"[{One(English)}]");
            var track = new Track("Slow", "Band, Guest", "Record", "x");
            async Task<(LyricsService.Result R, double Time, double? Early, LyricsService S)> Try(string album, Func<string, int, double> slow)
            {
                var clock = Stopwatch.StartNew();
                double? early = null;
                var s = new LyricsService(folder, new FakeWeb { Reply = Both, Slow = slow });
                var r = await s.GetAsync(track with { Album = album }, 180, default, _ => early ??= clock.Elapsed.TotalSeconds);
                return (r, clock.Elapsed.TotalSeconds, early, s);
            }
            var a = await Try("A", (_, nth) => nth == 0 ? 11 : 0.02);
            Check("a lyrics service that hangs is asked once more, and that answer counts", a.R.Lrc == English && a.Time < 2, $"{a.Time:0.00} s");
            var b = await Try("B", (u, _) => u.Contains("/get?") ? 11 : 0.02);
            Check("when only the exact match hangs, the search is enough", b.R.Lrc == English && b.Time < 2, $"{b.Time:0.00} s");
            var c = await Try("C", (u, _) => u.Contains("/get?") ? 0.02 : 1.5);
            Check("the exact match shows while the search is still busy", c.R.Lrc == English && c.Early < 1 && c.Early < c.Time, $"{c.Early:0.00} s, all after {c.Time:0.00} s");
            Check("words found once are there at once, also with another way to write the artist or without a length", c.S.Ready(new Track("slow", "Band", "", "y"))?.Lrc == English && c.S.Ready(new Track("Slow", "Band", "", "y"), 181) is not null
                && c.S.Ready(new Track("Slow", "Band", "", "y"), 200) is null && c.S.Ready(new Track("Slow", "Somebody", "", "y")) is null && c.S.Ready(new Track("Slower", "Band", "", "y")) is null);
        }
        finally { (LyricsService.Hanging, LyricsService.Glance) = (was, look); }
    }

    // Made-up lines. Each says that the sea is blue and the night is long.
    const string English = "[00:01.00]the sea is blue and you know\n[00:05.00]the night is long for me and my heart", Hindi = "[00:01.00]समुद्र नीला है\n[00:05.00]रात बहुत लंबी है",
        HindiSpelled = "[00:01.00]samudra neela hai\n[00:05.00]raat bahut lambi hai", Spanish = "[00:01.00]el mar está azul para una noche\n[00:05.00]porque la noche es muy larga y yo no duermo",
        Korean = "[00:01.00]바다는 파랗고 oh yeah\n[00:05.00]밤은 길어요", Japanese = "[00:01.00]海は青い\n[00:05.00]夜は長い", JapaneseSpelled = "[00:01.00]umi wa aoi\n[00:05.00]yoru wa nagai", Russian = "[00:01.00]море синее\n[00:05.00]ночь длинна";

    static async Task Languages(string folder)
    {
        var all = new[] { (English, "english"), (Hindi, "hindi"), (HindiSpelled, SongLanguage.Spelled), (Spanish, "spanish"), (Korean, "korean"), (Japanese, "japanese"), (JapaneseSpelled, SongLanguage.Spelled), (Russian, "russian") };
        Check("languages are told apart", all.All(a => SongLanguage.Of(a.Item1) == a.Item2), string.Join(", ", all.Select(a => SongLanguage.Of(a.Item1))));
        static string? Pick(string title, params string[] lrc) => SongLanguage.Pick([.. lrc.Select((l, i) => new SongLanguage.Version(l, i, i == 0))], title, "Band");
        Check("a Hindi song is shown in Hindi, not in Latin letters", Pick("Tune", HindiSpelled, HindiSpelled, Hindi) == Hindi);
        Check("a Japanese song is shown in Japanese, not translated", Pick("Tune", English, English, JapaneseSpelled, Japanese) == Japanese);
        Check("a Korean song with English lines stays Korean", Pick("Tune", English, Korean, Korean) == Korean);
        Check("an English song stays English although someone added a translation", Pick("Tune", Hindi, English, English, English) == English);
        Check("a Spanish song stays Spanish", Pick("Tune", Spanish, Russian, Spanish, English) == Spanish);
        Check("the English version of a song is English", Pick("Tune (English Version)", Japanese, Japanese, JapaneseSpelled, English) == English);
        Check("the title of a film is no part of the song's title", LyricsService.CleanTitle("Tune (From \"Film\")") == "Tune" && LyricsService.CleanAlbum("Film (Original Motion Picture Soundtrack)") == "Film");

        static string Entry(string lrc, string title = "Fifth", string artist = "Band", int length = 180) => System.Text.Json.JsonSerializer.Serialize(new { trackName = title, artistName = artist, duration = length, syncedLyrics = lrc });
        var track = new Track("Fifth", "Band", "Film (Soundtrack)", "x");
        var web = new FakeWeb { Reply = u => (HttpStatusCode.OK, u.Contains("/get?") ? Entry(HindiSpelled) : u.Contains("search?q=Fifth%20Film") ? $"[{Entry(Hindi, artist: "Composer, Band")}]" : $"[{Entry(HindiSpelled)},{Entry(HindiSpelled)}]") };
        var r = await new LyricsService(folder, web).GetAsync(track, 180, default);
        Check("the service is asked again when a song is there in Latin letters only", r.Lrc == Hindi && web.Urls.Count == 3, $"{web.Urls.Count} questions");
        web.Urls.Clear();
        r = await new LyricsService(folder, web).GetAsync(track, 180, default);
        Check("and never again after that", r.Lrc == Hindi && web.Urls.Count == 0);
        web = new FakeWeb { Reply = u => (HttpStatusCode.OK, u.Contains("/get?") ? Entry(English) : $"[{Entry(English)}]") };
        r = await new LyricsService(folder, web).GetAsync(track with { Title = "Fifth English" }, 180, default);
        Check("an English song needs no more than two questions", r.Lrc == English && web.Urls.Count == 2, $"{web.Urls.Count}");

        // Saved by an older version of the app
        foreach (string f in Directory.GetFiles(folder)) if (File.ReadAllText(f) is var s && s.Contains("samudra") || s.Contains("sea is")) File.Delete(f);
        web = new FakeWeb { Reply = u => (HttpStatusCode.OK, u.Contains("/get?") ? Entry(HindiSpelled) : "[]") };
        await new LyricsService(folder, web).GetAsync(track with { Title = "Sixth" }, 180, default);
        foreach (string f in Directory.GetFiles(folder)) File.WriteAllText(f, File.ReadAllText(f).Replace("\"Picked\":true", "\"Picked\":false"));
        var offline = new FakeWeb { Reply = _ => throw new HttpRequestException("offline") };
        r = await new LyricsService(folder, offline).GetAsync(track with { Title = "Sixth" }, 180, default);
        Check("older saved lyrics still show without internet", r is { Outcome: LyricsService.Outcome.Found, Lrc: HindiSpelled });
        web = new FakeWeb { Reply = u => (HttpStatusCode.OK, u.Contains("/get?") ? Entry(HindiSpelled, "Sixth") : $"[{Entry(Hindi, "Sixth")}]") };
        r = await new LyricsService(folder, web).GetAsync(track with { Title = "Sixth" }, 180, default);
        Check("and are looked up once more for the song's own letters", r.Lrc == Hindi);
    }

    /// <summary>Asks the real service about well-known songs in several languages. Only the language is printed.</summary>
    static async Task LiveLanguages()
    {
        var folder = Path.Combine(Path.GetTempPath(), "afterglow-check-" + Guid.NewGuid().ToString("N"));
        try
        {
            var songs = new (string Title, string Artist, string Album, double Length, string Language)[]
            {
                ("Kesariya (From \"Brahmastra\")", "Pritam, Arijit Singh, Amitabh Bhattacharya", "Kesariya (From \"Brahmastra\")", 268, "hindi"), ("Tum Hi Ho", "Mithoon, Arijit Singh", "Aashiqui 2 (Original Motion Picture Soundtrack)", 262, "hindi"),
                ("Excuses", "AP Dhillon", "Excuses", 176, "punjabi"), ("Idol", "YOASOBI", "Idol", 213, "japanese"), ("Spring Day", "BTS", "You Never Walk Alone", 274, "korean"), ("Dynamite", "BTS", "Dynamite", 199, "english"),
                ("Despacito", "Luis Fonsi, Daddy Yankee", "Vida", 229, "spanish"), ("Blinding Lights", "The Weeknd", "After Hours", 200, "english"), ("Lucid Dreams", "Juice WRLD", "Goodbye & Good Riddance", 239, "english"),
            };
            var service = new LyricsService(folder);
            foreach (var s in songs)
            {
                var clock = Stopwatch.StartNew();
                var r = await service.GetAsync(new Track(s.Title, s.Artist, s.Album, "x"), s.Length, default);
                string got = r.Lrc is null ? r.Outcome.ToString() : SongLanguage.Of(r.Lrc);
                Check($"{s.Title} is {s.Language}", got == s.Language, $"{got}, {clock.Elapsed.TotalSeconds:0.0} s");
            }
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    static async Task LiveLyrics()
    {
        var folder = Path.Combine(Path.GetTempPath(), "afterglow-check-" + Guid.NewGuid().ToString("N"));
        try
        {
            // A well-known song, looked up only to prove the service answers. The words are not printed.
            var r = await new LyricsService(folder).GetAsync(new Track("Blinding Lights", "The Weeknd", "After Hours", "x"), 200, default);
            var tl = LyricsTimeline.FromLrc(r.Lrc, 200);
            Check("live LRCLIB lookup", r.Outcome == LyricsService.Outcome.Found && tl is not null, $"{r.Outcome}, {tl?.Phrases.Count ?? 0} phrases, {tl?.Phrases.Sum(p => p.Words.Count) ?? 0} words");
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    /// <summary>A throwaway player registers a song with Windows; Afterglow's reader must see it.</summary>
    static async Task MediaRoundTrip()
    {
        using var player = new FakePlayer();
        await player.StartAsync();
        var media = new SystemMedia();
        int tracks = 0, arts = 0;
        media.TrackChanged += () => tracks++;
        media.ArtChanged += () => arts++;
        await media.StartAsync();
        await Until(() => media.Track?.Title == FakePlayer.Title && media.Art is not null && media.IsPlaying, 8);
        Check("title and artist", media.Track is { Title: FakePlayer.Title, Artist: FakePlayer.Artist }, media.Track is null ? "nothing" : media.Track.Title == FakePlayer.Title ? "" : "another app is playing");
        Check("playing state", media.IsPlaying);
        Check("album art and colours", media.Art is not null, media.Art?.Colors.ToString() ?? "none");
        Check("duration", media.Duration > 20, $"{media.Duration:0.0}s");

        using var pulse = new AudioPulse();
        pulse.Start();
        double max = 0, min = 1, worst = 0, last = media.Position;
        var sw = Stopwatch.StartNew(); double prev = 0;
        while (sw.Elapsed.TotalSeconds < 6)
        {
            await Task.Delay(16);
            double t = sw.Elapsed.TotalSeconds, level = pulse.Next(t - prev); prev = t;
            if (t > 2) { max = Math.Max(max, level); min = Math.Min(min, level); }
            worst = Math.Max(worst, Math.Abs(media.Position - player.Position));
            if (media.Position < last - 0.001) Check("position never goes back", false);
            last = media.Position;
        }
        Check("position follows the player", worst < 0.35, $"worst error {worst * 1000:0} ms");
        Check("bass pulse from real speaker output", max > 0.6 && min < 0.3, $"min {min:0.00}, max {max:0.00}");

        Check("this player can seek", media.CanSeek);
        double from = media.Position;
        media.SeekBy(15);
        await Task.Delay(900);
        Check("forward 15 s reaches the player", Math.Abs(player.Position - from - 15.9) < 0.8 && Math.Abs(media.Position - player.Position) < 0.4, $"{from:0.0} to {player.Position:0.0} s");
        media.SeekBy(-15);
        await Task.Delay(900);
        Check("back 15 s reaches the player", Math.Abs(player.Position - from - 1.8) < 0.8 && Math.Abs(media.Position - player.Position) < 0.4, $"{player.Position:0.0} s");

        // Only the test player's own level is touched, never the system volume.
        media.Volume.Refresh();
        await Until(() => media.Volume.Level is not null, 4);
        Check("volume: finds the music app", media.Volume is { OnlyApp: true, Level: not null }, $"{media.Volume.Level:0.00}");
        if (media.Volume.OnlyApp)
        {
            double? was = media.Volume.Level;
            for (int i = 0; i <= 20; i++) { media.Volume.Set(0.8 - i * 0.02); await Task.Delay(8); }
            await Task.Delay(500);
            media.Volume.Refresh();
            await Task.Delay(500);
            Check("volume: follows a drag", Math.Abs(media.Volume.Level!.Value - 0.4) < 0.02, $"{media.Volume.Level:0.00}");
            media.Volume.Set(was!.Value);
            await Task.Delay(400);
        }

        // A song that is chosen in Afterglow is there before the player has it.
        int changes = tracks;
        media.Expect("Second Signal", "Afterglow Checks", null);
        Check("a chosen song shows at once", media.Track?.Title == "Second Signal" && media.Guessing && media.Position < 0.2, $"{media.Track?.Title} {media.Position:0.0}");
        await Task.Delay(2600);
        Check("the old song that the player still reports does not come back", media.Track?.Title == "Second Signal" && media.Guessing && tracks == changes + 1, $"{media.Track?.Title} {tracks - changes}");
        player.Rename("Second Signal");
        await Until(() => !media.Guessing, 4);
        Check("then the player confirms it", media.Track is { Title: "Second Signal", Album: "Bench" } && !media.Guessing, $"{media.Track}");
        media.Expect("Never Played", "Nobody", null);
        await Task.Delay(300);
        media.Unexpect();
        await Until(() => media.Track?.Title == "Second Signal", 3);
        Check("a song that Spotify refuses goes away again", media.Track?.Title == "Second Signal", media.Track?.Title ?? "");
        media.Expect("Never Played", "Nobody", null);
        await Until(() => media.Track?.Title == "Second Signal", 10);
        Check("and so does one that simply never comes", media.Track?.Title == "Second Signal" && !media.Guessing, media.Track?.Title ?? "");

        media.PlayPause();
        await Until(() => !media.IsPlaying, 4);
        double held = media.Position; await Task.Delay(700);
        Check("pause button and paused position", !media.IsPlaying && Math.Abs(media.Position - held) < 0.05);
        media.PlayPause();
        await Until(() => media.IsPlaying, 4);
        Check("resume", media.IsPlaying);
        Check("no repeated change events", tracks <= 3 + 6 && arts <= 3, $"{tracks} track, {arts} art");
    }

    static async Task Until(Func<bool> done, double seconds)
    {
        var sw = Stopwatch.StartNew();
        while (!done() && sw.Elapsed.TotalSeconds < seconds) await Task.Delay(50);
    }

    static double Dur(TimedWord w) => w.End - w.Start;
    static double Hue(Color c) => Palette.ToHsv(c.R, c.G, c.B).H;

    static byte[] Pixels(Func<int, (byte R, byte G, byte B)> f)
    {
        var p = new byte[64 * 64 * 4];
        for (int i = 0; i < 64 * 64; i++) { var (r, g, b) = f(i); p[i * 4] = b; p[i * 4 + 1] = g; p[i * 4 + 2] = r; p[i * 4 + 3] = 255; }
        return p;
    }

    static (double Hit, double Idle) Meter(Func<double, double> signal)
    {
        const int rate = 48000, block = 480;
        var meter = new BassMeter();
        var format = WaveFormat.CreateIeeeFloatWaveFormat(rate, 2);
        double hit = 0, rest = 0;
        for (int b = 0; b < 600; b++)
        {
            var data = new byte[block * 8];
            for (int i = 0; i < block; i++)
            {
                var s = BitConverter.GetBytes((float)signal((b * block + i) / (double)rate));
                s.CopyTo(data, i * 8); s.CopyTo(data, i * 8 + 4);
            }
            double level = meter.Process(data, format), phase = b * 0.01 % 0.5;
            if (b < 200) continue;
            if (phase is > 0.02 and < 0.07) hit = Math.Max(hit, level);
            if (phase is > 0.3 and < 0.45) rest = Math.Max(rest, level);
        }
        return (hit, rest);
    }

    sealed class FakeWeb : HttpMessageHandler
    {
        public required Func<string, (HttpStatusCode, string)> Reply;
        public List<string> Urls = [];
        /// <summary>Seconds until the answer comes, for the how-manieth question with the same words.</summary>
        public Func<string, int, double>? Slow;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            if (Slow is null) return await Now(request);
            string url = request.RequestUri!.AbsoluteUri;
            int nth;
            lock (Urls) nth = Urls.Count(u => u == url);
            var answer = Now(request);
            await Task.Delay(TimeSpan.FromSeconds(Slow(url, nth)), cancel);
            return await answer;
        }
        Task<HttpResponseMessage> Now(HttpRequestMessage request)
        {
            lock (Urls) Urls.Add(request.RequestUri!.AbsoluteUri);
            try
            {
                var (code, body) = Reply(Urls[^1]);
                return Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent(body) });
            }
            catch (HttpRequestException ex) { Urls.Clear(); return Task.FromException<HttpResponseMessage>(ex); }
        }
    }
}
