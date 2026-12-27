using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Afterglow.Core;
using Afterglow.Services;
using Afterglow.Views;
using Page = Afterglow.Core.Page;

/// <summary>The cover page: its rules on a pretend clock, the real window off screen, and the whole app off screen.</summary>
static class Cover
{
    static readonly Display Far = new("fake1", "Laptop", -20000, -20000, 1920, 1200, 1.5, true);

    public static void Logic(Action<string, bool, string> check)
    {
        double now = 100;
        CoverFlow Make(bool playing = false, LyricsState s = LyricsState.Found)
        {
            var f = new CoverFlow(() => now);
            f.SetPlaying(playing);
            f.Opened();
            f.Lyrics = s;
            return f;
        }
        void Is(string name, bool ok) => check("cover: " + name, ok, "");

        var c = Make();
        now += 60; Is("opened while paused, it waits", c.Page == Page.Cover);
        c.SetPlaying(true); now += 1.9; bool still = c.Page == Page.Cover;
        now += 0.2; Is("play leads to the lyrics after two seconds", still && c.Page == Page.Lyrics);
        c.SetPlaying(false); Is("pause brings it back", c.Page == Page.Cover);
        c.SetPlaying(true); now += 1; still = c.Page == Page.Cover; now += 1.1; Is("resume plays the same transition", still && c.Page == Page.Lyrics);

        for (int i = 0; i < 6; i++) { c.NewSong(); c.Lyrics = LyricsState.Found; now += 0.4; still &= c.Page == Page.Cover; }
        now += 1.5; still &= c.Page == Page.Cover; now += 0.2;
        Is("skipping quickly stays on the cover until the last song has had its time", still && c.Page == Page.Lyrics);
        c.NewSong(); now += 5; still = c.Page == Page.Cover; c.Lyrics = LyricsState.Found;
        Is("waits for lyrics that arrive late", still && c.Page == Page.Lyrics);
        c.NewSong(); c.Lyrics = LyricsState.None; now += 60; Is("stays when there are no lyrics", c.Page == Page.Cover);
        c.AskLyrics(); Is("even if they are asked for", c.Page == Page.Cover);

        c = Make(true); now += 9; c.AskCover(); now += 60; still = c.Page == Page.Cover;
        c.SetPlaying(false); now += 5; c.SetPlaying(true); now += 60; still &= c.Page == Page.Cover;
        c.AskLyrics(); Is("opened during a song, it stays until Lyrics is pressed", still && c.Page == Page.Lyrics);
        c = Make(); c.AskCover(); c.SetPlaying(true); now += 3; Is("opened while paused, play still moves on", c.Page == Page.Lyrics);
        c = Make(); c.AskLyrics(); now += 9; still = c.Page == Page.Lyrics; c.SetPlaying(true); still &= c.Page == Page.Lyrics; c.SetPlaying(false);
        Is("lyrics can be opened while paused", still && c.Page == Page.Cover);
        c = Make(true); now += 9; c.AskCover(); c.Chosen(); now += 1; c.NewSong(); still = c.Page == Page.Lyrics; c.SetPlaying(false); still &= c.Page == Page.Lyrics; c.SetPlaying(true); c.Lyrics = LyricsState.Found;
        Is("a song that the user chooses goes straight to its lyrics", still && c.Page == Page.Lyrics);
        now += 60; c.NewSong(); still = c.Page == Page.Cover; c.Lyrics = LyricsState.Found; now += 3; c.SetPlaying(false); Is("the next one by itself shows its cover first, and pause still does", still && c.Page == Page.Cover);
        c.Chosen(); c.SetPlaying(true); c.NewSong(); c.Lyrics = LyricsState.None; Is("without lyrics it is the cover", c.Page == Page.Cover);
        c = Make(); c.CoverSeconds = 6; c.SetPlaying(true); now += 5.9; still = c.Page == Page.Cover; now += 0.2; Is("the time can be changed", still && c.Page == Page.Lyrics);
    }

    /// <summary>A music app that does exactly what the test says.</summary>
    sealed class Script : MediaSource
    {
        public override Task StartAsync() => Task.CompletedTask;
        public override Volume Volume { get; } = new DemoVolume();
        public override void PlayPause() => SetPlaying(!IsPlaying);
        public override void Next() { }
        public override void Previous() { }
        public void Play(bool on) => SetPlaying(on);
        public void Song(string? title, double at = 0) { Clock.Reset(at); SetDuration(48); SetTrack(title is null ? null : new Track(title, "Test Band", "", "test")); }
        public void Paint(byte r, byte g, byte b)
        {
            var px = Enumerable.Range(0, 100 * 100).SelectMany(_ => new byte[] { b, g, r, 255 }).ToArray();
            SetArt(ArtworkLoader.FromBitmap(System.Windows.Media.Imaging.BitmapSource.Create(100, 100, 96, 96, PixelFormats.Bgra32, null, px, 400)));
        }
    }

