using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Afterglow.Core;
using Afterglow.Glow;
using Afterglow.Services;
using Afterglow.Views;

/// <summary>The quick light panel on pretend monitors far away.</summary>
static class PanelChecks
{
    [DllImport("user32.dll")] static extern bool GetWindowRect(nint h, out RECT r);
    struct RECT { public int L, T, R, B; }

    public static async Task RunAsync(Action<string, bool, string> check, string? dir)
    {
        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LyricsWindow.Quiet = true;
        Display laptop = new("fake1", "Laptop", -20000, -20000, 1920, 1200, 1.5, true), second = new("fake2", "Second", -25000, -20000, 1366, 768, 1, false);
        Display.Pretend = [laptop, second];
        var s = new Settings { InMemoryOnly = true };
        check("defaults: Liquid, 60/40, Focus, album art", s is { Mode: GlowMode.Liquid, Balance: 0.6, Style: LyricsStyle.Focus, Background: LyricsBackground.AlbumArt, TwoColors: true }, "");
        int quit = 0, player = 0;
        var p = new LightPanel(s, () => player++, () => { }, () => quit++);
        T Get<T>(string name) where T : class => (T)p.FindName(name);
        RECT Where() { GetWindowRect(new System.Windows.Interop.WindowInteropHelper(p).Handle, out var r); return r; }
        string Text(RECT r) => $"{r.L},{r.T} to {r.R},{r.B}";
        bool Inside(RECT r, Display d) => r.L >= d.X && r.T >= d.Y && r.R <= d.X + d.Width && r.B <= d.Y + d.Height - 48 * d.Scale;

        p.Toggle(laptop.X + 1700, laptop.Y + 1180);          // the tray, bottom right
        await Task.Delay(400);
        var at = Where();
        check("opens beside the tray, inside the desktop", p.IsVisible && Inside(at, laptop) && at.B > laptop.Y + 1050 && at.R > laptop.X + 1600, Text(at));
        void Draw(string name)
        {
            if (dir is null) return;
            var card = Get<FrameworkElement>("Card");
            var b = new RenderTargetBitmap((int)(card.ActualWidth * 1.5), (int)(card.ActualHeight * 1.5), 144, 144, PixelFormats.Pbgra32);
            b.Render(card);
            var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(b));
            using var f = File.Create(Path.Combine(dir, name)); enc.Save(f);
        }
        Draw("panel.png");

