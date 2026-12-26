using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Afterglow.Core;
using Afterglow.Glow;
using Afterglow.Services;
using Afterglow.Views;

/// <summary>The live wallpaper, and what rests while a game runs. Everything is far outside the screen, so nothing shows on the PC that runs this.</summary>
static class WallpaperChecks
{
    [DllImport("user32.dll")] static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32.dll")] static extern bool IsWindow(nint hwnd);
    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool EnumChildWindows(nint parent, ChildProc proc, nint data);
    delegate bool ChildProc(nint hwnd, nint data);

    static double Copy(nint hwnd) { nint dc = GetDC(hwnd); double sum = 0; int n = 0; for (int y = 20; y < 600; y += 24) for (int x = 0; x < 800; x += 24, n++) { uint c = GetPixel(dc, x, y); if (c != 0xFFFFFFFF) sum += (c & 255) + (c >> 8 & 255) + (c >> 16 & 255); } ReleaseDC(hwnd, dc); return sum / n / 765; }

    [DllImport("user32.dll")] static extern nint GetDC(nint hwnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(nint hwnd, nint dc);
    [DllImport("gdi32.dll")] static extern uint GetPixel(nint dc, int x, int y);

    /// <summary>The column of pixels that this test itself has put on the screen, and nothing else.</summary>
    static (int R, int G, int B) Column(int x, int y, int h)
    {
        nint dc = GetDC(0); long r = 0, g = 0, b = 0; int n = 0;
        for (int i = 60; i < h - 60; i += 8, n++) { uint c = GetPixel(dc, x, y + i); r += c & 255; g += c >> 8 & 255; b += c >> 16 & 255; }
        ReleaseDC(0, dc);
        return ((int)(r / n), (int)(g / n), (int)(b / n));
    }

    /// <summary>How a window inside another one is drawn, for each kind of desktop. Uses windows of its own, with one column of pixels on the screen.</summary>
    public static async Task BehindAsync(Action<string, bool, string> check)
    {
        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LyricsWindow.Quiet = true;
        var main = Display.All()[0];
        var media = new SideControls.Script(true);
        await media.StartAsync();
        media.At(12);
        // A colour that can't be mistaken for anything else
        media.Paint(BitmapSource.Create(64, 64, 96, 96, PixelFormats.Bgr32, null, Enumerable.Repeat(new byte[] { 255, 0, 255, 0 }, 64 * 64).SelectMany(p => p).ToArray(), 256));
        var s = new Settings { InMemoryOnly = true, Background = LyricsBackground.BlurredArt, Particles = ParticleLevel.Off };
        foreach (var (bare, raised) in new[] { (false, false), (true, true), (true, false) })
        {
            nint desk = new HwndSource(new HwndSourceParameters("desk", 800, 600) { PositionX = main.X - 799, PositionY = main.Y, WindowStyle = unchecked((int)0x90000000), ExtendedWindowStyle = 0x08000088 | (bare ? 0x200000 : 0) }).Handle;
            nint icons = new HwndSource(new HwndSourceParameters("icons", 10, 10) { ParentWindow = desk, WindowStyle = 0x50000000 }).Handle;
            var w = new LyricsWindow(media, s, new ColorFade(MediaSource.Now, ColorPair.Default), () => { }) { Role = ScreenRole.Wallpaper };
            bool ok = w.OpenBehind(new Display("x", "", main.X - 799, main.Y, 800, 600, 1, true), new DesktopHost.Place(desk, icons, raised));
            int n = 0; EventHandler one = (_, _) => n++;
            CompositionTarget.Rendering += one;
            await Task.Delay(2500);
            CompositionTarget.Rendering -= one;
            var (r, g, b) = Column(main.X, main.Y, 600);
            if (n < 60) Console.WriteLine($"  NOT MEASURED  this PC is locked or its screen is off ({n / 2.5:0} fps)");
            // Without the layered frame nothing would show there. This proves that the measurements notice it.
            else if (bare && !raised) check("a wallpaper that can't be seen is noticed", !(r > 60 && b > 60 && g < 20) && Copy(Native.Handle(w)) < 0.01, $"{r} {g} {b}, {Copy(Native.Handle(w)):0.000}");
            else check(bare ? "it can be seen on a desktop that is drawn in one piece (Windows 11 since 24H2)" : "it can be seen on the older kind of desktop", ok && r > 60 && b > 60 && g < 20, $"{r} {g} {b}, {n / 2.5:0} fps");
            w.Close();
            DestroyWindow(desk);
        }
    }

    public static async Task RunAsync(Action<string, bool, string> check, string? dir)
    {
        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LyricsWindow.Quiet = true;

        // ---- what counts as a game, and what hides the desktop ----
        Display one = new("d1", "", 0, 0, 1920, 1080, 1, true), two = new("d2", "", 1920, 0, 2560, 1440, 1.25, false);
        static ScreenWatch.Seen W(int x, int y, int r, int b, bool max = false, bool front = false, string name = "App", bool overlay = false) => new(x, y, r, b, max, front, name, overlay);
        (bool, string) J(params ScreenWatch.Seen[] w) { var (g, h) = ScreenWatch.Judge([.. w], [one, two]); return (g, string.Join(",", h)); }
        check("a full-screen program in front is a game; it hides its own display only", J(W(1920, 0, 4480, 1440, front: true)) == (true, "d2"), "");
        check("a normal or a maximised window is no game", J(W(100, 100, 900, 800, front: true)) == (false, "") && J(W(-8, -8, 1928, 1048, true, true)) == (false, "d1"), "");
        check("the desktop, the taskbar and invisible overlays hide nothing", J(W(0, 0, 4480, 1440, front: true, name: "Progman"), W(0, 0, 4480, 1440, name: "WorkerW"), W(0, 0, 1920, 1080, overlay: true)) == (false, ""), "");
        check("a window across both displays hides both", J(W(0, 0, 4480, 1440)) == (false, "d1,d2"), "");

        // ---- a desktop of our own ----
        nint Make(string name, nint parent, int style) => new HwndSource(new HwndSourceParameters(name, 800, 600) { PositionX = parent == 0 ? -20000 : 0, PositionY = parent == 0 ? -20000 : 0, ParentWindow = parent, WindowStyle = style, ExtendedWindowStyle = 0x08000080 }).Handle;
        (nint Desktop, nint Icons) Desk() { nint d = Make("desk", 0, unchecked((int)0x90000000)); return (d, Make("icons", d, 0x50000000)); }
        var desk = Desk();
        DesktopHost.Pretend = () => IsWindow(desk.Desktop) ? new DesktopHost.Place(desk.Desktop, desk.Icons, true) : null;
        Display a = new("fake1", "", -20000, -20000, 800, 600, 1, true), b = new("fake2", "", -19000, -20000, 640, 480, 1, false);
        Display.Pretend = [a, b];
        nint front = GetForegroundWindow();
        var media = new SideControls.Script(true);
        await media.StartAsync();
        media.Paint(SideControls.Covers[1].Image);
        media.At(12);
        var s = new Settings { InMemoryOnly = true, Background = LyricsBackground.Space, Ring = true };
        using var pulse = new AudioPulse { Demo = true };
        var wall = new Wallpaper(media, s, new ColorFade(MediaSource.Now, ColorPair.Default), pulse, null);
        int failed = 0; wall.Failed += () => failed++;
        wall.SetLyrics(await Views.Words(), LyricsState.Found);
        wall.Arrange();
        bool closed = !wall.IsOpen;
        s.Wallpaper = true; s.Update();
        await Task.Delay(2500);
        var w = wall.Windows.First();
        nint hwnd = Native.Handle(w);
        check("switched on, it is in the desktop, right behind the icons, and covers the display", closed && wall.Windows.Count() == 1 && DesktopHost.Holds(hwnd, DesktopHost.Find()!.Value, a), "");
        check("it takes neither the keyboard nor a place in the taskbar", GetForegroundWindow() == front && !w.ShowInTaskbar && !w.IsActive, "");

        check("it draws the background, the visualizer and the lyrics", w.Drawing && w.PhraseStart is not null && w.Ring.Levels.Count > 0, "");
        if (dir is not null) Views.Save((FrameworkElement)w.Content, Path.Combine(dir, "wallpaper.png"), 1);
        media.PlayPause();
        await Task.Delay(2200);
        check("paused, the words fade, the picture stays bright and nothing is drawn any more", ((UIElement)w.FindName("Stage")).Opacity == 0 && ((UIElement)w.FindName("Dim")).Opacity == 0 && !w.Drawing, "");
        media.PlayPause();
        await Task.Delay(1200);
        wall.Hidden = ["fake1"];
        bool rests = !w.Drawing;
        wall.Hidden = [];
        check("nothing is drawn while another window hides the desktop, and it goes on after that", rests && w.Drawing, "");

        // A game
        wall.Calm = true;
        await Task.Delay(2500);
        var bars = w.Ring.Levels.ToArray(); double angle = w.Ring.Angle;
        double? phrase = w.PhraseStart;
        await Task.Delay(1500);
        check("while a game runs the visualizer rests and the words go on", w.Ring.Angle == angle && w.Ring.Levels.SequenceEqual(bars) && bars.Max() < 0.05 && w.Drawing, $"{bars.Max():0.00}");
        wall.Calm = false;
        await Task.Delay(400);
        check("after the game it moves again", w.Ring.Angle != angle && w.Ring.Levels.Max() > 0.1, "");

        s.WallpaperEverywhere = true; s.Update();
        await Task.Delay(500);
        check("\"On every display\" adds the others", wall.Windows.Count() == 2 && wall.Windows.All(x => DesktopHost.Holds(Native.Handle(x), DesktopHost.Find()!.Value, x.Where!)), "");
        Display.Pretend = [a with { Width = 700, Height = 500 }];
        wall.Arrange();
        await Task.Delay(300);
        check("a display that is unplugged or changes its size is followed", wall.Windows.Count() == 1 && wall.Windows.First() == w && DesktopHost.Holds(hwnd, DesktopHost.Find()!.Value, Display.Pretend[0]), "");
        Display.Pretend = [a];

        // Explorer restarts
        DestroyWindow(desk.Desktop);
        await Task.Delay(300);
        bool gone = !wall.IsOpen;
        desk = Desk();
        await Task.Delay(2500);
        check("when Explorer restarts the wallpaper comes back by itself", gone && wall.IsOpen && failed == 0 && DesktopHost.Holds(Native.Handle(wall.Windows.First()), DesktopHost.Find()!.Value, a), $"{gone} {wall.IsOpen}");
        s.Wallpaper = false; s.Update();
        check("switched off, it is gone", !wall.IsOpen, "");
        DesktopHost.Pretend = () => null;
        s.Wallpaper = true; s.Update();
        await Task.Delay(8600);
        check("where Windows doesn't allow it, it gives up and says so once", failed == 1 && !wall.IsOpen, $"{failed}");
        s.Wallpaper = false; s.Update();

        // ---- the edge light during a game ----
        var glow = new GlowController(s, media, pulse, new ColorFade(MediaSource.Now, ColorPair.Default)) { Calm = true };
        glow.Refresh();
        await Task.Delay(2500);
        int frames = glow.Frames;
        await Task.Delay(700);
        int still = glow.Frames - frames;
        glow.Calm = false;
        frames = glow.Frames;
        await Task.Delay(700);
        check("the edge light stands still during a game and flows after it", still <= 2 && glow.Frames - frames > 15, $"{still}, then {glow.Frames - frames}");
        glow.Dispose();

        // ---- this PC's own desktop, with a window far outside the screen ----
        DesktopHost.Pretend = null;
        // Windows only draws what can be seen, so one column of pixels is on the real screen, behind everything that is open.
        Display.Pretend = null;
        var main = Display.All()[0];
        Display.Pretend = [a = a with { X = main.X - 799, Y = main.Y }];
        var here = DesktopHost.Find();
        check("this version of Windows has a place behind the icons", here is not null, $"Windows build {Environment.OSVersion.Version.Build}, {(here?.Raised == true ? "in one piece" : "separate windows")}");
        if (here is { } real)
        {
            async Task<(double Bright, double Fps)> Measure(nint h)
            {
                int n = 0; EventHandler one = (_, _) => n++;
                CompositionTarget.Rendering += one;
                await Task.Delay(1500);
                CompositionTarget.Rendering -= one;
                return (Copy(h), n / 1.5);
            }
            s.Wallpaper = true; s.Update();
            await Task.Delay(2500);
            w = wall.Windows.FirstOrDefault();
            hwnd = w is null ? 0 : Native.Handle(w);
            check("the wallpaper goes there, right behind the icons, and covers the display", w is not null && DesktopHost.Holds(hwnd, real, a) && w.Drawing, "");
            var seen = await Measure(hwnd);
            if (seen.Fps < 40) Console.WriteLine($"  NOT MEASURED  whether it is really drawn: this PC is locked or its screen is off ({seen.Fps:0} frames a second)");
            else check("it is really drawn there, and smoothly", seen.Bright > 0.05, $"{seen.Bright:0.000} at {seen.Fps:0} frames a second");
            s.Wallpaper = false; s.Update();
            await Task.Delay(200);
            int left = 0;
            EnumChildWindows(real.Parent, (h, _) => { if (h == hwnd) left++; return true; }, 0);
            check("afterwards nothing is left in it", left == 0 && !IsWindow(hwnd), "");
        }
    }
}
