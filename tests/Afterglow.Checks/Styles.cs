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
        public async Task Song(string lrc) { Window.SetLyrics(await Views.Words(lrc, Settings.Icons), LyricsState.Found); Window.AskLyrics(); }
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
        await Task.Delay(600);           // a pause counts after half a second, and then turns to the cover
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

    /// <summary>Other alphabets in every style. The lines are made up: the sea is blue, the night is long, my heart is here.</summary>
    public static async Task ScriptsAsync(Action<string, bool, string> check, string? dir, string only = "")
    {
        var rig = await Open(new Settings { Icons = IconStyle.Mixed }, 1920, 1080, 1, 3);
        var screen = new Rect(-2, -2, rig.Root.ActualWidth + 4, rig.Root.ActualHeight + 4);
        var songs = new (string Name, string[] Lines)[]
        {
            ("hindi", ["समुद्र बहुत नीला है", "रात लंबी है और मेरा दिल यहाँ है"]), ("punjabi", ["ਸਮੁੰਦਰ ਬਹੁਤ ਨੀਲਾ ਹੈ", "ਰਾਤ ਲੰਬੀ ਹੈ ਤੇ ਮੇਰਾ ਦਿਲ ਇੱਥੇ ਹੈ"]), ("tamil", ["கடல் நீலமாக இருக்கிறது", "இரவு நீளமானது என் இதயம் இங்கே"]),
            ("japanese", ["海はとても青いです", "夜は長くて心はここにある"]), ("korean", ["바다는 아주 파랗고", "밤은 길고 내 마음은 여기에"]), ("arabic", ["البحر أزرق جدا", "الليل طويل وقلبي هنا"]), ("russian", ["море очень синее", "ночь длинна и сердце здесь"]),
        };
        foreach (var style in Enum.GetValues<LyricsStyle>().Where(x => only == "" || x.ToString() == only))
        {
            int bad = 0, places = 0;
            foreach (var (name, lines) in songs)
            {
                rig.Settings.Style = style;
                await rig.Song($"[00:01.00]{lines[0]}\n[00:05.00]{lines[1]}\n[00:12.00]");
                rig.Settings.Update();
                foreach (double t in new[] { 2.6, 7.4 })
                {
                    rig.At(t); await Task.Delay(60); rig.At(t + 0.05);
                    if (rig.Window.Scene is PosterScene poster)
                    {
                        var inks = poster.Inks.ToList();
                        for (int a = 0; a < inks.Count; a++) for (int b = 0; b < a; b++) if (Rect.Intersect(inks[a], inks[b]) is { IsEmpty: false, Width: > 1, Height: > 1 } both && both.Height > 0.05 * inks[a].Height) { bad++; Console.WriteLine($"       {name}: two words overlap by {both.Height:0}"); }
                    }
                    foreach (var (_, where, opacity) in rig.Window.Scene?.Shown ?? [])
                        if (opacity >= 0.3) { places++; if (style == LyricsStyle.Chat ? where.Left < screen.Left || where.Right > screen.Right : !screen.Contains(where)) bad++; }
                }
                if (dir is not null) { await Task.Delay(450); rig.Window.Redraw(); Views.Save(rig.Root, Path.Combine(dir, $"script-{style}-{name}.png"), 0.25); }
            }
            check($"seven alphabets, {style}: everything stays on the screen", bad == 0 && places >= 14, $"{places} places, {bad} bad");
        }
        rig.Window.Close();
    }

    public static async Task FontsAsync(Action<string, bool, string> check, string? dir, string only = "")
    {
        var rig = await Open(new Settings { Icons = IconStyle.Mixed }, 1920, 1200, 1.5, 3);
        var songs = new[] { (Songs[1].Lrc, new[] { 2.1, 5.3, 9.7 }), (Songs[2].Lrc, new[] { 1.8, 3.4, 5.5, 10.2 }) };
        var screen = new Rect(-2, -2, rig.Root.ActualWidth + 4, rig.Root.ActualHeight + 4);
        foreach (var style in Enum.GetValues<LyricsStyle>().Where(x => only == "" || only.Split(',').Contains(x.ToString())))
        {
            int bad = 0, places = 0;
            foreach (var face in TextFace.All)
                foreach (double size in new[] { 0.6, 1.4 })
                {
                    (rig.Settings.Style, rig.Settings.Font, rig.Settings.TextSize) = (style, face.Name, size);
                    foreach (var (lrc, times) in songs)
                    {
                        await rig.Song(lrc);
                        rig.Settings.Update();
                        foreach (double t in times)
                        {
                            rig.At(t);
                            foreach (var (_, where, opacity) in rig.Window.Scene?.Shown ?? [])
                            {
                                if (opacity < 0.3) continue;
                                places++;
                                if (style == LyricsStyle.Chat ? where.Left < screen.Left || where.Right > screen.Right : !screen.Contains(where)) { bad++; if (bad < 4) Console.WriteLine($"       {face.Name} x{size} at {t}: {where}"); }
                            }
                        }
                        await Task.Delay(5);
                    }
                    if (dir is not null && size == 1.4 && style is LyricsStyle.Focus or LyricsStyle.Fisheye && dir is not null)
                    {
                        (rig.Settings.TextSize, _) = (1.0, 0);
                        await rig.Song(DemoMedia.Lyrics); rig.Settings.Update(); rig.At(17.9); await Task.Delay(420); rig.Window.Redraw();
                        Views.Save(rig.Root, Path.Combine(dir, $"font-{style}-{face.Name}.png"), 0.25);
                    }
                }
            check($"six fonts, small and large, {style}: everything stays on the screen", bad == 0 && places > 60, $"{places} places, {bad} bad");
        }
        rig.Window.Close();
    }

    public static async Task PosterAsync(Action<string, bool, string> check, string? dir)
    {
        // The plan
        var plan = new PosterPlan(LyricsTimeline.FromLrc("[00:01.00]I will carry you home, my love\n[00:04.00]Stay\n[00:06.00]and it is my heart\n[00:09.00]one two three four five six seven eight nine ten eleven twelve\n[00:20.00]")!);
        var first = plan[0].Pieces;
        check("poster: important words large, small words small, in 2 or 3 rows", first.First(p => p.Text == "I").Weight < 0.6 && first.First(p => p.Text == "MY").Weight < 0.6 && first.First(p => p.Text == "CARRY").Weight >= 1 && first.Max(p => p.Row) is 1 or 2 && first.All(p => p.Text == p.Text.ToUpperInvariant() && !p.Text.Contains(',')), string.Join(" ", first.Select(p => $"{p.Text}/{p.Weight}/{p.Row}")));
        check("a long line becomes two blocks, one word stays one row", plan.Count == 5 && plan[1].Pieces.Count == 1 && plan[3].Pieces.Count is 5 or 6 or 7, $"{plan.Count}");
        check("the block goes when the next line starts", plan[0].End == plan[1].Start && plan.Find(plan[1].Start) == 1 && plan.Find(plan[1].End - 0.01) == 1, "");

        int places = 0, bad = 0, over = 0, late = 0; bool left = true, steady = true;
        foreach (var (w, h, scale) in Screens)
        {
            var rig = await Open(new Settings { Style = LyricsStyle.Poster, Icons = IconStyle.Mixed }, w, h, scale, 2);
            var screen = new Rect(-2, -2, rig.Root.ActualWidth + 4, rig.Root.ActualHeight + 4);
            var clock = rig.Area("ClockPanel");
            foreach (double size in new[] { 0.6, 1, 1.4 })
                foreach (var (name, lrc) in Songs)
                {
                    rig.Settings.TextSize = size; rig.Settings.Update();
                    await rig.Song(lrc);
                    double end = name == "demo" ? 24 : 12;
                    for (double t = 0.9; t < end; t += 0.37)
                    {
                        rig.At(t);
                        if (rig.Window.Scene is not PosterScene scene) continue;
                        var shown = scene.Shown.Where(x => x.Opacity > 0).ToList();
                        foreach (var x in shown)
                        {
                            places++;
                            if (!screen.Contains(x.Where) || x.Where.IntersectsWith(clock)) { if (bad++ < 3) Console.WriteLine($"       {w}x{h} {name} x{size} at {t:0.0}: {x.Where}"); }
                        }
                        var inks = scene.Inks.ToList();
                        for (int a = 0; a < inks.Count; a++) for (int b = a + 1; b < inks.Count; b++) { var i = Rect.Intersect(inks[a], inks[b]); if (!i.IsEmpty && i.Width * i.Height > 0.03 * Math.Min(inks[a].Width * inks[a].Height, inks[b].Width * inks[b].Height)) { if (over++ < 3) Console.WriteLine($"       {name} at {t:0.0}: {inks[a]} and {inks[b]}"); } }
                        if (w > h && shown.Count > 0) left &= shown.Average(x => x.Where.X + x.Where.Width / 2) < rig.Root.ActualWidth * 0.5;
                    }
                    await Task.Delay(1);
                }
            rig.Settings.TextSize = 1; rig.Settings.Update();
            await rig.Song(DemoMedia.Lyrics);
            var demo = new PosterPlan(await Views.Words(DemoMedia.Lyrics, IconStyle.Mixed));
            for (int b = 0; b < 4; b++)
                for (int i = 0; i < demo[b].Pieces.Count; i++)
                {
                    double next = i + 1 < demo[b].Pieces.Count ? demo[b].Pieces[i + 1].Start : demo[b].End;
                    rig.At((demo[b].Pieces[i].Start + next) / 2 - LyricsStage.Lead);
                    if (rig.Window.Scene!.Shown.Count(x => x.Opacity > 0) != i + 1) late++;
                }
            if (dir is not null)
            {
                int n = 0;
                foreach (double t in new[] { 8.32, 11.0, 18.4, 21.5 }) { rig.At(t); await rig.Shot(dir, $"poster-{w}-{n++}"); }
            }
            if (w == 1920)
            {
                // The glitch: the same picture for the same moment, another one a moment later, and then it stops
                rig.Window.Redraw(true); var c = Color.FromRgb(180, 170, 255);
                var word = new PosterWord("GLITCH", 200, TextFace.All[1], null, 5) { Strong = true };
                byte[] Look(double age, string? file = null)
                {
                    word.Show(age, c, true); word.PutAt(100, 260, (0.70, 0)); word.Measure(new Size(900, 400)); word.Arrange(new Rect(80, 40, word.Width, word.Height));
                    var b = new RenderTargetBitmap(900, 380, 96, 96, PixelFormats.Pbgra32); b.Render(word);
                    if (file is not null && dir is not null) { var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(b)); using var f = File.Create(Path.Combine(dir, file)); e.Save(f); }
                    var px = new byte[900 * 380 * 4]; b.CopyPixels(px, 3600, 0); return px;
                }
                byte[] a1 = Look(0.02, "glitch-0.png"), b1 = Look(0.09, "glitch-1.png"), c1 = Look(0.16, "glitch-2.png"), a2 = Look(0.02), d1 = Look(0.3, "glitch-3.png"), d2 = Look(2);
                steady = a1.SequenceEqual(a2) && !a1.SequenceEqual(b1) && !b1.SequenceEqual(c1) && !c1.SequenceEqual(d1) && d1.SequenceEqual(d2);
            }
            rig.Window.Close();
        }
        check("poster: four screens, five songs, three sizes: inside the screen and clear of the clock", bad == 0 && places > 3000, $"{places} places, {bad} bad");
        check("no two words lie on each other", over == 0, $"{over}");
        check("it is on the left of a wide screen", left, "");
        check("the words come one by one", late == 0, "");
        check("the glitch is quick, and the same whenever the same moment is shown", steady, "");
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

    const string Journey = "[00:03.00]Driving down the highway with the windows open wide\n[00:06.00]Nothing in the mirror but the morning and the tide\n[00:09.00]Say my name\n[00:11.00]I was only seventeen when Paris felt like home\n[00:14.00]Every street was singing in a language of its own\n[00:17.00]Oh\n[00:18.00]And the river kept on rolling and the river kept on calling and the river never told us why the morning came so slowly to the shore\n[00:22.00]Take me home\n[00:24.00]\n[00:36.00]Under every satellite the city learns to glow\n[00:40.00]";

    public static async Task ChatAsync(Action<string, bool, string> check, string? dir, int? only)
    {
        for (int n = 0; n < Screens.Length; n++)
        {
            if (only is not null && only != n) continue;
            var (w, h, scale) = Screens[n];
            var rig = await Open(new Settings { Style = LyricsStyle.Chat }, w, h, scale, n);
            Rect screen = new(0, 0, rig.Root.ActualWidth, rig.Root.ActualHeight), clock = rig.Area("ClockPanel"), side = rig.Area("Side"), bar = rig.Area("Controls");
            int bad = 0, seen = 0, overlaps = 0, most = 0;
            string where = "";
            foreach (var (name, lrc) in Songs.Append(("journey", Journey)))
            {
                await rig.Song(lrc);
                for (double t = 0; t < 40; t += t < 23 ? 0.08 : 0.3)
                {
                    rig.At(t);
                    if (rig.Window.Scene is not ChatScene f) continue;
                    var shown = f.Shown.Where(s => s.Opacity > 0.05).OrderBy(s => s.Index).ToList();
                    most = Math.Max(most, shown.Count);
                    foreach (var (i, r, _) in shown)
                    {
                        seen++;
                        if (!screen.Contains(r) || r.IntersectsWith(clock) || r.IntersectsWith(side) || r.IntersectsWith(bar)) { bad++; where = $"{name}: bubble {i} at {t:0.00} s, {r}"; }
                    }
                    for (int k = 1; k < shown.Count; k++) if (shown[k - 1].Where.Bottom > shown[k].Where.Top + 0.5 && Math.Min(shown[k].Opacity, shown[k - 1].Opacity) > 0.7) { overlaps++; where = $"{name}: {shown[k].Index} over {shown[k - 1].Index} at {t:0.00}"; }
                }
                if (dir is null) continue;
                foreach (var (song, at) in new[] { ("demo", 1.6), ("demo", 9.6), ("demo", 25.0), ("journey", 6.8), ("journey", 12.6), ("journey", 21.0), ("journey", 30.0), ("foreign", 5.6), ("fast", 7.4), ("long", 5.6) })
                    if (song == name && (n == 0 || name == "journey")) { rig.At(at); await rig.Shot(dir, $"chat-{w}-{name}-{at:0}", w > 3000 ? 0.3 : 0.5); }
            }
            check($"chat, {w}x{h}: bubbles stay clear of the edges, the clock and the controls", bad == 0 && seen > 1500, $"{seen} places, {bad} bad {where}");
            check($"chat, {w}x{h}: bubbles never cover each other, about three at a time", overlaps == 0 && most is 3 or 4, $"up to {most}, {overlaps} overlaps {where}");
            rig.Window.Close();
        }
    }

    public static async Task IconsAsync(Action<string, bool, string> check, string? dir)
    {
        var book = await EmojiArt.LoadBook();
        List<string> Icons(IconStyle style, EmojiLevel level = EmojiLevel.Maximum) => LyricsTimeline.FromLrc(DemoMedia.Lyrics + "\n[00:41.00]My dinosaur has beautiful eyes", 60, book, level, style)!.Lines.SelectMany(l => l.Words).Select(x => x.Icon).OfType<string>().ToList();
        var (emoji, matching, mixed) = (Icons(IconStyle.Emoji), Icons(IconStyle.Matching), Icons(IconStyle.Mixed));
        check("icon styles: only emojis, only icons, or both", emoji.Count > 10 && emoji.All(i => i[0] != '#') && matching.Count > 8 && matching.All(i => i[0] == '#' && IconShapes.Has(i[1..])) && mixed.Any(i => i[0] == '#') && mixed.Any(i => i[0] != '#') && mixed.Count == emoji.Count, $"{emoji.Count} emojis; {string.Join(" ", matching)}");
        check("icon styles: off means off, and some means fewer", Icons(IconStyle.Mixed, EmojiLevel.Off).Count == 0 && Icons(IconStyle.Matching, EmojiLevel.Some).Count is > 1 and < 9, "");
        if (dir is not null)
            foreach (var style in new[] { LyricsStyle.Focus, LyricsStyle.Fisheye, LyricsStyle.Constellation, LyricsStyle.Chat })
            {
                var rig = await Open(new Settings { Style = style, Icons = IconStyle.Matching }, 1920, 1200, 1.5, 3);
                rig.At(17.9);
                await rig.Shot(dir, $"icons-{style}");
                rig.Window.Close();
            }
        var names = IconShapes.Names.ToList();
        var v = new DrawingVisual();
        const int columns = 12, cell = 96;
        int off = 0;
        using (var dc = v.RenderOpen())
        {
            dc.DrawRectangle(Brushes.Black, null, new Rect(0, 0, columns * cell, (names.Count + columns - 1) / columns * cell));
            for (int i = 0; i < names.Count; i++)
            {
                var g = IconShapes.Get(names[i]);
                if (g.Bounds.Left < -0.6 || g.Bounds.Top < -0.6 || g.Bounds.Right > 24.6 || g.Bounds.Bottom > 24.6 || Math.Max(g.Bounds.Width, g.Bounds.Height) < 17) { off++; Console.WriteLine($"       {names[i]}: {g.Bounds}"); }
                dc.PushTransform(new MatrixTransform(3, 0, 0, 3, i % columns * cell + 12, i / columns * cell + 12));
                dc.DrawGeometry(Brushes.LightSkyBlue, null, g);
                dc.Pop();
            }
        }
        check("every icon fits its square", off == 0, $"{names.Count} icons");
        if (dir is not null)
        {
            var b = new RenderTargetBitmap(columns * cell, (names.Count + columns - 1) / columns * cell, 96, 96, PixelFormats.Pbgra32);
            b.Render(v);
            var enc = new PngBitmapEncoder { Frames = { BitmapFrame.Create(b) } };
            using var f = File.Create(Path.Combine(dir, "icons.png"));
            enc.Save(f);
        }
    }

    public static void Logic(Action<string, bool, string> check)
    {
        var chat = new ChatPlan(LyricsTimeline.FromLrc(Journey, 45)!, "Long Way (feat. Nobody)", "The Checks");
        var maps = chat.Bubbles.Where(b => b.Kind == BubbleKind.Map).ToList();
        var said = chat.Bubbles.Where(b => b.Kind is BubbleKind.Line or BubbleKind.Map).ToList();
        check("chat: title and featured artist first, before the singing", chat.Bubbles[0] is { Kind: BubbleKind.Title } && chat.Bubbles[1] is { Kind: BubbleKind.Artist } && chat.Bubbles[0].Words[0].Text == "Long Way" && chat.Bubbles[1].Words[0].Text.EndsWith("feat. Nobody") && chat.Bubbles[1].Start < 3, "");
        check("chat: lines take turns left and right", said.Count == 9 && said.Zip(said.Skip(1)).All(z => z.First.Right != z.Second.Right), $"{said.Count} lines");
        check("chat: a map card at most every six lines, with the place that was named", maps.Count == 1 && maps[0].Place is { Label: "Paris", Named: true }, string.Join(", ", maps.Select(m => m.Place!.Label)));
        check("chat: typing dots only in the long gap", chat.Bubbles.Count(b => b.Kind == BubbleKind.Typing) == 1 && chat.Bubbles.First(b => b.Kind == BubbleKind.Typing) is { Start: > 23 and < 28, End: 36 }, "");
        TimedWord[] Line(string s) => LrcParser.Estimate(s, 0, 5).ToArray();
        check("places: names need a capital, clues don't", Places.In(Line("a phoenix from the ashes"), 1) is null && Places.In(Line("lost in New York City tonight"), 1) is { Label: "New York City", Named: true } && Places.In(Line("welcome to L.A."), 1)?.Label == "Los Angeles" && Places.In(Line("drive me home"), 3) is { Named: false, Icon: "car" } && Places.In(Line("I love you"), 3) is null, "");
        check("icons: emojis with and without their colour mark find the same icon", IconShapes.For("\u2764\uFE0F") == "#heart" && IconShapes.For("\u2764") == "#heart" && IconShapes.For("\U0001F995") is null, "");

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
