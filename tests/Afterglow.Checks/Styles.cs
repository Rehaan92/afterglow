using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Afterglow.Core;
using Afterglow.Services;
using Afterglow.Views;

/// <summary>The lyrics styles on the real window: awkward songs, screens and covers, stepped through moment by moment.</summary>
static class Styles
{
    // Original test text, written for this app.
    public static readonly (string Name, string Lrc)[] Songs =
    [
        ("demo", DemoMedia.Lyrics),
        ("fast", string.Join("\n", Enumerable.Range(0, 20).Select(i => $"[00:{1 + i:00}.00]" + new[] { "tick tock never gonna stop the clock again", "run it up and spin it round and send it out", "I got the beat in my feet on a busy street", "one two buckle up and three four hit the floor" }[i % 4]))),
        ("long", "[00:01.00]Supercalifragilisticexpialidocious electroencephalographically\n[00:04.00]Donaudampfschifffahrtsgesellschaftskapitaensmuetzenabzeichen\n[00:07.00]I a o we\n[00:09.00]incomprehensibilities unbelievably so\n[00:13.00]"),
        ("foreign", "[00:01.00]\u0645\u0631\u062D\u0628\u0627 \u0628\u0643 \u0645\u0631\u062D\u0628\u0627\n[00:04.00]\u4F60\u597D\u4E16\u754C\u4F60\u597D \u4E16\u754C\n[00:07.00]\u041F\u0440\u0438\u0432\u0435\u0442 \u043C\u0438\u0440 \u00E9t\u00E9 \u00FCber\n[00:11.00]"),
        ("words", "[00:01.00]<00:01.00>Every <00:01.10>little <00:01.20>word <00:01.30>has <00:01.40>its <00:01.50>own <00:02.60>time\n[00:05.00]<00:05.00>slow <00:06.50>and <00:08.00>steady\n[00:10.00]"),
    ];

