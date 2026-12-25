using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Afterglow.Core;
using Afterglow.Services;
using Afterglow.Views;

/// <summary>The lyrics over the desktop, on pretend displays far off screen.</summary>
static class DesktopChecks
{
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern nint GetStyle(nint h, int index);
    [DllImport("user32.dll")] static extern nint SendMessage(nint h, int m, nint w, nint l);
    [DllImport("user32.dll")] static extern bool GetWindowRect(nint h, out Native.RECT r);

    static readonly Display Laptop = new("fake1", "Laptop", -20000, -20000, 1920, 1200, 1.5, true) { Key = "laptop" }, Tall = new("fake2", "Tall", -26000, -20000, 1080, 1920, 1.0, false) { Key = "tall" };

    public static async Task RunAsync(Action<string, bool, string> check, string? dir)
    {
        if (Application.Current is null) _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Display.Pretend = [Laptop, Tall];
        var s = new Settings { InMemoryOnly = true };
        var media = new SideControls.Script(true);
        await media.StartAsync();
        media.Paint(SideControls.Covers[3].Image);
        await Task.Delay(700);
        var w = new DesktopLyrics(media, s, new ColorFade(MediaSource.Now, media.Art!.Colors));
        w.SetLyrics(await Views.Words(DemoMedia.Lyrics, IconStyle.Mixed));
        media.At(8.4);
        w.Open();
        await Task.Delay(400);
        nint h = new WindowInteropHelper(w).Handle;
        Native.RECT Where() { GetWindowRect(h, out var r); return r; }
        async Task<bool> Until(Func<bool> f, double seconds = 4) { for (int i = 0; i < seconds * 50 && !f(); i++) await Task.Delay(20); return f(); }

        long style = GetStyle(h, -20);
        check("transparent for the mouse, on top, never focused, not in Alt+Tab", (style & 0x20) != 0 && (style & 0x80000) != 0 && (style & 0x08000000) != 0 && (style & 0x8) != 0 && (style & 0x80) != 0 && !w.IsActive, $"{style:X}");

        // A coloured picture behind it shows whether half-transparent parts really are
        void Shot(string name)
        {
            if (dir is null) return;
            var b = new RenderTargetBitmap((int)(w.Root.ActualWidth), (int)(w.Root.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            var v = new DrawingVisual();
            using (var dc = v.RenderOpen()) for (int i = 0; i < 12; i++) dc.DrawRectangle(i % 2 == 0 ? Brushes.White : Brushes.SteelBlue, null, new Rect(i * w.Root.ActualWidth / 12, 0, w.Root.ActualWidth / 12 + 1, w.Root.ActualHeight));
            b.Render(v);
            b.Render(w.Root);
            var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(b));
            using var f = File.Create(Path.Combine(dir, name + ".png")); enc.Save(f);
        }

        int bad = 0, places = 0, scenes = 0;
        foreach (var display in new[] { Laptop, Tall })
        {
            s.DesktopDisplay = display.Key;
            foreach (double size in new[] { 0.5, 1.0, 1.8 })
                foreach (var look in Enum.GetValues<LyricsStyle>())
                {
                    (s.Style, s.DesktopSize) = (look, size);
                    s.Update();
                    media.At(8.3);
                    await Task.Delay(60);
                    foreach (double t in new[] { 8.4, 9.6, 13.0, 17.9, 30.0 })
                    {
                        media.At(t); w.Step();
                        await Task.Delay(30);
                        if (w.Scene is null) continue;
                        scenes++;
                        foreach (var x in w.Scene.Shown.Where(x => x.Opacity > 0.3))
                        {
                            places++;
                            var on = Rect.Inflate(new Rect(0, 0, w.Root.ActualWidth, w.Root.ActualHeight), 3, 3);
                            // Older messages leave at the top, like in every conversation.
                            if (x.Where.Left < on.Left || x.Where.Right > on.Right || x.Where.Bottom > on.Bottom || look != LyricsStyle.Chat && x.Where.Top < on.Top) { bad++; if (bad < 6) Console.WriteLine($"       {display.Name} {look} x{size} at {t}: {x.Where} in {on}"); }
                        }
                    }
                    var r = Where();
                    if (r.Left < display.X || r.Top < display.Y || r.Right > display.X + display.Width || r.Bottom > display.Y + display.Height) bad++;
                    if (size == 1.0) Shot($"desktop-{look}-{display.Name}");
                }
        }
        check("every style, size and display: all words inside the window, the window on the display", bad == 0 && places > 100, $"{scenes} scenes, {places} places, {bad} bad");

        (s.DesktopDisplay, s.Style, s.DesktopSize, s.DesktopAcross, s.DesktopDown) = (null, LyricsStyle.Focus, 1, 0, 0); s.Update();
        var topLeft = Where();
        (s.DesktopAcross, s.DesktopDown, s.DesktopOpacity) = (1, 1, 0.4); s.Update();
        var end = Where();
        check("position and opacity apply at once", topLeft.Left < Laptop.X + 60 && topLeft.Top < Laptop.Y + 60 && end.Right > Laptop.X + Laptop.Width - 60 && end.Bottom > Laptop.Y + Laptop.Height - 60 && Math.Abs(w.Root.Opacity - 0.4) < 0.001, "");

        await Task.Delay(2600);
        media.At(8.4);
        await Until(() => w.Scene is not null);
        media.PlayPause();
        check("paused: fades away and stops drawing", await Until(() => w.Scene is null && !w.Drawing && !w.Watching), "");
        media.PlayPause();
        media.At(8.4);
        check("play: it comes back", await Until(() => w.Scene is not null && w.Drawing, 6), "");
        media.At(23.5);
        check("a long gap: stops drawing and only watches for the next line", await Until(() => !w.Drawing && w.Watching, 3), "");
        media.At(28.2);
        check("the next line wakes it", await Until(() => w.Drawing && w.Scene is not null, 1), "");
        w.Covered = ["laptop"];
        check("the full-screen view on the same display: steps aside", await Until(() => w.Scene is null && !w.Drawing), "");
        w.Covered = ["tall"]; media.At(28.4);
        check("on another display: stays", await Until(() => w.Scene is not null), "");
        s.DesktopDisplay = "tall"; s.Update(); await Task.Delay(100);
        bool there = w.OnDisplay == Tall; Display.Pretend = [Laptop]; w.Place(true); await Task.Delay(100);
        check("its display unplugged: moves to the main one", there && w.OnDisplay == Laptop && Where().Left >= Laptop.X, "");
        check("never took the focus", !w.IsActive, "");
        w.Close();
    }
}
