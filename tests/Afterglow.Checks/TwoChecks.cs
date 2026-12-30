using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using Afterglow.Core;
using Afterglow.Services;
using Afterglow.Views;

/// <summary>Two-screen mode with its Edit panel: the controls on one display, the lyrics on the other. Both are pretend and far off screen.</summary>
static class TwoChecks
{
    static readonly Display Laptop = new("fake1", "Laptop", -20000, -20000, 1920, 1200, 1.5, true) { Key = "laptop", Internal = true }, Monitor = new("fake2", "Monitor", -26000, -20000, 2560, 1440, 1.0, false) { Key = "monitor" };
    [DllImport("user32.dll")] static extern nint SendMessage(nint h, int m, nint w, nint l);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern nint GetStyle(nint h, int i);
    [DllImport("user32.dll")] static extern bool IsIconic(nint h);

    public static void Logic(Action<string, bool, string> check)
    {
        double now = 0;
        var s = new Settings { InMemoryOnly = true };
        var h = new LookHistory(s, () => now);
        void Set(Action a) { a(); s.Update(); }
        for (int i = 0; i < 20; i++) { now += 0.05; Set(() => s.TextSize = 1 + i * 0.01); }
        now += 2; Set(() => s.Style = LyricsStyle.Chat);
        now += 0.1; Set(() => s.Font = "Poster");
        s.SetOffset(new Track("A", "B", "", "t"), 0.4);
        h.Undo(); bool a1 = s.Offsets.Count == 0 && s.Font == "Poster";
        h.Undo(); bool a2 = s.Font == "Rounded" && s.Style == LyricsStyle.Chat;
        h.Undo(); bool a3 = s.Style == LyricsStyle.Focus && s.TextSize == 1.19;
        h.Undo();
        check("undo: one step for each change, one for a whole slider drag, timing too", a1 && a2 && a3 && s.TextSize == 1 && !h.CanUndo, "");
        now += 5; for (int i = 0; i < 9; i++) { now += 0.05; Set(() => { if (i % 3 > 0) s.LyricsX = 0.2 + i * 0.01; if (i % 3 < 2) s.LyricsY = 0.3 + i * 0.01; }); }
        h.Undo();
        check("undo: a drag in the preview is one step", s.LyricsX is null && s.LyricsY is null && !h.CanUndo, "");
        h.Quietly(() => s.Style = LyricsStyle.Fisheye);
        check("undo: a style picked by shuffle is not something to take back", !h.CanUndo && s.Style == LyricsStyle.Fisheye, "");

        // Every setting of a look, changed, saved, reset and loaded again
        s = new Settings { InMemoryOnly = true };
        var plain = Looks.Take(s);
        foreach (var p in typeof(Settings).GetProperties().Where(p => p.IsDefined(typeof(LookAttribute), false)))
        {
            var t = Nullable.GetUnderlyingType(p.PropertyType) ?? p.PropertyType;
            object? v = p.GetValue(s);
            if (t == typeof(bool)) p.SetValue(s, !(bool)v!);
            else if (t == typeof(double)) p.SetValue(s, v is null or 0.0 ? 0.3 : (double)v * 0.95 + (p.Name.EndsWith('X') || p.Name.EndsWith('Y') ? 0.05 : 0));
            else if (t == typeof(int)) p.SetValue(s, (int)v! - 12);
            else if (t.IsEnum) { var all = Enum.GetValues(t); p.SetValue(s, all.GetValue((Array.IndexOf(all, v) + 1) % all.Length)); }
            else if (p.Name is "Color1" or "Color2") p.SetValue(s, "#102030");
            else if (p.Name == "Font") p.SetValue(s, "Storybook");
            else if (p.Name == "RingOwn") p.SetValue(s, "#405060");
            else if (p.Name == "Photo") p.SetValue(s, "photo.jpg");
        }
        s.Clamp();
        var changed = Looks.Take(s);
        var same = changed.Where(c => c.Value.GetRawText() == plain[c.Key].GetRawText()).Select(c => c.Key).ToList();
        Looks.Save(s, "  Mine ");
        Looks.Reset(s);
        bool reset = Looks.Take(s).All(x => x.Value.GetRawText() == plain[x.Key].GetRawText());
        var file = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(s))!;
        Looks.Put(file, file.Presets.Single().Look);
        bool back = Looks.Take(file).All(x => x.Value.GetRawText() == changed[x.Key].GetRawText());
        check($"presets: all {changed.Count} settings are saved to the file, reset and loaded", same.Count == 0 && reset && back && file.Presets[0].Name == "Mine", string.Join(", ", same));
        Looks.Save(s, "mine");
        check("a preset with the same name is replaced", s.Presets.Count == 1, "");
        Looks.Put(s, new() { ["Style"] = JsonSerializer.SerializeToElement("Nonsense"), ["TextSize"] = JsonSerializer.SerializeToElement(99), ["Gone"] = JsonSerializer.SerializeToElement(1) });
        check("a preset from another version can't break anything", s.Style == LyricsStyle.Focus && s.TextSize == 1.4, "");

