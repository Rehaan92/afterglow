using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Afterglow.Core;
using Afterglow.Services;
using Afterglow.Views;

/// <summary>The planets, pictures and filters behind the lyrics, off screen.</summary>
static class SpaceChecks
{
    static RenderTargetBitmap Shot(FrameworkElement e, double w, double h, double scale)
    {
        var b = new RenderTargetBitmap((int)(w * scale), (int)(h * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        b.Render(e);
        return b;
    }

    static byte[] Pixels(BitmapSource b) { var p = new byte[b.PixelWidth * b.PixelHeight * 4]; b.CopyPixels(p, b.PixelWidth * 4, 0); return p; }

    static double[] Bright(byte[] p) { var l = new double[p.Length / 4]; for (int i = 0; i < l.Length; i++) l[i] = Palette.Luminance(Color.FromRgb(p[i * 4 + 2], p[i * 4 + 1], p[i * 4])); return l; }

    static void Save(BitmapSource b, string file)
    {
        BitmapEncoder e = file.EndsWith(".jpg") ? new JpegBitmapEncoder { QualityLevel = 86 } : new PngBitmapEncoder();
        e.Frames.Add(BitmapFrame.Create(b));
        using var f = File.Create(file);
        e.Save(f);
    }

    internal sealed class Rig(double w, double h)
    {
        public readonly SpaceView View = new() { Width = w, Height = h };
        public readonly Settings S = new() { InMemoryOnly = true, Background = LyricsBackground.Space };
        public ColorPair Colors = new(Color.FromRgb(230, 60, 160), Color.FromRgb(60, 150, 240));
        public Rect Words = new(w * 0.08, h * 0.28, w * 0.84, h * 0.58);
        public void Step(double dt, double bass = 0) => View.Update(S, w, h, 1, Colors, dt, bass, Words, false);
        /// <summary>Until what the settings ask for has been loaded and has faded in.</summary>
        public async Task Settle()
        {
            Step(0.001);
            for (int i = 0; i < 600 && View.Busy; i++) { await Task.Delay(10); Step(0.2); }
            View.Measure(new Size(w, h)); View.Arrange(new Rect(0, 0, w, h)); View.UpdateLayout();
        }
        public RenderTargetBitmap Shot(double scale = 1) { View.UpdateLayout(); return SpaceChecks.Shot(View, w, h, scale); }
    }

    /// <summary>Flights from one planet to the next, a row for each, brightened so that the smallest edge shows.</summary>
    public static async Task FlightAsync(string dir)
    {
        const int w = 480, h = 270;
        var rows = new[] { (SpaceBody.Mars, SpaceAngle.Horizon, SpaceBody.Sun, SpaceAngle.CloseUp), (SpaceBody.Sun, SpaceAngle.CloseUp, SpaceBody.Earth, SpaceAngle.FullPlanet), (SpaceBody.Sun, SpaceAngle.FullPlanet, SpaceBody.Saturn, SpaceAngle.CloseUp), (SpaceBody.Sun, SpaceAngle.Horizon, SpaceBody.Sun, SpaceAngle.FullPlanet), (SpaceBody.Moon, SpaceAngle.NightSide, SpaceBody.Venus, SpaceAngle.Horizon) };
        var all = new DrawingVisual();
        using (var dc = all.RenderOpen())
            for (int r = 0; r < rows.Length; r++)
            {
                var rig = new Rig(1280, 720) { Words = new Rect(-4000, -4000, 10, 10) };
                (rig.S.Space, rig.S.SpaceView, rig.S.SpaceMotion, rig.S.SpaceBrightness) = (rows[r].Item1, rows[r].Item2, SpaceMotion.SlowDrift, 1.6);
                await rig.Settle();
                (rig.S.Space, rig.S.SpaceView) = (rows[r].Item3, rows[r].Item4);
                double b = 0;
                void Step(double dt) => rig.View.Update(rig.S, 1280, 720, 1, rig.Colors, dt, 0, rig.Words, false, b);
                for (int i = 0; i < 300 && (rig.View.Flight < 0 || i < 5); i++) { b = 0.01; Step(0.02); await Task.Delay(10); }
                for (int c = 0; c < 5; c++)
                {
                    b = new[] { 0.15, 0.35, 0.5, 0.65, 0.85 }[c];
                    for (int i = 0; i < 3; i++) Step(0.02);
                    dc.DrawImage(rig.Shot(0.375), new Rect(c * w, r * h, w, h));
                }
            }
        var sheet = new RenderTargetBitmap(w * 5, h * rows.Length, 96, 96, PixelFormats.Pbgra32); sheet.Render(all);
        var px = Pixels(sheet); for (int i = 0; i < px.Length; i++) if (i % 4 != 3) px[i] = (byte)(255 * Math.Pow(px[i] / 255.0, 0.45));
        Save(BitmapSource.Create(sheet.PixelWidth, sheet.PixelHeight, 96, 96, PixelFormats.Pbgra32, null, px, sheet.PixelWidth * 4), Path.Combine(dir, "flights.png"));
    }

    /// <summary>The same planet from a large and a smaller map, side by side.</summary>
    public static async Task SharpAsync(string dir)
    {
        foreach (var body in new[] { SpaceBody.Moon, SpaceBody.Earth, SpaceBody.Sun })
            foreach (int most in new[] { 6144, 4096 })
            {
                PlanetScene.Most = most;
                var r = new Rig(1920, 1080) { Words = new Rect(-4000, -4000, 10, 10) };
                (r.S.Space, r.S.SpaceView, r.S.SpaceMotion) = (body, SpaceAngle.Horizon, SpaceMotion.Still);
                await r.Settle();
                Save(new CroppedBitmap(r.Shot(), new Int32Rect(660, 560, 600, 420)), Path.Combine(dir, $"sharp-{body}-{most}.png"));
            }
        PlanetScene.Most = null;
    }

    /// <summary>The small pictures of the menu.</summary>
    public static async Task ThumbsAsync(string dir)
    {
        var r = new Rig(400, 236) { Words = new Rect(-4000, -4000, 10, 10) };
        foreach (var c in SpaceChoice.All.SelectMany(x => x.Choices))
        {
            r = new Rig(400, 236) { Words = new Rect(-4000, -4000, 10, 10) };
            c.Choose(r.S);
            (r.S.SpaceView, r.S.SpaceMotion) = (SpaceAngle.FullPlanet, SpaceMotion.Still);
            await r.Settle();
            Save(r.Shot(), Path.Combine(dir, $"thumb-{c.Thumb}.jpg"));
        }
    }

    public static async Task RunAsync(Action<string, bool, string> check, string? dir, string part)
    {
        // The planets are drawn without the graphics card here, which takes time; at two thirds of the size everything still shows.
        const double W = 1280, H = 800;
        void Keep(BitmapSource b, string name) { if (dir is not null) Save(b, Path.Combine(dir, name + ".png")); }
        var white = Palette.OnPicture(Color.FromRgb(140, 120, 255));

        if (part is "" or "planets" or "inner" or "outer")
        {
            var r = new Rig(W, H);
            bool all = true, readable = true, turns = true; string bad = "", dim = "", still = ""; double slowest = 0;
            foreach (var body in Enum.GetValues<SpaceBody>().Where(b => part is not ("inner" or "outer") || b <= SpaceBody.Mars == (part == "inner")))
                foreach (var angle in body.IsPlanet() ? Enum.GetValues<SpaceAngle>() : [SpaceAngle.FullPlanet])
                {
                    long t0 = Stopwatch.GetTimestamp();
                    (r.S.Space, r.S.SpaceView, r.S.SpaceMotion) = (body, angle, SpaceMotion.SlowSpin);
                    await r.Settle();
                    slowest = Math.Max(slowest, Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
                    var shot = r.Shot(0.6); var p = Pixels(shot); var light = Bright(p);
                    Keep(shot, $"space-{body}{(body.IsPlanet() ? "-" + angle : "")}");
                    // There is something to see, and it is dark enough where it should be
                    double most = light.Max(), share = light.Count(l => l > 0.02) / (double)light.Length;
                    bool ok = r.View.Scene is not null && most > 0.12 && share > 0.004 && (angle != SpaceAngle.NightSide || share < 0.12 || body == SpaceBody.Sun);
                    if (!ok) { all = false; bad += $" {body}/{angle} {most:0.00} {share:0.000}"; }
                    int w = shot.PixelWidth, h = shot.PixelHeight; double worst = 0;
                    var words = new List<double>();
                    for (int y = (int)(h * 0.42); y < h * 0.72; y++) for (int x = (int)(w * 0.2); x < w * 0.8; x++) words.Add(light[y * w + x]);
                    words.Sort(); worst = words[(int)(words.Count * 0.98)];
                    double contrast = (Palette.Luminance(white) + 0.05) / (worst + 0.05);
                    if (contrast < 3) { readable = false; dim += $" {body}/{angle} {contrast:0.0}"; }
                    r.Step(6);
                    for (int i = 0; i < 20; i++) r.Step(0.5);
                    var q = Pixels(r.Shot(0.6));
                    long moved = 0; for (int i = 0; i < p.Length; i++) moved += Math.Abs(p[i] - q[i]);
                    if (moved / (double)p.Length < 0.002) { turns = false; still += $" {body}/{angle}"; }
                }
            check("every planet and picture, in every view", all, bad + $" slowest {slowest:0} ms");
            check("the words are readable in front of all of them", readable, dim);
            check("slow spin moves all of them", turns, still);
        }

        if (part is "" or "rest")
        {
            var r = new Rig(W, H);
            await r.Settle();
            r.S.SpaceMotion = SpaceMotion.Still;
            for (int i = 0; i < 40; i++) r.Step(0.3);
            var a = Pixels(r.Shot(0.45)); for (int i = 0; i < 10; i++) r.Step(0.5, 1); var b = Pixels(r.Shot(0.45));
            check("still stands still, also on a beat", a.Zip(b).All(z => Math.Abs(z.First - z.Second) <= 1), "");
            r.S.SpaceMotion = SpaceMotion.BeatPulse;
            for (int i = 0; i < 40; i++) r.Step(0.1, 0);
            double quiet = Bright(Pixels(r.Shot(0.45))).Sum(); r.Step(0.001, 1); var loudShot = r.Shot(0.45); double loud = Bright(Pixels(loudShot)).Sum();
            Keep(loudShot, "space-beat");
            check("beat pulse: the light at the edge glows with the bass", loud > quiet * 1.08, $"{loud / quiet:0.00}x");
            r.S.SpaceMotion = SpaceMotion.Still;
            for (int i = 0; i < 40; i++) r.Step(0.3);

            // Filters
            byte[] Now() { r.Step(0.01); return Pixels(r.Shot(0.45)); }
            var plain = Now();
            double Warmth(byte[] p) { double red = 0, blue = 0; for (int i = 0; i < p.Length; i += 4) { red += p[i + 2]; blue += p[i]; } return red / Math.Max(1, blue); }
            r.S.SpaceFilter = SpaceFilter.BlackAndWhite; var grey = Now(); Keep(r.Shot(0.6), "filter-BlackAndWhite");
            bool bw = true; for (int i = 0; i < grey.Length; i += 4) bw &= Math.Abs(grey[i] - grey[i + 1]) <= 3 && Math.Abs(grey[i] - grey[i + 2]) <= 3;
            check("black and white has no colour left", bw, "");
            r.S.FilterStrength = 0; check("strength 0 is the natural picture", Now().Zip(plain).All(z => Math.Abs(z.First - z.Second) <= 2), "");
            r.S.FilterStrength = 0.5; var half = Now(); double d1 = Apart(half, plain), d2 = Apart(half, grey), d3 = Apart(plain, grey);
            check("strength 50% is in between", d1 > d3 * 0.3 && d2 > d3 * 0.3 && d1 < d3 * 0.7 && d2 < d3 * 0.7, $"{d1:0.0} {d2:0.0} of {d3:0.0}");
            r.S.FilterStrength = 1;
            var seen = new List<double>();
            foreach (var f in Enum.GetValues<SpaceFilter>().Where(f => f is not (SpaceFilter.Natural or SpaceFilter.BlackAndWhite))) { r.S.SpaceFilter = f; var p = Now(); seen.Add(Apart(p, plain)); Keep(r.Shot(0.6), "filter-" + f); if (f == SpaceFilter.Warm) check("warm is redder", Warmth(p) > Warmth(plain) * 1.2, ""); if (f == SpaceFilter.Cold) check("cold is bluer", Warmth(p) < Warmth(plain) * 0.85, ""); }
            check("every filter changes the picture", seen.All(x => x > 1.2), string.Join(" ", seen.Select(x => x.ToString("0.0"))));
            r.S.SpaceFilter = SpaceFilter.Natural;
            r.S.SpaceBrightness = 0.5; double low = Bright(Now()).Sum(); r.S.SpaceBrightness = 1.4; double high = Bright(Now()).Sum(); r.S.SpaceBrightness = 1;
            check("brightness", low < high * 0.75, $"{low:0} {high:0}");
            r.S.SpaceBlur = 0.8; var soft = Now(); Keep(r.Shot(0.6), "space-blur"); r.S.SpaceBlur = 0;
            check("blur softens it, without a dark border", Rough(soft) < Rough(plain) * 0.6, $"{Rough(soft):0.0} of {Rough(plain):0.0}");
            check("and all of it can be taken back", Apart(Now(), plain) < 0.5, $"{Apart(Now(), plain):0.00}");

            // The solar system
            r.S.Space = SpaceBody.SolarSystem;
            await r.Settle();
            var solar = (SolarScene)r.View.Scene!;
            bool found = true;
            foreach (var name in Sky.Bodies.Keys.Where(k => k != SpaceBody.Moon)) found &= r.View.PlanetAt(solar.Where(name)) == name;
            check("every planet can be clicked", found && r.View.PlanetAt(new Point(0.02, 0.02)) is null, "");
            Keep(r.Shot(0.5), "solar-all");
            foreach (var name in new[] { SpaceBody.Saturn, SpaceBody.Earth, SpaceBody.Mars })
            {
                r.S.SpaceFocus = name;
                r.Step(0.02); bool flies = solar.Flying;
                for (int i = 0; i < 30; i++) r.Step(0.1);
                var at = solar.Where(name);
                check($"the camera flies to {name}", flies && !solar.Flying && Math.Abs(at.X - 0.5) < 0.05 && Math.Abs(at.Y - 0.5) < 0.08, $"{at.X:0.00}, {at.Y:0.00}");
                Keep(r.Shot(0.5), "solar-" + name);
            }
            r.S.SpaceFocus = null; for (int i = 0; i < 40; i++) r.Step(0.1);
            check("and back", r.View.PlanetAt(solar.Where(SpaceBody.Neptune)) == SpaceBody.Neptune, "");

            // The user's photos
            string photo = Path.Combine(Path.GetTempPath(), "afterglow-check.png");
            Save(SideControls.Covers[1].Image, photo);
            (r.S.Background, r.S.Photo) = (LyricsBackground.Photo, photo);
            await r.Settle();
            check("a photo of the user", r.View.Scene is PictureScene, "");
            Keep(r.Shot(0.45), "space-photo");
            r.S.Photo = Path.Combine(Path.GetTempPath(), "gone.jpg"); await r.Settle();
            check("a photo that has gone leaves it black, nothing breaks", r.View.Scene is null, "");
            File.Delete(photo);
            var random = new Random(1); var last = SpaceBody.Earth; bool other = true;
            for (int i = 0; i < 300; i++) { var n = Sky.Another(last, random); other &= n != last && n.IsPlanet(); last = n; }
            check("shuffle never shows the same planet twice in a row", other, "");
            check("the credits name every source", new[] { "Solar System Scope", "PIA11707", "ESO / S. Brunier", "STScI", "Attribution 4.0" }.All(Sky.Credits.Contains), "");
            foreach (var size in new[] { (3440.0, 1440.0), (1080.0, 1920.0), (1280.0, 720.0) })
            {
                var o = new Rig(size.Item1, size.Item2);
                foreach (var body in new[] { SpaceBody.Moon, SpaceBody.SolarSystem, SpaceBody.Nebula })
                {
                    (o.S.Space, o.S.SpaceMotion) = (body, SpaceMotion.SlowDrift);
                    await o.Settle(); for (int i = 0; i < 30; i++) o.Step(1);
                    var s = o.Shot(0.45); Keep(s, $"space-{size.Item1}-{body}");
                    if (body == SpaceBody.Nebula) { var p = Bright(Pixels(s)); int w = s.PixelWidth, h = s.PixelHeight; check($"{size.Item1:0}x{size.Item2:0}: filled to the corners", new[] { 0, w - 1 }.All(x => Enumerable.Range(0, h).Count(y => p[y * w + x] == 0) < h * 0.1), ""); }
                }
            }
        }
    }

    static double Apart(byte[] a, byte[] b) { long s = 0; for (int i = 0; i < a.Length; i++) s += Math.Abs(a[i] - b[i]); return s / (double)a.Length; }
    static double Rough(byte[] a) { long s = 0; for (int i = 4; i < a.Length; i++) s += Math.Abs(a[i] - a[i - 4]); return s / (a.Length / 1000.0); }
}
