using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Afterglow.Core;
using Afterglow.Glow;
using Afterglow.Services;
using Afterglow.Views;

/// <summary>Draws and measures the real windows far outside the desktop, so testing never disturbs whoever is using the PC.</summary>
static class Views
{
    const int Far = -20000;
    static readonly Display Laptop = new("fake1", "Laptop", Far, Far, 1920, 1200, 1.5, true);
    static readonly Display Second = new("fake2", "Second", Far - 5000, Far, 1600, 900, 1.0, false);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern nint GetStyle(nint h, int i);
    [DllImport("user32.dll")] static extern bool GetWindowRect(nint h, out RECT r);
    [DllImport("user32.dll")] static extern nint SendMessage(nint h, int m, nint w, nint l);
    struct RECT { public int L, T, R, B; }

    sealed record Rig(Settings Settings, DemoMedia Media, ColorFade Colors);

    static Rig Make()
    {
        if (Application.Current is null)
        {
            _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        }
        var rig = new Rig(new Settings { InMemoryOnly = true }, new DemoMedia(), new ColorFade(MediaSource.Now, ColorPair.Default));
        rig.Media.ArtChanged += () => rig.Colors.To(rig.Media.Art!.Colors);
        return rig;
    }

    static T Hide<T>(T w) where T : Window
    {
        w.WindowStartupLocation = WindowStartupLocation.Manual;
        w.Left = w.Top = Far;
        w.ShowActivated = w.ShowInTaskbar = false;
        return w;
    }

