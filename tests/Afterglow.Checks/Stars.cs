using System.Windows;
using Afterglow.Core;
using Afterglow.Services;
using Afterglow.Views;

static class Stars
{
    public static void Logic(Action<string, bool, string> check)
    {
        var random = new Random(5);
        string[] pool = ["I", "a", "love", "you", "forever", "running", "through", "midnight", "electricity", "oh", "extraordinary", "we", "dance", "shine", "never", "heartbreaking"];
        string Song(int lines, double step, Func<string> word, int per = 6) => string.Join("\n", Enumerable.Range(0, lines).Select(i => $"[{(int)(i * step) / 60:00}:{i * step % 60:00.00}]" + string.Join(" ", Enumerable.Range(0, per).Select(_ => word()))));
        var songs = new (string Name, string Lrc)[]
        {
            ("the demo", DemoMedia.Lyrics),
            ("a very fast song", Song(80, 1.1, () => pool[random.Next(pool.Length)], 9)),
            ("very long words", Song(30, 3, () => new[] { "supercalifragilistic", "incomprehensibilities", "unbelievably", "so" }[random.Next(4)], 3)),
        };
        foreach (var (name, lrc) in songs)
            foreach (var (w, h) in new[] { (1280.0, 800.0), (1366.0, 768.0), (3440.0, 1440.0), (1080.0, 1920.0), (1024.0, 600.0) })
            {
                double u = Math.Max(0.4, Math.Min(h / 1080, w / 1700));
                var area = new Rect(w * 0.03, h * 0.04, w * 0.94, h * 0.92);
                Rect[] taken = [new(w / 2 - 330 * u, 0, 660 * u, 260 * u), new(0, h / 2 - 170, 130, 340), new(w / 2 - 260, h - 110, 520, 110)];
                var plan = new StarPlan(LyricsTimeline.FromLrc(lrc, 400)!, area, taken, 120 * u, s => 0.34 + s.Length * 0.58);
                int overlaps = 0, outside = 0, kept = 0, early = 0;
                double far = 0, total = 0;
                for (int i = 0; i < plan.Count; i++)
                {
                    var s = plan.At(i);
                    if (!area.Contains(s.Big) || taken.Any(t => t.IntersectsWith(s.Big))) outside++;
                    int seen = 1;
                    for (int j = Math.Max(plan.SectionOf(i).From, i - StarPlan.Keep + 1); j < i; j++)
                    {
                        var o = plan.At(j);
                        if (o.FadesAt <= i) { early++; continue; }
                        seen++;
                        if (s.Big.IntersectsWith(i - j <= 3 ? o.Big : o.Little)) overlaps++;
                        for (int k = j + 1; k < i; k++) if (plan.At(k).FadesAt > i && plan.At(k).Little.IntersectsWith(o.Little)) overlaps++;
                    }
                    if (i - plan.SectionOf(i).From >= StarPlan.Keep && seen >= 8) kept++;
                    if (!s.First) { double d = (s.At - plan.At(i - 1).At).Length / Math.Sqrt(w * w + h * h); total += d; far = Math.Max(far, d); }
                }
                int full = Enumerable.Range(0, plan.Count).Count(i => i - plan.SectionOf(i).From >= StarPlan.Keep);
                check($"stars: {name}, {w}x{h}: nothing overlaps or leaves the screen", overlaps == 0 && outside == 0 && kept >= full * 0.85 && total / plan.Count < 0.3, $"{plan.Count} words, 8 or more kept {kept}/{full}, average step {total / plan.Count:P0} of the screen, longest {far:P0}, {early} faded early");
            }
    }