        var f = new Rect(100, 200, 1000, 600);
        bool inside = true;
        for (double x = 0; x <= 1200; x += 60) for (double y = 0; y <= 900; y += 60) { var r = StageLayout.Around(f, x, y, 480, 200); inside &= r.X >= f.X - 1e-6 && r.Right <= f.Right + 1e-6 && r.Y >= f.Y - 1e-6 && r.Bottom <= f.Bottom + 1e-6 && r.Width >= 480 && r.Height >= 200; }
        // On 29 December 2026 rounding put the limits the wrong way round by a hair, for one size of the window, and the app stopped answering.
        string wrong = "";
        for (int i = 0; i < 400_000 && wrong == ""; i++)
        {
            double fw = 100 + i % 3001 * 1.0 / 1.7, fh = 100 + i % 1999 * 1.0 / 1.3, fx = i % 997 / 17.0, fy = i % 1009 / 13.0;
            var space = new Rect(fx, fy, fw, fh);
            try { var r = StageLayout.Around(space, fx + fw * (i % 101) / 100, fy + fh * (i % 103) / 102, fw * (0.4 + i % 7 / 10.0), fh * (0.24 + i % 9 / 10.0)); if (r.X < fx - 1e-6 || r.Right > fx + fw + 1e-6 || r.Y < fy - 1e-6 || r.Bottom > fy + fh + 1e-6) wrong = $"{space}: {r}"; }
            catch (ArgumentException ex) { wrong = $"{space}: {ex.Message}"; }
        }
        check("the lyrics find their place at every size of the window", wrong == "", wrong);
        check("wherever the lyrics are dragged, their space stays on the screen", inside && StageLayout.Around(f, 600, 500, 1, 1) == f, "");
    }

    public static async Task RunAsync(Action<string, bool, string> check, string? dir)
    {
        if (Application.Current is null) _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LyricsWindow.Quiet = true;
        Display.Pretend = [Laptop, Monitor];
        var s = new Settings { InMemoryOnly = true };
        var history = new LookHistory(s, MediaSource.Now);
        var media = new SideControls.Script(true);
        await media.StartAsync();
        media.Paint(SideControls.Covers[3].Image);
        await Task.Delay(700);
        var view = new ScreenSet(media, s, new ColorFade(MediaSource.Now, media.Art!.Colors), () => { }, null, history);
        s.Changed += view.SettingsChanged;
        s.ScreenChosen += view.Show;
        view.SetLyrics(await Views.Words(DemoMedia.Lyrics), LyricsState.Found);
        LyricsWindow? On(Display d) => view.Windows.FirstOrDefault(w => w.Where?.Key == d.Key);
        async Task<bool> Until(Func<bool> f, double seconds = 5) { for (int i = 0; i < seconds * 50 && !f(); i++) await Task.Delay(20); return f(); }
        async Task Shot(string name)
        {
            if (dir is null) return;
            foreach (var (d, n) in new[] { (Laptop, "laptop"), (Monitor, "monitor") }) if (On(d) is { } w) Views.Save((FrameworkElement)w.Content, Path.Combine(dir, $"two-{name}-{n}.png"), 0.6);
            await Task.Yield();
        }

        view.Show();
        await Task.Delay(200);
        check("with a second display connected, the cover offers two screens", On(Laptop)!.CoverTwo.Visibility == Visibility.Visible, "");
        Screens.SetTwo(s, true);
        await Task.Delay(300);
        var control = On(Laptop)!; var stage = On(Monitor)!;
        check("two screens: controls on the laptop, lyrics on the monitor", view.IsTwo && control.Role == ScreenRole.Controls && stage.Role == ScreenRole.Stage && view.Windows.Count() == 2, "");
        nint hw = new WindowInteropHelper(stage).Handle;
        check("the lyrics screen has no buttons and shows no cover", new UIElement[] { stage.CoverLayer, stage.Side, stage.Controls }.All(e => e.Visibility == Visibility.Collapsed), "");
        SendMessage(hw, 0x112, 0xF020, 0);
        check("it never takes the keyboard, not even when clicked, and can't be minimised", (GetStyle(hw, -20) & 0x08000080) == 0x08000080 && SendMessage(hw, 0x21, 0, 0) == 3 && !IsIconic(hw) && !stage.IsActive, "");
        media.At(8.5);
        await Until(() => stage.Scene is FocusScene);
        check("the cover stays on the laptop while the monitor shows the words", control.Page == Page.Cover && control.Shift == 0 && stage.PhraseStart is not null && stage.Shift == 1, "");
        await Shot("playing");

        // Changing everything during a song
        control.OpenPanel();
        await Task.Delay(500);
        var panel = control.Panel!;
        foreach (var head in panel.Heads.Where(x => x.IsChecked != true)) head.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        await Task.Delay(100);
        check("the panel shows a live picture of the monitor", panel.Preview.ActualWidth > 200 && Math.Abs(panel.Preview.ActualWidth / panel.Preview.ActualHeight - 2560.0 / 1440) < 0.02, $"{panel.Preview.ActualWidth:0}x{panel.Preview.ActualHeight:0}");
        await Shot("panel");
        double from = media.Position; long began = Stopwatch.GetTimestamp(); double slowest = 0; bool showed = true; string late = "";
        var changes = new List<(string, Action)>
        {
            ("size", () => s.TextSize = 1.2), ("font", () => s.Font = "Storybook"), ("colours", () => (s.CustomColors, s.Color1) = (true, "#FF8040")), ("background", () => s.Background = LyricsBackground.BlurredArt),
            ("space", () => (s.Background, s.Space, s.SpaceView) = (LyricsBackground.Space, SpaceBody.Mars, SpaceAngle.CloseUp)), ("filter", () => (s.SpaceFilter, s.SpaceBlur) = (SpaceFilter.Neon, 0.4)),
            ("icons", () => s.Icons = IconStyle.Emoji), ("particles", () => s.Particles = ParticleLevel.Heavy), ("edge", () => s.Mode = GlowMode.Pulse), ("place", () => (s.LyricsX, s.LyricsY) = (0.3, 0.6)),
        };
        foreach (var style in Enum.GetValues<LyricsStyle>().Where(x => x != LyricsStyle.Focus).Append(LyricsStyle.Focus)) changes.Add((style.ToString(), () => s.Style = style));
        foreach (var (name, change) in changes)
        {
            var scene = stage.Scene;
            long t0 = Stopwatch.GetTimestamp();
            change(); s.Update();
            double ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            if (ms > slowest) (slowest, late) = (ms, name);
            showed &= stage.Scene is not null && stage.Shift == 1 && control.Page == Page.Cover;
            if (name is "size" or "font" || Enum.TryParse<LyricsStyle>(name, out _)) showed &= stage.Scene != scene;
            await Task.Delay(120);
        }
        double drift = media.Position - from - Stopwatch.GetElapsedTime(began).TotalSeconds;
        check($"{changes.Count} changes during a song: each is there at once and the song time runs on", showed && Math.Abs(drift) < 0.002, $"slowest {slowest:0} ms ({late}), drift {drift * 1000:0.0} ms");
        check("and the laptop still shows the cover and the panel", control.Panel == panel && control.Shift == 0, "");

        // Space on the monitor
        Looks.Reset(s);
        (s.Background, s.Space) = (LyricsBackground.Space, SpaceBody.Earth); s.Update();
        await Until(() => stage.Space.Scene is PlanetScene && !stage.Space.Busy, 30);
        check("space behind the lyrics on the monitor", stage.Space.Scene is PlanetScene && stage.Scene is not null && stage.Shift == 1 && control.Space.Scene is null, "");
        await Shot("space");
        s.Space = SpaceBody.SolarSystem; s.Update();
        await Until(() => stage.Space.Scene is SolarScene && !stage.Space.Busy, 30);
        var jupiter = ((SolarScene)stage.Space.Scene!).Where(SpaceBody.Jupiter);
        panel.Preview.Press(jupiter); panel.Preview.Release(jupiter);
        await Until(() => ((SolarScene)stage.Space.Scene!).Flying); await Until(() => !((SolarScene)stage.Space.Scene!).Flying);
        jupiter = ((SolarScene)stage.Space.Scene!).Where(SpaceBody.Jupiter);
        check("a click on Jupiter in the preview flies there on the monitor", s.SpaceFocus == SpaceBody.Jupiter && Math.Abs(jupiter.X - 0.5) < 0.05, $"{s.SpaceFocus} at {jupiter.X:0.00}");
        await Shot("jupiter");
        s.Background = LyricsBackground.Black; s.Update();
        check("another background lets go of the planets", await Until(() => stage.Space.Scene is null), "");

        // The visualizer
        (s.Ring, s.RingX, s.RingY, s.Background, s.Space, s.SpaceView) = (true, 0.8, 0.5, LyricsBackground.Space, SpaceBody.Neptune, SpaceAngle.Horizon); s.Update();
        await Until(() => stage.Ring.Levels.Count > 0 && stage.RingLayer.Opacity == 1);
        panel.Preview.Press(new Point(0.8, 0.5));
        for (int i = 1; i <= 10; i++) panel.Preview.Drag(new Point(0.8 - i * 0.005, 0.5 + i * 0.02));
        panel.Preview.Release(new Point(0.75, 0.7));
        await Task.Delay(100);
        check("dragging the visualizer in the preview moves it on the monitor, not the lyrics", s.RingX is > 0.7 and < 0.8 && s.RingY is > 0.6 && s.LyricsX is null && Math.Abs((stage.Ring.Place.X + stage.Ring.Place.Width / 2) * Dpi(stage) / 2560 - s.RingX.Value) < 0.03, $"{s.RingX}, {s.RingY}");
        await Until(() => !stage.Space.Busy);
        await Shot("ring");
        s.Ring = false; s.Update();
        check("and off", await Until(() => stage.RingLayer.Visibility == Visibility.Collapsed), "");

        // Dragging in the preview
        Looks.Reset(s); s.Update();
        await Task.Delay(300);
        media.At(8.5); media.PlayPause(); await Task.Delay(900); stage.Redraw();
        var preview = panel.Preview;
        double depth = 0; while (history.CanUndo && depth++ < 200) history.Undo();
        Looks.Reset(s); s.Update();
        preview.Press(new Point(0.5, 0.6)); preview.Drag(new Point(0.503, 0.601)); preview.Release(new Point(0.503, 0.601));
        check("a click in the preview moves nothing", s.LyricsX is null, "");
        preview.Press(new Point(0.5, 0.6));
        for (int i = 1; i <= 30; i++) { preview.Drag(new Point(0.5 - i * 0.008, 0.6 + i * 0.004)); if (i % 6 == 0) await Task.Delay(20); }
        preview.Release(new Point(0.26, 0.72));
        await Until(() => !stage.Drawing); await Task.Delay(250);
        var place = Bounds(stage);
        check("dragging the lyrics in the preview moves them on the monitor", s.LyricsX is < 0.3 && s.LyricsY is > 0.6 && Math.Abs(place.X + place.Width / 2 - s.LyricsX!.Value * 2560 / Dpi(stage)) < 40, $"{s.LyricsX}, {s.LyricsY}");
        await Shot("dragged");
        history.Undo();
        check("undo puts them back", s.LyricsX is null, "");

        bool fits = true; string bad = "";
        foreach (var style in Enum.GetValues<LyricsStyle>())
            foreach (var (x, y) in new[] { (0.1, 0.1), (0.9, 0.9), (0.1, 0.9), (0.9, 0.1), (0.5, 0.5), (0.3, 0.6) })
            {
                (s.Style, s.LyricsX, s.LyricsY) = (style, x, y); s.Update();
                await Task.Delay(190);
                for (double t = 3.2; t < 20; t += 3.1)
                {
                    media.At(t); stage.Redraw();
                    if (stage.Scene is not { } scene || !scene.Shown.Any()) continue;
                    var b = Bounds(stage);
                    double w = ((FrameworkElement)stage.Content).ActualWidth, hh = ((FrameworkElement)stage.Content).ActualHeight;
                    // Fisheye fades its outer words and lets them pass the edge on purpose.
                    bool ok = style is LyricsStyle.Fisheye or LyricsStyle.Chat || b.X >= -2 && b.Y >= -2 && b.Right <= w + 2 && b.Bottom <= hh + 2;
                    if (!ok) { fits = false; bad += $" {style}@{x},{y}t{t:0.0}:{b.X:0},{b.Y:0},{b.Right:0},{b.Bottom:0}"; }
                }
            }
        check("in every corner, every style stays on the monitor", fits, bad);
        Looks.Reset(s); s.Update();

        // Pause and play
        media.At(8.5); if (!media.IsPlaying) media.PlayPause();
        await Until(() => stage.Dim.Opacity == 0);
        double? phrase = stage.PhraseStart;
        media.PlayPause(); double held = media.Position;
        bool dimmed = await Until(() => stage.Dim.Opacity > 0.5 && !stage.Drawing);
        check("pausing dims the monitor and freezes the words; then nothing is drawn", dimmed && stage.PhraseStart == phrase && stage.Page == Page.Lyrics && control.Page == Page.Cover, "");
        await Shot("paused");
        s.TextSize = 1.3; s.Update(); await Task.Delay(200);
        check("a change while paused shows too, at the same words", stage.PhraseStart == phrase && stage.Scene is not null && stage.Dim.Opacity > 0.5, "");
        await Task.Delay(400);
        media.PlayPause(); double again = media.Position;
        check("play goes on from the same position", Math.Abs(again - held) < 0.02 && stage.PhraseStart == phrase, $"{held:0.000} s, {again:0.000} s");
        await Until(() => stage.Dim.Opacity == 0);

        // Swapping
        var scene1 = stage.Scene;
        media.At(8.5); stage.Redraw(); scene1 = stage.Scene;
        Screens.Swap(s);
        await Task.Delay(60);
        check("swapped: the same two windows on the other screens, with the panel still open", On(Laptop) == stage && On(Monitor) == control && control.Panel == panel && stage.Shift == 1 && stage.Scene is not null, "");
        await Task.Delay(300);
        await Shot("swapped");
        Screens.Swap(s); await Task.Delay(200);
        check("and back", On(Laptop) == control && On(Monitor) == stage, "");

        // Unplugging
        Display.Pretend = [Laptop]; view.DisplaysChanged(); await Task.Delay(300);
        check("monitor unplugged: one screen with cover and lyrics, still open", view.Windows.Count() == 1 && On(Laptop)!.Role == ScreenRole.Lyrics && On(Laptop)!.Panel is not null && !view.IsTwo, "");
        media.At(8.6); await Until(() => On(Laptop)!.Scene is not null);
        check("and the lyrics go on there", On(Laptop)!.Scene is not null, "");
        await Shot("unplugged");
        Display.Pretend = [Laptop, Monitor with { Id = "fake9", X = 30000 }]; view.DisplaysChanged(); await Task.Delay(300);
        check("plugged in again: two screens again", view.IsTwo && On(Laptop)!.Role == ScreenRole.Controls && On(Monitor)!.Role == ScreenRole.Stage && On(Monitor)!.PhraseStart is not null, "");
        Display.Pretend = [Laptop, Monitor with { Key = "tv" }]; view.DisplaysChanged(); await Task.Delay(200);
        check("another monitor takes its place", view.IsTwo && view.Windows.Any(w => w.Role == ScreenRole.Stage && w.Where!.Key == "tv"), "");
        Display.Pretend = [Laptop, Monitor]; view.DisplaysChanged();
        var copy = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(s))!;
        check("the setup is saved", copy.TwoScreens && copy.ControlDisplay == "laptop" && copy.StageDisplay == "monitor", "");
        view.Close(); view.Show(); await Task.Delay(200);
        check("opened again: two screens", view.IsTwo, "");

        // Other sizes
        bool every = true; string sizes = "";
        foreach (var d in new[] { Monitor with { Width = 3440, Height = 1440 }, Monitor with { Width = 1080, Height = 1920 }, Monitor with { Width = 3840, Height = 2160, Scale = 2 }, Monitor with { Width = 1280, Height = 720 }, Monitor })
        {
            Display.Pretend = [Laptop, d]; view.DisplaysChanged(); await Task.Delay(250);
            var w = On(d)!; media.At(8.5); w.Redraw(); await Task.Delay(60);
            var b = Bounds(w); var root = (FrameworkElement)w.Content;
            bool ok = Math.Abs(root.ActualWidth * Dpi(w) - d.Width) < 2 && w.Scene is not null && b.X >= 0 && b.Right <= root.ActualWidth && b.Bottom <= root.ActualHeight;
            every &= ok; if (!ok) sizes += $" {d.Width}x{d.Height}";
        }
        check("a monitor of another size or shape", every, sizes);

        // Duplicate
        Display.Pretend = [Laptop]; Display.PretendDuplicated = true; view.DisplaysChanged(); await Task.Delay(200);
        check("Windows set to Duplicate: it says what to press", Screens.TwoProblem()!.Contains("Win+P") && On(Laptop)!.CoverHint.Text.Contains("Extend") && On(Laptop)!.CoverHint.Visibility == Visibility.Visible, "");
        Display.PretendDuplicated = false; view.DisplaysChanged();
        check("only one screen: it says so", Screens.TwoProblem()!.Contains("Only one screen"), "");
        Display.Pretend = [Laptop, Monitor];
        Screens.Choose(s, Monitor, ScreenRole.AlbumArt); await Task.Delay(200);
        check("setting up a display by hand ends two-screen mode", !s.TwoScreens && On(Monitor)!.Role == ScreenRole.AlbumArt && !s.Screens.ContainsValue(ScreenRole.Stage), "");
        view.Close();
        Display.PretendDuplicated = null;
    }

    static double Dpi(Window w) => System.Windows.Media.VisualTreeHelper.GetDpi(w).DpiScaleX;
    static Rect Bounds(LyricsWindow w)
    {
        var all = Rect.Empty;
        foreach (var (_, where, seen) in w.Scene!.Shown) if (seen > 0.05) all.Union(where);
        return all;
    }
}