    public static void Save(FrameworkElement e, string file, double scale, Color? back = null)
    {
        var bmp = new RenderTargetBitmap((int)(e.ActualWidth * scale), (int)(e.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        if (back is { } c)
        {
            var v = new DrawingVisual();
            using (var dc = v.RenderOpen()) dc.DrawRectangle(new SolidColorBrush(c), null, new Rect(0, 0, e.ActualWidth, e.ActualHeight));
            bmp.Render(v);
        }
        bmp.Render(e);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var f = File.Create(file);
        enc.Save(f);
        Console.WriteLine("       drew " + Path.GetFileName(file));
    }

    /// <summary>The demo song with its emojis drawn.</summary>
    public static async Task<LyricsTimeline> Words(string? lrc = null, IconStyle icons = IconStyle.Emoji)
    {
        var t = LyricsTimeline.FromLrc(lrc ?? DemoMedia.Lyrics, 48, await EmojiArt.LoadBook(), EmojiLevel.Maximum, icons)!;
        var all = t.Phrases.SelectMany(p => p.Words).Select(w => w.Icon).OfType<string>().ToList();
        EmojiArt.Prepare(all);
        while (all.Any(e => IconArt.Get(e, Colors.White) is null)) await Task.Delay(20);
        return t;
    }

    /// <param name="part">"windows", "lyrics" or "stars", so that the parts can run side by side; empty for all. "store" draws the pictures for the Microsoft Store.</param>
    public static async Task DrawAsync(string dir, string part)
    {
        Directory.CreateDirectory(dir);
        var rig = Make();
        await rig.Media.StartAsync();
        rig.Media.PlayPause();

        bool All(string name) => part.Length == 0 || part == name;
        if (All("windows")) await Windows();
        if (All("lyrics") || All("stars")) await Full();
        if (part == "store") await Store();

        async Task Store()
        {
            using var pulse = new AudioPulse { Demo = true };
            var w = Hide(new LyricsWindow(rig.Media, rig.Settings, rig.Colors, () => { }, pulse));
            w.OpenOn(Laptop);
            w.SetLyrics(await Words(), LyricsState.Found);
            rig.Media.PlayPause();
            await Task.Delay(1500);
            Save((FrameworkElement)w.Content, Path.Combine(dir, "screen-1.png"), 1.5);
            rig.Media.PlayPause();
            await Task.Delay(1500);
            w.AskLyrics();
            await Task.Delay(1300);
            int n = 1;
            foreach (var (style, at, body, ring) in new (LyricsStyle, double, SpaceBody?, bool)[]
            {
                (LyricsStyle.Poster, 8.3, SpaceBody.Earth, false), (LyricsStyle.Chat, 17.9, SpaceBody.Stars, true), (LyricsStyle.Focus, 17.9, SpaceBody.SolarSystem, false),
                (LyricsStyle.Fisheye, 17.9, null, false), (LyricsStyle.Constellation, 17.32, null, false), (LyricsStyle.Focus, 8.3, null, false)
            })
            {
                rig.Settings.Style = style;
                rig.Settings.Background = body is null ? LyricsBackground.AlbumArt : LyricsBackground.Space;
                rig.Settings.Space = body ?? rig.Settings.Space;
                (rig.Settings.Ring, rig.Settings.RingX, rig.Settings.RingY) = (ring, 0.8, 0.34);
                w.Redraw(true);
                rig.Media.Seek(at);
                rig.Settings.Update();
                await Task.Delay(2500);                      // the picture behind loads and fades in
                rig.Media.Seek(at);
                await Task.Delay(400);
                for (int i = 0; i < 150 && w.Drawing; i++) await Task.Delay(20);
                HideControls();                      // as they are while a song plays; they come back when the mouse moves
                await Task.Delay(40);
                Save((FrameworkElement)w.Content, Path.Combine(dir, $"screen-{++n}.png"), 1.5);
            }
            w.Close();

            void HideControls()
            {
                foreach (var name in new[] { "Side", "Controls" })
                    if (w.FindName(name) is UIElement e) { e.BeginAnimation(UIElement.OpacityProperty, null); e.Opacity = 0; } else throw new InvalidOperationException(name + " is gone");
            }
        }

        async Task Windows()
        {
        var player = Hide(new PlayerWindow(rig.Media, () => { }, () => { }));
        player.Show();
        await Task.Delay(500);
        Save((FrameworkElement)player.Content, Path.Combine(dir, "player.png"), 1);
        player.ToggleExpand();
        await Task.Delay(900);
        Save((FrameworkElement)player.Content, Path.Combine(dir, "player-expanded.png"), 1);
        player.AllowClose = true;
        player.Close();

        var settings = Hide(new SettingsWindow(rig.Settings, rig.Media, "Shortcuts: Ctrl+Alt+G switches the glow, Ctrl+Alt+L opens the lyrics."));
        settings.Show();
        await Task.Delay(500);
        Save((FrameworkElement)settings.Content, Path.Combine(dir, "settings.png"), 1, Color.FromRgb(0x20, 0x20, 0x20));
        settings.Close();

        foreach (var mode in Enum.GetValues<GlowMode>()) SaveGlow(Path.Combine(dir, $"glow-{mode}.png"), rig.Media.Art!.Colors, mode);
        }

        async Task Full()
        {
        var lyrics = Hide(new LyricsWindow(rig.Media, rig.Settings, rig.Colors, () => { }));
        lyrics.OpenOn(Laptop);
        lyrics.SetLyrics(await Words(), LyricsState.Found);
        await Task.Delay(1500);                      // colours settle
        if (All("lyrics"))
        {
        Save((FrameworkElement)lyrics.Content, Path.Combine(dir, "cover-paused.png"), 0.75);
        rig.Media.PlayPause();
        await Task.Delay(1500);
        Save((FrameworkElement)lyrics.Content, Path.Combine(dir, "cover-awake.png"), 0.75);
        foreach (int part in new[] { 20, 40, 60, 80 })
        {
            for (int i = 0; i < 300 && lyrics.Shift < part / 100.0; i++) await Task.Delay(8);
            Save((FrameworkElement)lyrics.Content, Path.Combine(dir, $"cover-turning-{part}.png"), 0.5);
        }
        rig.Media.PlayPause();
        await Task.Delay(1500);
        }
        lyrics.AskLyrics();                          // stays on the lyrics while paused, for the drawings below
        await Task.Delay(1300);
        rig.Settings.Background = LyricsBackground.Black;
        async Task Shot(double t, string name)
        {
            rig.Media.Seek(t);
            rig.Settings.Update();                   // redraws while paused
            await Task.Delay(400);                   // the background picture is made elsewhere
            for (int i = 0; i < 150 && lyrics.Drawing; i++) await Task.Delay(20);        // frames are rare while the PC is locked
            await Task.Delay(40);
            Save((FrameworkElement)lyrics.Content, Path.Combine(dir, name), 0.75);
        }
        if (All("lyrics"))
        {
        await Shot(0.5, "lyrics-title.png");
        await Shot(8.3, "lyrics-phrase.png");
        await Shot(7.95, "lyrics-word-arriving.png");
        await Shot(17.2, "lyrics-icon.png");
        await Shot(24.5, "lyrics-gap.png");
        }
        if (!All("stars")) { lyrics.Close(); return; }
        rig.Settings.Style = LyricsStyle.Constellation;
        rig.Settings.Background = LyricsBackground.AlbumArt;
        await Shot(17.32, "stars-art.png");
        rig.Settings.Style = LyricsStyle.Focus;
        lyrics.Redraw(true);
        await Shot(8.3, "focus-art.png");
        rig.Settings.Style = LyricsStyle.Fisheye;
        await Shot(17.9, "fisheye-art.png");
        rig.Settings.Style = LyricsStyle.Chat;
        await Shot(17.9, "chat.png");
        rig.Settings.Style = LyricsStyle.Focus;
        rig.Settings.Background = LyricsBackground.BlurredArt;
        await Shot(8.3, "focus-blurred.png");
        rig.Settings.Style = LyricsStyle.Constellation;
        rig.Settings.Background = LyricsBackground.Black;
        await Shot(4.0, "stars-first.png");
        await Shot(10.0, "stars-middle.png");
        await Shot(17.2, "stars-full.png");
        await Shot(17.32, "stars-line.png");
        lyrics.Close();
        }
    }

    /// <summary>The edge light becomes a part of the full-screen view that covers a display, and looks the same there.</summary>
    /// <summary>Changing the background while the song is paused: every picture has to arrive completely, and then nothing may keep drawing.</summary>
    public static async Task PausedAsync(Action<string, bool, string> check)
    {
        var rig = Make();
        (rig.Settings.Background, rig.Settings.Particles) = (LyricsBackground.Black, ParticleLevel.Off);
        await rig.Media.StartAsync();
        var w = Hide(new LyricsWindow(rig.Media, rig.Settings, rig.Colors, () => { }));
        w.OpenOn(Laptop);
        w.SetLyrics(await Words(), LyricsState.Found);
        await Task.Delay(1500);
        rig.Media.PlayPause();
        await Task.Delay(1500);
        w.AskLyrics();
        await Task.Delay(2500);
        var back = (System.Windows.Controls.Image)w.FindName("Back");
        LyricsBackground from = LyricsBackground.Black;
        foreach (var to in new[] { LyricsBackground.AlbumArt, LyricsBackground.BlurredArt, LyricsBackground.Space, LyricsBackground.AlbumArt, LyricsBackground.Black, LyricsBackground.BlurredArt })
        {
            rig.Settings.Background = to;
            rig.Settings.Update();
            await Task.Delay(4000);
            bool art = to is LyricsBackground.AlbumArt or LyricsBackground.BlurredArt, sky = to == LyricsBackground.Space;
            check($"paused, {from} to {to}", !rig.Media.IsPlaying && (back.Source is not null) == art && (!art || back.Opacity > 0.99) && (w.Space.Visibility == Visibility.Visible && w.Space.Opacity > 0.99) == sky && !w.Drawing,
                $"picture {back.Opacity:0.00}, space {w.Space.Opacity:0.00}{(w.Drawing ? ", still drawing" : "")}");
            from = to;
        }
        w.Close();
    }

    public static async Task InsideAsync(Action<string, bool, string> check, string? dir)
    {
        var rig = Make();
        Display.Pretend = [Laptop];
        using var pulse = new AudioPulse { Demo = true };
        using var glow = new GlowController(rig.Settings, rig.Media, pulse, rig.Colors);
        rig.Media.SteadyChanged += glow.Refresh;
        rig.Settings.Changed += glow.Refresh;
        (rig.Settings.Mode, rig.Settings.Background) = (GlowMode.Pulse, LyricsBackground.Black);
        await rig.Media.StartAsync();
        await Task.Delay(2500);
        check("windows around the edge while no view is open", glow.Strips.Count == 4 && glow.Strips.All(x => x.HasWindow) && Covers(glow, [Laptop]), "");
        var strip = glow.Strips[0];
        double Outer() { double sum = 0; unsafe { for (int x = 0; x < strip.Width; x++) sum += strip.Pixels[x] >> 24; } return sum / strip.Width; }
        double outside = Outer();

        var view = Hide(new LyricsWindow(rig.Media, rig.Settings, rig.Colors, () => { }, pulse) { Light = glow });
        view.OpenOn(Laptop);
        await Task.Delay(700);
        check("a view that covers the display takes the light over", glow.Strips.Count == 4 && glow.Strips.All(x => !x.HasWindow) && view.EdgeLayer.Children.Count == 4, "");
        strip = glow.Strips[0];
        check("as strong as before", outside > 60 && Math.Abs(Outer() - outside) < 45, $"{outside:0}, now {Outer():0}");
        int before = view.EdgeLayer.Uploads;
        await Task.Delay(1000);
        check("and keeps it moving", view.EdgeLayer.Uploads - before > 40, $"{view.EdgeLayer.Uploads - before} strips a second");
        var root = (FrameworkElement)view.Content;
        var shot = new RenderTargetBitmap(Laptop.Width, Laptop.Height, 96 * Laptop.Scale, 96 * Laptop.Scale, PixelFormats.Pbgra32);
        shot.Render(root);
        int Bright(double x, double y) { var p = new byte[4]; shot.CopyPixels(new Int32Rect((int)(x * (shot.PixelWidth - 1)), (int)(y * (shot.PixelHeight - 1)), 1, 1), p, 4, 0); return p[0] + p[1] + p[2]; }
        int[] edges = [Bright(0.5, 0), Bright(0.5, 1), Bright(0, 0.5), Bright(1, 0.5)];
        check("all four edges shine to the last pixel", edges.All(x => x > 90) && root.ActualWidth * Laptop.Scale > Laptop.Width - 2, string.Join(" ", edges));
        if (dir is not null)
        {
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(shot));
            using var file = System.IO.File.Create(System.IO.Path.Combine(dir, "inside.png"));
            png.Save(file);
        }

        rig.Settings.Spread = 120;
        rig.Settings.Update();
        await Task.Delay(300);
        check("a slider changes it there too", glow.Strips.Count == 4 && glow.Strips.All(x => !x.HasWindow) && view.EdgeLayer.Children.Count == 4, "");
        rig.Settings.Glow = false;
        rig.Settings.Update();
        var fading = Stopwatch.StartNew();
        while (glow.Strips.Count > 0 && fading.Elapsed.TotalSeconds < 6) await Task.Delay(50);
        check("off is off", view.EdgeLayer.Children.Count == 0 && glow.Strips.Count == 0, $"after {fading.Elapsed.TotalSeconds:0.0} s");
        rig.Settings.Glow = true;
        rig.Settings.Update();
        await Task.Delay(500);
        check("and on again", view.EdgeLayer.Children.Count == 4, "");
        view.Close();
        await Task.Delay(200);
        check("closing the view gives the light back to the windows", glow.Strips.Count == 4 && glow.Strips.All(x => x.HasWindow) && Covers(glow, [Laptop]) && view.EdgeLayer.Children.Count == 0, "");

        view = Hide(new LyricsWindow(rig.Media, rig.Settings, rig.Colors, () => { }, pulse) { Light = glow, Role = ScreenRole.Controls });
        view.OpenOn(Laptop);
        await Task.Delay(300);
        check("the controls let other windows in front, so the light stays above all of them", !view.IsActive && glow.Strips.All(x => x.HasWindow), "");
        view.Close();

        // Two screens: the monitor draws its light itself, wherever it is.
        LyricsWindow.Quiet = true;
        var s = rig.Settings;
        var set = new ScreenSet(rig.Media, s, rig.Colors, () => { }, pulse, light: glow);
        s.Changed += set.SettingsChanged;
        Display.Pretend = [Laptop, Second];
        glow.DisplaysChanged();
        set.Show();
        Screens.SetTwo(s, true);
        await Task.Delay(400);
        bool Right(int inside, int windows) =>
            set.Windows.Single(w => w.IsStage) is var stage && stage.EdgeLayer.Children.Count == 4 && glow.Strips.Count(x => !x.HasWindow) == inside && glow.Strips.Count(x => x.HasWindow) == windows
            && glow.Strips.Where(x => !x.HasWindow).All(x => x.Display.Key == stage.Where!.Key) && Covers(glow, [.. new[] { Laptop, Second }.Where(d => d.Key != stage.Where!.Key)]);
        check("two screens: the lyrics screen draws its own light", Right(4, 4), "");
        Screens.Swap(s);
        await Task.Delay(400);
        check("also after swapping them", Right(4, 4) && set.Windows.Single(w => w.IsStage).Where!.Key == Laptop.Key, "");
        Screens.Swap(s);
        await Task.Delay(200);
        Display.Pretend = [Laptop];
        glow.DisplaysChanged(); set.DisplaysChanged();
        await Task.Delay(400);
        check("monitor unplugged: the light goes on on the other screen", glow.Strips.Count == 4 && glow.Strips.All(x => !x.HasWindow && x.Display.Key == Laptop.Key) && set.Windows.Single().EdgeLayer.Children.Count == 4, "");
        Display.Pretend = [Laptop, Second];
        glow.DisplaysChanged(); set.DisplaysChanged();
        await Task.Delay(400);
        check("and back again", Right(4, 4), "");
        set.Close();
        await Task.Delay(200);
        check("closed: windows on both", glow.Strips.Count == 8 && Covers(glow, [Laptop, Second]), $"{glow.Strips.Count}");
        Display.Pretend = null;
    }

    /// <summary>Everything that 1.3 added, switched on at the same time: space, visualizer, Poster, song list, particles and Beat Flash.</summary>
    public static async Task SpeedAllAsync(Action<string, bool, string> check, string which)
    {
        var rig = Make();
        var real = Display.All().First();
        Display.Pretend = [real];
        using var pulse = new AudioPulse { Demo = true };
        using var glow = new GlowController(rig.Settings, rig.Media, pulse, rig.Colors);
        rig.Media.SteadyChanged += glow.Refresh;
        rig.Settings.Changed += glow.Refresh;
        var s = rig.Settings;
        (s.Intensity, s.Background, s.Ring, s.Style, s.Orbit, s.Mode, s.Clock) = (0.004, LyricsBackground.Space, true, LyricsStyle.Poster, true, GlowMode.Flash, ClockPlace.TopRight);
        await rig.Media.StartAsync();
        var past = new SongHistory(null);
        for (int i = 0; i < 6; i++) past.Played(new Track("Song " + i, "Band", "", ""));
        var lyrics = Hide(new LyricsWindow(rig.Media, s, rig.Colors, () => { }, pulse) { Songs = new SongList(rig.Media, s, past, new Spotify(null)), Light = which.StartsWith("old") ? null : glow });
        which = which.Replace("old ", "").Replace("old", "");
        lyrics.OpenOn(real with { X = real.X + real.Width - 1 });
        lyrics.SetLyrics(await Words(), LyricsState.Found);
        lyrics.AskLyrics();
        await Task.Delay(2500);
        var cases = new (string Name, Action Set)[]
        {
            ("only the glow and the words", () => (s.Background, s.Ring, s.Orbit) = (LyricsBackground.Black, false, false)),
            ("everything over the Earth", () => (s.Background, s.Ring, s.Orbit) = (LyricsBackground.Space, true, true)),
            ("everything but the edge light", () => s.Glow = false),
            ("everything but the visualizer", () => (s.Glow, s.Ring) = (true, false)),
            ("everything in the solar system", () => s.Space = SpaceBody.SolarSystem),
            ("everything over the Milky Way, with a filter", () => (s.Space, s.SpaceFilter, s.SpaceMotion) = (SpaceBody.MilkyWay, SpaceFilter.Neon, SpaceMotion.SlowDrift)),
            ("Saturn with Constellation and heavy particles", () => (s.Space, s.SpaceView, s.Style, s.Particles, s.SpaceFilter) = (SpaceBody.Saturn, SpaceAngle.FullPlanet, LyricsStyle.Constellation, ParticleLevel.Heavy, SpaceFilter.Natural)),
        };
        if (which == "parts")
        {
            s.Glow = false; s.Style = LyricsStyle.Focus; s.Mode = GlowMode.Liquid;
            void Only(LyricsBackground back, bool ring = false, bool orbit = false, ParticleLevel p = ParticleLevel.Off, SpaceMotion m = SpaceMotion.Still, SpaceBody? disc = SpaceBody.Moon, SpaceBody body = SpaceBody.Earth) =>
                (s.Background, s.Ring, s.Orbit, s.Particles, s.SpaceMotion, s.RingDisc, s.Space) = (back, ring, orbit, p, m, disc, body);
            foreach (var (name, set) in new (string, Action)[]
            {
                ("normal", () => { s.Glow = true; Only(LyricsBackground.Space, true, true, ParticleLevel.Light, SpaceMotion.BeatPulse); }),
                ("still planet", () => s.SpaceMotion = SpaceMotion.Still),
                ("shooting stars", () => (s.Space, s.SpaceMotion) = (SpaceBody.ShootingStars, SpaceMotion.SlowSpin)),
                ("light off", () => (s.Glow, s.SpaceMotion) = (false, SpaceMotion.BeatPulse)),
                ("light on again", () => s.Glow = true),

            })
            {
                set(); s.Update();
                rig.Media.Seek(6.5);
                await Task.Delay(1900);
                await Measure(name, () => 0, check, 3.5);
            }
            lyrics.Close();
            return;
        }
        foreach (var (name, set) in which == "a" ? cases[..4] : cases[4..])
        {
            set(); s.Update();
            rig.Media.Seek(6.5);
            await Task.Delay(2200);
            await Measure(name, () => glow.Frames, check, 6);
        }
        lyrics.Close();
    }

    public static async Task SpeedAsync(Action<string, bool, string> check)
    {
        var rig = Make();
        var real = Display.All().First();
        Display.Pretend = [Laptop];
        using var pulse = new AudioPulse { Demo = true };
        using var glow = new GlowController(rig.Settings, rig.Media, pulse, rig.Colors);
        rig.Media.SteadyChanged += glow.Refresh;
        rig.Settings.Changed += glow.Refresh;
        await rig.Media.StartAsync();
        await Task.Delay(1200);

        bool through = glow.Strips.All(s =>
        {
            nint h = s.Handle;
            long style = GetStyle(h, -20);           // transparent, layered, no-activate, topmost
            return (style & 0x20) != 0 && (style & 0x80000) != 0 && (style & 0x08000000) != 0 && (style & 0x8) != 0 && SendMessage(h, 0x84, 0, 0) == -1;
        });
        check("glow is click-through, on top, never focused", glow.Strips.Count == 4 && through, "");
        check("strips cover the edges exactly", Covers(glow, [Laptop]), "");

        Display.Pretend = [Laptop, Second];
        glow.DisplaysChanged();
        check("a new display stays dark until it is set up", glow.Strips.Count == 4 && Covers(glow, [Laptop]), "");
        Screens.Choose(rig.Settings, Second, ScreenRole.EdgeOnly);
        await Task.Delay(300);
        check("two monitors with different scaling", glow.Strips.Count == 8 && Covers(glow, [Laptop, Second]), "");
        Display.Pretend = [Laptop];
        glow.DisplaysChanged();
        await Task.Delay(200);
        check("unplugged display: the light stays on the other one", glow.Strips.Count == 4 && Covers(glow, [Laptop]), "");

        // Windows outside every monitor are drawn in software, so speed is measured on the real one:
        // the glow is made too faint to notice and only a sliver of the lyrics window is on screen.
        Display.Pretend = [real];
        rig.Settings.Intensity = 0.004;
        glow.DisplaysChanged();
        await Task.Delay(700);
        await Measure("glow", () => glow.Frames, check, 5);

        var lyrics = Hide(new LyricsWindow(rig.Media, rig.Settings, rig.Colors, () => { }, pulse));
        lyrics.OpenOn(real with { X = real.X + real.Width - 1 });
        lyrics.SetLyrics(await Words(), LyricsState.Found);
        lyrics.AskLyrics();
        await Task.Delay(1200);
        rig.Media.Seek(6.5);
        await Measure("glow and lyrics", () => glow.Frames, check, 5);
        rig.Settings.Style = LyricsStyle.Constellation;
        rig.Settings.Update();
        rig.Media.Seek(12);
        await Task.Delay(400);
        await Measure("glow and constellation", () => glow.Frames, check, 5);
        rig.Settings.Style = LyricsStyle.Fisheye;
        rig.Settings.Update();
        rig.Media.Seek(6.8);
        await Task.Delay(400);
        await Measure("glow and fisheye", () => glow.Frames, check, 5);
        rig.Settings.Style = LyricsStyle.Focus;
        rig.Settings.Update();
        rig.Media.Seek(6.5);
        var other = Hide(new LyricsWindow(rig.Media, rig.Settings, rig.Colors, () => { }, pulse, lyrics.Flow));
        other.OpenOn(real with { X = real.X - real.Width + 1 });
        other.SetLyrics(await Words(), LyricsState.Found);
        await Task.Delay(1200);
        await Measure("glow, and lyrics on two displays", () => glow.Frames, check, 5);
        other.Close();
        rig.Settings.Glow = false;
        rig.Settings.Update();
        int seen = 0;
        EventHandler tick = (_, _) => seen++;
        CompositionTarget.Rendering += tick;
        rig.Media.Seek(6.5);
        await Task.Delay(1500);
        await Measure("lyrics alone", () => seen, check, 5);
        rig.Settings.Style = LyricsStyle.Constellation;
        rig.Settings.Update();
        rig.Media.Seek(8);
        await Task.Delay(400);
        await Measure("constellation alone", () => seen, check, 5);
        foreach (var style in new[] { LyricsStyle.Fisheye, LyricsStyle.Chat })
        {
            rig.Settings.Style = style;
            rig.Settings.Update();
            rig.Media.Seek(6.8);
            await Task.Delay(700);
            await Measure($"{style} alone".ToLowerInvariant(), () => seen, check, 5);
        }
        rig.Settings.Style = LyricsStyle.Focus;
        rig.Settings.Particles = ParticleLevel.Heavy;
        rig.Settings.Update();
        rig.Media.Seek(6.8);
        await Task.Delay(700);
        await Measure("lyrics with heavy particles", () => seen, check, 4);
        rig.Settings.Update();
        rig.Media.Seek(21.5); await Task.Delay(1500);
        await Measure("resting note", () => seen, check, 2.5);
        rig.Media.Seek(0.1); await Task.Delay(900);
        await Measure("title card", () => seen, check, 1.4);
        lyrics.AskCover(); await Task.Delay(900);
        await Measure("cover page", () => seen, check, 3);
        lyrics.Hide();
        lyrics.Suspended = true;
        // The desktop lyrics on the real screen, too faint to notice
        rig.Settings.Particles = ParticleLevel.Light;
        rig.Settings.DesktopOpacity = 0.004;
        var words = await Words();
        foreach (var style in new[] { LyricsStyle.Focus, LyricsStyle.Constellation, LyricsStyle.Fisheye, LyricsStyle.Chat })
        {
            rig.Settings.Style = style;
            var over = new DesktopLyrics(rig.Media, rig.Settings, rig.Colors);
            over.SetLyrics(words);
            over.Open();
            rig.Media.Seek(6.8);
            await Task.Delay(700);
            await Measure($"desktop lyrics, {style}".ToLowerInvariant(), () => seen, check, 3);
            check("  and it lets clicks through and never takes the keyboard", !over.IsActive && (GetStyle(new System.Windows.Interop.WindowInteropHelper(over).Handle, -20) & 0x080800A8) == 0x080800A8, "");
            over.Close();
        }
        rig.Settings.Style = LyricsStyle.Focus;
        lyrics.Suspended = false;
        lyrics.Show();
        CompositionTarget.Rendering -= tick;
        rig.Settings.Glow = true;
        rig.Settings.Update();
        await Task.Delay(500);

        rig.Media.PlayPause();
        await Task.Delay(2300);
        int before = glow.Frames;
        check("glow stops drawing after the pause fade", !glow.Running && glow.Strips.Count == 0, "");
        await Measure("paused", null, check, 3);
        check("no frames while paused", glow.Frames == before, "");
        rig.Media.PlayPause();
        await Task.Delay(500);
        check("glow returns on play", glow.Running && glow.Frames > before, "");
        glow.RestWhenPaused = true;
        rig.Media.PlayPause();
        await Task.Delay(2400);
        before = glow.Frames;
        check("light stays up while paused on the cover", glow.Running && glow.Strips.Count == 4, "");
        await Measure("resting light", null, check, 3);
        check("resting light needs no frames", glow.Frames == before && !lyrics.Drawing, $"{glow.Frames - before}");
        rig.Media.PlayPause();
        await Task.Delay(300);
        check("it wakes with the music", glow.Frames > before + 5, "");
        check("test windows never took focus", !lyrics.IsActive, "");
        lyrics.Close();
    }

    static bool Covers(GlowController glow, Display[] displays)
    {
        var rects = glow.Strips.Select(s => { GetWindowRect(s.Handle, out var r); return r; }).ToList();
        return displays.All(d =>
        {
            var mine = rects.Where(r => r.L >= d.X && r.R <= d.X + d.Width && r.T >= d.Y && r.B <= d.Y + d.Height).ToList();
            return mine.Count == 4 && mine.Min(r => r.L) == d.X && mine.Max(r => r.R) == d.X + d.Width && mine.Min(r => r.T) == d.Y && mine.Max(r => r.B) == d.Y + d.Height
                && mine.Count(r => r.R - r.L == d.Width) == 2;
        });
    }

    /// <summary>The light at a strong beat, over black.</summary>
    static unsafe void SaveGlow(string file, ColorPair colors, GlowMode mode)
    {
        int d = 189, w = Laptop.Width, h = Laptop.Height;
        GlowStrip[] strips = [new(Laptop, 0, 0, w, d), new(Laptop, 0, h - d, w, d), new(Laptop, 0, d, d, h - 2 * d), new(Laptop, w - d, d, d, h - 2 * d)];
        var image = new WriteableBitmap(w, h, 96, 96, PixelFormats.Pbgra32, null);
        var black = new uint[w * h];
        Array.Fill(black, 0xFF000000);
        var painter = new GlowPainter();
        var look = new GlowLook(colors, 0.33, 6, 50, 1, 0.75, mode, 0.6, mode is GlowMode.Chase or GlowMode.Split or GlowMode.Liquid ? 1 : 0, 0.3, 0.9);
        if (mode == GlowMode.Liquid) look = look with { Thickness = 4.5 * 3.6, HaloLength = 80 };
        painter.Prepare(look);
        foreach (var s in strips)
        {
            painter.Paint(s, look, d);
            for (int y = 0; y < s.Height; y++)
                for (int x = 0; x < s.Width; x++) black[(s.Y + y) * w + s.X + x] = s.Pixels[y * s.Width + x] | 0xFF000000;
            s.Dispose();
        }
        image.WritePixels(new Int32Rect(0, 0, w, h), black, w * 4, 0);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(image));
        using var f = File.Create(file);
        enc.Save(f);
    }