    /// <summary>A window far off screen, paused on its lyrics page.</summary>
    public sealed class Rig
    {
        public required LyricsWindow Window;
        public required SideControls.Script Media;
        public required Settings Settings;
        public FrameworkElement Root => (FrameworkElement)Window.Content;
        public Rect Area(string name) { var e = (FrameworkElement)Window.FindName(name); return e.TransformToAncestor(Root).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight)); }
        public void At(double t) { Media.At(t); Window.Redraw(); }
        public async Task Song(string lrc) { Window.SetLyrics(await Views.Words(lrc), LyricsState.Found); Window.AskLyrics(); }
        public async Task Shot(string dir, string name, double scale = 0.5) { Console.WriteLine($"       {name}: {Window.Scene?.GetType().Name} {string.Join(" ", Window.Scene?.Shown.Select(s => $"{s.Index}@{s.Where.Y:0}/{s.Opacity:0.0}") ?? [])} shift {Window.Shift}"); await Task.Delay(350); Window.Redraw(); await Task.Delay(50); Views.Save(Root, Path.Combine(dir, name + ".png"), scale); }
    }

    public static async Task<Rig> Open(Settings settings, int w, int h, double scale, int cover = 0)
    {
        if (Application.Current is null) _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LyricsWindow.Quiet = true;
        settings.InMemoryOnly = true;
        var media = new SideControls.Script(true);
        await media.StartAsync();
        media.Paint(SideControls.Covers[cover % SideControls.Covers.Length].Image);
        media.PlayPause();
        var win = new LyricsWindow(media, settings, new ColorFade(MediaSource.Now, media.Art!.Colors), () => { });
        win.OpenOn(new Display("fake", "", -20000, -20000, w, h, scale, true));
        var rig = new Rig { Window = win, Media = media, Settings = settings };
        await rig.Song(DemoMedia.Lyrics);
        for (int i = 0; i < 300 && (win.Shift < 1 || win.Drawing); i++) await Task.Delay(20);
        return rig;
    }

    /// <summary>Share of the middle of the window that is as bright as a lit word.</summary>
    public static double Bright(FrameworkElement root)
    {
        const double k = 0.2;
        var b = new RenderTargetBitmap((int)(root.ActualWidth * k), (int)(root.ActualHeight * k), 96 * k, 96 * k, PixelFormats.Pbgra32);
        b.Render(root);
        var px = new byte[b.PixelWidth * b.PixelHeight * 4];
        b.CopyPixels(px, b.PixelWidth * 4, 0);
        int bright = 0, all = 0;
        for (int y = b.PixelHeight * 2 / 5; y < b.PixelHeight * 4 / 5; y++)
            for (int x = b.PixelWidth / 6; x < b.PixelWidth * 5 / 6; x++, all++)
                if (Math.Max(px[(y * b.PixelWidth + x) * 4], px[(y * b.PixelWidth + x) * 4 + 2]) > 150) bright++;
        return (double)bright / all;
    }

    public static readonly (int W, int H, double Scale)[] Screens = [(1920, 1200, 1.5), (1366, 768, 1.0), (1080, 1920, 1.0), (3440, 1440, 1.0)];

    /// <param name="only">One of the screens, so that they can be tested side by side.</param>
    public static async Task FisheyeAsync(Action<string, bool, string> check, string? dir, int? only)
    {
        for (int n = 0; n < Screens.Length; n++)
        {
            if (only is not null && only != n) continue;
            var (w, h, scale) = Screens[n];
            var rig = await Open(new Settings { Style = LyricsStyle.Fisheye }, w, h, scale, n);
            Rect screen = new(0, 0, rig.Root.ActualWidth, rig.Root.ActualHeight), clock = rig.Area("ClockPanel"), side = rig.Area("Side");
            int bad = 0, seen = 0, most = 0;
            string where = "";
            foreach (var (name, lrc) in Songs)
            {
                await rig.Song(lrc);
                for (double t = 0.95; t < 21; t += 0.07)
                {
                    rig.At(t);
                    if (rig.Window.Scene is not FisheyeScene f) continue;
                    var shown = f.Shown.ToList();
                    most = Math.Max(most, shown.Count);
                    foreach (var (i, r, _) in shown)
                    {
                        seen++;
                        if (!screen.Contains(r) || r.IntersectsWith(clock) || r.IntersectsWith(side)) { bad++; where = $"{name}: turn {i} at {t:0.00} s, {r}"; }
                    }
                }
                if (dir is not null && (n == 0 || name == "long"))
                {
                    rig.At(name == "long" ? 2.6 : name == "demo" ? 9.6 : 5.3);
                    await rig.Shot(dir, $"fisheye-{w}-{name}", w > 3000 ? 0.3 : 0.5);
                }
            }
            await rig.Song(DemoMedia.Lyrics);
            int blank = 0, pictures = 0;
            for (double t = 3.3; t < 19; t += 0.41, pictures++) { rig.At(t); if (pictures % 4 == 0) await Task.Delay(30); if (Bright(rig.Root) < 0.02) { blank++; where = $"blank at {t:0.00}"; } }
            check($"fisheye, {w}x{h}: the words are really drawn", blank == 0, $"{pictures} pictures, {blank} blank {where}");
            if (dir is not null && n == 0)
            {
                var plan = new WheelPlan(await Views.Words());
                for (int k = 0; k < 6; k++) { rig.At(plan[9].Start - LyricsStage.Lead + 0.01 + k * 0.025); Views.Save(rig.Root, Path.Combine(dir, $"fisheye-roll-{k}.png"), 0.35); }
            }
            check($"fisheye, {w}x{h}: every word stays on the screen and off the clock and controls", bad == 0 && seen > 1000 && most >= 3, $"{seen} places, {bad} bad {where}");
            rig.Window.Close();
        }
    }

    public static void Logic(Action<string, bool, string> check)
    {
        foreach (var (name, lrc) in Songs)
        {
            var song = LyricsTimeline.FromLrc(lrc, 60)!;
            var plan = new WheelPlan(song);
            var turns = Enumerable.Range(0, plan.Count).Select(i => plan[i]).ToList();
            string Squash(IEnumerable<string> s) => string.Concat(s).Replace(" ", "");
            bool all = Squash(turns.Select(t => t.Text)) == Squash(song.Lines.SelectMany(l => l.Words).Select(x => x.Text));
            double shortest = turns.Zip(turns.Skip(1)).Min(z => z.Second.Start - z.First.Start);
            check($"fisheye turns of the {name} song: every word once, none too quick to read", all && shortest >= 0.12 && turns.All(t => t.Text.Length <= 15 || !t.Text.Contains(' ')), $"{turns.Count} turns, shortest {shortest:0.00} s");
        }
    }
}