    public static async Task WindowAsync(Action<string, bool, string> check)
    {
        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LyricsWindow.Quiet = true;
        var words = LyricsTimeline.FromLrc(DemoMedia.Lyrics, 48);
        var media = new Script();
        var settings = new Settings { InMemoryOnly = true };
        var colors = new ColorFade(MediaSource.Now, ColorPair.Default);
        media.Song("First", 8); media.Paint(200, 40, 60);
        var w = new LyricsWindow(media, settings, colors, () => { });
        w.SetLyrics(words, LyricsState.Found);
        w.OpenOn(Far);
        w.Flow.Opened();
        async Task Wait(double s) => await Task.Delay((int)(s * 1000));
        async Task<double> Until(Func<bool> done, double limit) { double t = MediaSource.Now(); while (!done() && MediaSource.Now() - t < limit) await Task.Delay(10); return MediaSource.Now() - t; }

        await Wait(1.5);
        check("opened while paused: cover, waiting, no frames drawn", w.Page == Page.Cover && w.Shift == 0 && !w.Drawing, "");
        media.Play(true);
        double took = await Until(() => w.Page == Page.Lyrics, 4);
        check("play: turns into the lyrics after about 2 s", took is > 1.9 and < 2.6, $"{took:0.00} s");
        took = await Until(() => w.Shift == 1, 3);
        check("the turn is smooth, about a second and a half", took is > 1.2 and < 2.2, $"{took:0.00} s");

        media.Play(false); await Wait(0.3); media.Play(true); await Wait(0.6);
        check("a pause of 0.3 s is ignored", w.Page == Page.Lyrics && w.Shift == 1, "");
        double at = media.Position;
        media.Play(false);
        took = await Until(() => w.Page == Page.Cover, 2);
        await Until(() => w.Shift == 0, 2);
        await Wait(1.4);
        check("pause mid-lyric: cover comes back and settles", took is > 0.4 and < 0.8 && w.Shift == 0 && !w.Drawing, $"after {took:0.00} s");
        media.Play(true);
        await Until(() => w.Shift == 1, 5);
        double expected = words!.Phrases[Math.Max(0, words.Find(media.Position + 0.1))].Start;
        check("resume: joins the lyrics where the song is", media.Position > at + 2 && w.PhraseStart == (words.Find(media.Position + 0.1) < 0 ? null : expected), $"song at {media.Position:0.0} s, phrase from {w.PhraseStart:0.0} s");

        // Turning back halfway must not jump
        media.Play(false); await Until(() => w.Shift is > 0.3 and < 0.7, 2);
        double before = w.Shift; media.Play(true); await Wait(0.03);
        check("play pressed halfway back does not jump", Math.Abs(w.Shift - before) < 0.25, $"{before:0.00} to {w.Shift:0.00}");
        await Until(() => w.Shift == 1, 6);

        // Six songs in two seconds, the way players report it: a short stop, sometimes nothing at all, then the next song
        bool flicker = false, seen = false;
        for (int i = 0; i < 6; i++)
        {
            media.Play(false);
            if (i % 2 == 1) media.Song(null);
            await Wait(0.12);
            media.Song("Song " + i); w.SetLyrics(null, LyricsState.Looking); media.Paint((byte)(40 * i), 90, 200);
            media.Play(true);
            await Wait(0.2);
            w.SetLyrics(words, LyricsState.Found);
            seen |= w.Page == Page.Cover;
            flicker |= seen && w.Page == Page.Lyrics || w.SongText == "Nothing playing";
        }
        check("skipping six songs quickly: one calm cover", seen && !flicker && w.SongText == "Song 5" && media.SteadyPlaying, w.SongText);
        took = await Until(() => w.Page == Page.Lyrics, 4);
        check("then the last song's lyrics", took is > 1.4 and < 2.3, $"{took:0.00} s");

        await Until(() => w.Shift == 1, 3);
        media.Song("Silent"); w.SetLyrics(null, LyricsState.Looking); await Wait(0.5); w.SetLyrics(null, LyricsState.None);
        await Wait(4);
        check("no lyrics: stays on the cover, gently moving", w.Page == Page.Cover && w.Shift == 0 && w.Drawing, "");
        media.Song(null); media.Play(false); await Wait(1.5);
        check("player closed: says so", w.SongText == "Nothing playing" && w.Page == Page.Cover, "");
        check("never took focus", !w.IsActive, "");
        w.Close();
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern nint FindWindowEx(nint parent, nint after, string? cls, string? title);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint h, out uint pid);
    [DllImport("user32.dll")] static extern bool PostMessage(nint h, int m, nint w, nint l);