    static async Task Measure(string what, Func<int>? frames, Action<string, bool, string> check, double seconds)
    {
        var p = Process.GetCurrentProcess();
        // Windows draws next to nothing while the PC is locked, so numbers from then say nothing.
        bool locked = Process.GetProcessesByName("LogonUI").Length > 0;
        int f0 = frames?.Invoke() ?? 0;
        var threads = p.Threads.Cast<ProcessThread>().ToDictionary(x => x.Id, Cpu);
        var c0 = p.TotalProcessorTime;
        int drawn = 0; TimeSpan at = default;
        EventHandler one = (_, e) => { if (e is RenderingEventArgs r && r.RenderingTime != at) { at = r.RenderingTime; drawn++; } };
        if (frames is not null) CompositionTarget.Rendering += one;
        var sw = Stopwatch.StartNew();
        await Task.Delay((int)(seconds * 1000));
        CompositionTarget.Rendering -= one;
        p.Refresh();
        // The screen refreshes at 60 Hz. The limits leave room for whatever else the PC is doing at the time.
        double t = sw.Elapsed.TotalSeconds, core = (p.TotalProcessorTime - c0).TotalSeconds / t * 100, all = core / Environment.ProcessorCount;
        double fps = frames is null ? 0 : (frames() - f0) / t;
        string cpu = $"{core:0.0}% of one core = {all:0.0}% of the PC";
        uint ui = GetCurrentThreadId();
        cpu += " (" + string.Join(", ", p.Threads.Cast<ProcessThread>().Select(x => (x.Id, Ms: Cpu(x) - threads.GetValueOrDefault(x.Id))).Where(x => x.Ms > 20).OrderByDescending(x => x.Ms).Take(4).Select(x => $"{(x.Id == ui ? "ui" : "thread")} {x.Ms / t / 10:0}%")) + ")";
        if (frames is not null && (locked || Process.GetProcessesByName("LogonUI").Length > 0)) Console.WriteLine($"  NOT MEASURED  {what}: this PC is locked");
        else if (frames is null) check($"{what}: almost no CPU", all < 0.5, cpu);
        else check($"{what}: smooth with low CPU", fps >= 45 && all < 8, $"light {fps:0} fps, window {drawn / t:0} fps, {cpu}");
    }

    static double Cpu(ProcessThread t) { try { return t.TotalProcessorTime.TotalMilliseconds; } catch { return 0; } }
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
}