        // Live: every control changes its setting at once, and the running light follows without new windows
        var media = new DemoMedia();
        var colors = new ColorFade(MediaSource.Now, ColorPair.Default);
        using var pulse = new AudioPulse { Demo = true };
        using var glow = new GlowController(s, media, pulse, colors);
        media.SteadyChanged += glow.Refresh; s.Changed += glow.Refresh;
        await media.StartAsync();
        await Task.Delay(500);
        void Segment(string row, int i) => ((RadioButton)Get<Panel>(row).Children[i]).IsChecked = true;
        void Flip(string box) { var c = Get<CheckBox>(box); c.IsChecked = c.IsChecked != true; c.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); }
        bool ok = true;
        for (int i = 0; i < 5; i++) { Segment("ModeRow", i); ok &= s.Mode == (GlowMode)i; await Task.Delay(120); ok &= glow.Running; }
        Segment("StyleRow", 1); ok &= s.Style == LyricsStyle.Constellation;
        Segment("BackRow", 2); ok &= s.Background == LyricsBackground.BlurredArt;
        Segment("CountRow", 0); ok &= !s.TwoColors && !Get<FrameworkElement>("BalanceRow").IsEnabled; Segment("CountRow", 1); ok &= s.TwoColors;
        Flip("AwakeBox"); ok &= s.KeepAwake; Flip("GlowBox"); ok &= !s.Glow; Flip("GlowBox"); ok &= s.Glow;
        check("every choice applies at once", ok, "");
        await Task.Delay(300);
        var before = glow.Strips[0]; int swaps = 0;
        for (double v = 60; v <= 120; v += 5) { Get<Slider>("SpreadSlider").Value = v; if (glow.Strips[0] != before) { swaps++; before = glow.Strips[0]; } await Task.Delay(15); }
        Get<Slider>("ThicknessSlider").Value = 6; Get<Slider>("BalanceSlider").Value = 75;
        check("sliders apply live, windows are replaced only now and then", s is { Spread: 120, Thickness: 6, Balance: 0.75 } && swaps is >= 1 and <= 5 && glow.Strips.Count == 4, $"{swaps} replacements over 13 steps");

        Flip("OwnBox"); await Task.Delay(250);
        at = Where();
        check("colour wheels unfold and the panel stays inside", s.CustomColors && Get<FrameworkElement>("Wheels").IsVisible && Inside(at, laptop), Text(at));
        var wheel = Get<ColorWheel>("Wheel1");
        void Pick(ColorWheel w, double hue, double strength) { w.Show(hue, strength); typeof(ColorWheel).GetField("Picked", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(w).As<Action>()(); }
        Pick(wheel, 120, 1); Get<Slider>("Bright1").Value = 50;
        ok = s.CustomPair.A == Color.FromRgb(0, 128, 0) || s.CustomPair.A == Color.FromRgb(0, 127, 0);
        Get<Slider>("Bright1").Value = 100; ok &= s.CustomPair.A == Color.FromRgb(0, 255, 0);
        Pick(Get<ColorWheel>("Wheel2"), 240, 1); Get<Slider>("Bright2").Value = 100; ok &= s.CustomPair.B == Color.FromRgb(0, 0, 255);
        Pick(wheel, 200, 0); Pick(wheel, 200, 0.5); ok &= Math.Abs(wheel.Hue - 200) < 0.01;
        check("wheel and brightness choose the colour", ok, $"{s.Color1} {s.Color2}");
        Draw("panel-colours.png");

        var rows = Get<Panel>("DisplayRows");
        RadioButton Role(int display, ScreenRole r) => (RadioButton)((Panel)rows.Children[display]).Children.OfType<System.Windows.Controls.Primitives.UniformGrid>().First().Children[(int)r];
        int chosen = 0; s.ScreenChosen += () => chosen++;
        ok = rows.Children.Count == 2 && Role(0, ScreenRole.Lyrics).IsChecked == true && Role(1, ScreenRole.Off).IsChecked == true && glow.Strips.Count == 4;
        Role(1, ScreenRole.EdgeOnly).IsChecked = true; await Task.Delay(200); ok &= glow.Strips.Count == 8 && chosen == 0;
        Role(1, ScreenRole.Lyrics).IsChecked = true; ok &= chosen == 1 && Screens.Roles(s).All(r => r.Role == ScreenRole.Lyrics);
        Role(0, ScreenRole.Off).IsChecked = true; await Task.Delay(200); ok &= glow.Strips.Count == 4 && glow.Strips.All(x => x.Display == second);
        check("displays: each has its own choice, and the light follows", ok, "");
        Display.Pretend = [laptop]; p.ShowDisplays();
        check("display unplugged: its row goes, the other keeps its choice", rows.Children.Count == 1 && Role(0, ScreenRole.Off).IsChecked == true, "");
        Display.Pretend = [laptop, second]; p.ShowDisplays();
        check("plugged in again: it shows what it did before", rows.Children.Count == 2 && Role(1, ScreenRole.Lyrics).IsChecked == true, "");

        p.Toggle(0, 0); ok = !p.IsVisible; p.Toggle(laptop.X + 1700, laptop.Y + 1180); ok &= !p.IsVisible;      // the same click
        await Task.Delay(450); p.Toggle(laptop.X + 1700, laptop.Y + 1180); ok &= p.IsVisible;
        check("a second click closes it, a later one opens it", ok, "");
        p.Toggle(0, 0); await Task.Delay(450);
        Display.Pretend = [second]; p.ShowDisplays(); p.Toggle(second.X + 5, second.Y + 5); await Task.Delay(300); at = Where();
        check("small screen, taskbar at the top left: still inside", Inside(at, second), Text(at));

        var copy = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(s))!;
        check("saved and read back", (copy.Mode, copy.Style, copy.Background, copy.Balance, copy.TwoColors, copy.KeepAwake, copy.Color1, copy.CustomColors) == (s.Mode, s.Style, s.Background, s.Balance, s.TwoColors, s.KeepAwake, s.Color1, s.CustomColors), "");
        check("never took focus", !p.IsActive, "");
        p.Close();
    }

    static T As<T>(this object? o) => (T)o!;
}