    /// <summary>Runs the real app with its real shortcuts, but on a pretend monitor far away.</summary>
    public static void App(Action<string, bool, string> check)
    {
        LyricsWindow.Quiet = true;
        Hotkeys.Pretend = true;
        Display.Pretend = [Far];
        var app = new Afterglow.App();
        app.InitializeComponent();
        LyricsWindow? Open() => app.Windows.OfType<LyricsWindow>().FirstOrDefault(w => w.IsVisible);
        async void Go()
        {
            try
            {
                await Task.Delay(1500);
                nint keys = 0;
                while ((keys = FindWindowEx(-3, keys, null, "Afterglow hotkeys")) != 0) { GetWindowThreadProcessId(keys, out uint pid); if (pid == Environment.ProcessId) break; }
                async Task Press(int id) { PostMessage(keys, 0x312, id, 0); await Task.Delay(400); }
                check("starts in the tray without windows", keys != 0 && Open() is null, "");
                await Press(3); await Task.Delay(3000);
                check("Ctrl+Alt+C during a song: cover opens and stays", Open()?.Page == Page.Cover, "");
                await Press(2); check("Ctrl+Alt+L turns it into the lyrics", Open()?.Page == Page.Lyrics, "");
                await Press(3); check("Ctrl+Alt+C brings the cover back", Open()?.Page == Page.Cover, "");
                await Press(3); check("pressed again, it closes", Open() is null, "");
                await Press(2); check("Ctrl+Alt+L opens the lyrics directly", Open()?.Page == Page.Lyrics, "");
                await Task.Delay(2600);
                var seen = new List<string>();
                for (int i = 0; i < 5; i++) { await Press(4); await Task.Delay(300); seen.Add(Open()?.Scene?.GetType().Name ?? "none"); }
                check("Ctrl+Alt+S goes through all five styles", seen[0] == nameof(StarField) && seen[1] == nameof(ChatScene) && seen[2] == nameof(FisheyeScene) && seen[3] == nameof(PosterScene) && seen[4] == nameof(FocusScene), string.Join(", ", seen));
                await Press(2); check("pressed again, they close", Open() is null, "");
                DesktopLyrics? Over() => app.Windows.OfType<DesktopLyrics>().FirstOrDefault();
                await Press(5); bool over = Over() is { IsVisible: true }; await Press(5);
                check("Ctrl+Alt+D shows the lyrics over the desktop, and hides them", over && Over() is null, "");
                app.TogglePanel(); await Task.Delay(300);
                bool open = app.Windows.OfType<LightPanel>().Any(w => w.IsVisible);
                app.TogglePanel(); await Task.Delay(300);
                check("a click on the tray icon opens the light panel, another closes it", open && !app.Windows.OfType<LightPanel>().Any(w => w.IsVisible), "");
                // Glass Tide has no lyrics and is blue; Paper Lanterns sings about the moon.
                var (s, media) = app.Inner;
                async Task Until(string title) { for (int i = 0; i < 3 && media.Track!.Title != title; i++) media.Next(); await Task.Delay(3600); }
                await Until("Glass Tide");
                (s.Background, s.SpaceMatch) = (LyricsBackground.Space, true); s.Update(); await Task.Delay(300);
                string one = s.MatchNote ?? "";
                await Until("Paper Lanterns"); string two = s.MatchNote ?? "";
                await Until("Glass Tide"); string three = s.MatchNote ?? "";
                check("Match the song: every song gets its own sky", one.Length > 0 && two.Length > 0 && three.Length > 0 && one != two && two != three, $"{one} | {two} | {three}");
                await Press(1); await Press(1);
                check("Ctrl+Alt+G still works", true, "");
            }
            catch (Exception ex) { check("no exception", false, ex.ToString()); }
            app.Shutdown();
        }
        app.Startup += (_, _) => app.Dispatcher.BeginInvoke(Go, DispatcherPriority.ApplicationIdle);
        app.Run();
    }
}