    /// <summary>Steps through songs on the real window and looks at where every word really is.</summary>
    public static async Task WindowAsync(Action<string, bool, string> check)
    {
        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LyricsWindow.Quiet = true;
        var random = new Random(3);
        string[] pool = ["I", "love", "forever", "running", "midnight", "electricity", "oh", "we", "supercalifragilistic", "dance"];
        string fast = string.Join("\n", Enumerable.Range(0, 24).Select(i => $"[{(int)(i * 1.0) / 60:00}:{i * 1.0 % 60:00.00}]" + string.Join(" ", Enumerable.Range(0, 8).Select(_ => pool[random.Next(pool.Length)]))));
        foreach (var (w, h, scale) in new[] { (1920, 1200, 1.5), (1366, 768, 1.0), (1080, 1920, 1.0) })
        {
            var settings = new Settings { InMemoryOnly = true, Style = LyricsStyle.Constellation };
            var media = new DemoMedia();
            await media.StartAsync();
            media.PlayPause();
            var win = new LyricsWindow(media, settings, new ColorFade(MediaSource.Now, ColorPair.Default), () => { });
            win.OpenOn(new Display("fake", "", -20000, -20000, w, h, scale, true));
            var book = await Views.Words(fast);
            win.SetLyrics(book, LyricsState.Found);
            await Task.Delay(700);
            win.AskLyrics();
            for (int i = 0; i < 200 && (win.Shift < 1 || win.Drawing); i++) await Task.Delay(20);
            var root = (FrameworkElement)win.Content;
            Rect Area(string name) { var e = (FrameworkElement)win.FindName(name); return e.TransformToAncestor(root).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight)); }
            Rect[] keep = [Area("ClockPanel"), .. Extra.Select(Area)];
            var screen = new Rect(0, 0, root.ActualWidth, root.ActualHeight);
            int overlaps = 0, outside = 0, most = 0, steps = 0;
            string bad = "";
            for (double t = 0.2; t < 25; t += 0.04)
            {
                media.Seek(t);
                win.Redraw();
                if (win.Stars is null) continue;
                steps++;
                var shown = win.Stars.Shown.ToList();
                most = Math.Max(most, shown.Count);
                foreach (var a in shown)
                {
                    if (!screen.Contains(a.Where) || keep.Any(k => k.IntersectsWith(a.Where))) { outside++; bad = $"word {a.Index} at {t:0.00} s"; }
                    foreach (var b in shown) if (b.Index > a.Index && a.Where.IntersectsWith(b.Where) && Math.Min(a.Opacity, b.Opacity) > 0.12) { overlaps++; bad = $"words {a.Index} and {b.Index} at {t:0.00} s"; }
                }
            }
            check($"stars on the window, {w}x{h}: a fast song never overlaps, whatever the moment", overlaps == 0 && outside == 0 && steps > 550 && most >= 9, $"{steps} moments, up to {most} words, {overlaps} overlaps, {outside} outside {bad}");
            win.Close();
        }
    }
    static readonly string[] Extra = ["Controls", "Side"];

    /// <summary>The Focus style with awkward words on awkward screens, over covers of every kind.</summary>
    public static async Task ScreensAsync(Action<string, bool, string> check, string? dir)
    {
        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LyricsWindow.Quiet = true;
        const string song = "[00:01.00]Supercalifragilisticexpialidocious electroencephalographically\n[00:04.00]Donaudampfschifffahrtsgesellschaftskapitaensmuetzenabzeichen\n[00:07.00]I a o we\n[00:08.00]\u0645\u0631\u062D\u0628\u0627 \u0628\u0643 \u4F60\u597D \u4E16\u754C\n[00:10.00]running running running running running running running running\n[00:11.00]";
        int n = 0;
        foreach (var (w, h, scale) in new[] { (1920, 1200, 1.5), (1366, 768, 1.0), (1024, 600, 1.0), (1080, 1920, 1.0), (3440, 1440, 1.0) })
        {
            var settings = new Settings { InMemoryOnly = true };
            var media = new SideControls.Script(true);
            await media.StartAsync();
            var cover = SideControls.Covers[n % SideControls.Covers.Length];
            media.Paint(cover.Image);
            media.PlayPause();
            var colors = new ColorFade(MediaSource.Now, media.Art!.Colors);
            var win = new LyricsWindow(media, settings, colors, () => { });
            win.OpenOn(new Display("fake", "", -20000, -20000, w, h, scale, true));
            win.SetLyrics(await Views.Words(song), LyricsState.Found);
            await Task.Delay(700);
            win.AskLyrics();
            for (int i = 0; i < 250 && (win.Shift < 1 || win.Drawing); i++) await Task.Delay(20);
            var root = (FrameworkElement)win.Content;
            var stage = (System.Windows.Controls.Canvas)win.FindName("Stage");
            var clock = (FrameworkElement)win.FindName("ClockPanel");
            var side = (FrameworkElement)win.FindName("Side");
            Rect Box(FrameworkElement e) => e.TransformToAncestor(root).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight));
            Rect screen = new(0, 0, root.ActualWidth, root.ActualHeight), top = Box(clock), left = Box(side);
            int bad = 0, seen = 0;
            string where = "";
            for (double t = 1; t < 12; t += 0.1)
            {
                media.At(t); win.Redraw();
                var words = stage.Children.OfType<System.Windows.Controls.Canvas>().LastOrDefault()?.Children.OfType<WordVisual>().Where(x => x.Opacity > 0.99).ToList() ?? [];
                foreach (var v in words)
                {
                    // Where the word is laid out, before its entrance animation.
                    var box = new Rect(System.Windows.Controls.Canvas.GetLeft(v), System.Windows.Controls.Canvas.GetTop(v), v.Width, v.Height);
                    seen++;
                    if (!screen.Contains(box) || box.IntersectsWith(top) || box.IntersectsWith(left)) { bad++; where = $"{box} at {t:0.0}"; }
                }
            }
            check($"focus, {w}x{h}: long and foreign words stay clear of the edges, clock and controls", bad == 0 && seen > 60, $"{seen} places, {bad} bad {where}");
            if (dir is not null)
            {
                media.At(6.8); win.Redraw(true); await Task.Delay(400);
                Views.Save(root, System.IO.Path.Combine(dir, $"screen-{w}-{cover.Name}.png"), w > 3000 ? 0.3 : 0.6);
            }
            win.Close();
            n++;
        }
    }
}
