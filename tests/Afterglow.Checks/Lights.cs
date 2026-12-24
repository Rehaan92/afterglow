using Afterglow.Core;
using Afterglow.Glow;
using Afterglow.Services;

static class Lights
{
    public static void Logic(Action<string, bool, string> check)
    {
        foreach (var (w, h, scale) in new[] { (1920, 1200, 1.5), (1366, 768, 1.0), (3440, 1440, 1.0), (1080, 1920, 1.0) })
        {
            var d = new Display("fake", "", -20000, -20000, w, h, scale, true);
            int k = Math.Min(189, Math.Min(w, h) / 2);
            GlowStrip[] s = [new(d, 0, 0, w, k), new(d, w - k, k, k, h - 2 * k), new(d, 0, h - k, w, k), new(d, 0, k, k, h - 2 * k)];
            float At(int strip, int x, int y) => s[strip].Perimeter[y / (strip % 2 == 1 ? 2 : 8) * ((s[strip].Width - 1) / 16 + 2) + x / 16];
            // Walk clockwise along the very edge of the screen and look at every step between sample points.
            var walk = new List<float>();
            for (int x = 0; x < w; x += 16) walk.Add(At(0, x, 0));
            for (int y = 8; y < k; y += 8) walk.Add(At(0, w - 1, y));
            for (int y = 0; y < h - 2 * k; y += 8) walk.Add(At(1, k - 1, y));
            for (int y = 0; y < k; y += 8) walk.Add(At(2, w - 1, y));
            for (int x = w - 1; x >= 0; x -= 16) walk.Add(At(2, x, k - 1));
            for (int y = k - 9; y >= 0; y -= 8) walk.Add(At(2, 0, y));
            for (int y = h - 2 * k - 1; y >= 0; y -= 8) walk.Add(At(3, 0, y));
            for (int y = k - 1; y >= 8; y -= 8) walk.Add(At(0, 0, y));
            var steps = walk.Zip(walk.Skip(1), (a, b) => (double)(b - a)).Select(x => x < -0.5 ? x + 1 : x).ToList();      // passing the start line is no jump
            double limit = 40.0 / (2 * (w + h - 4 * k) + 2 * Math.PI * k);
            check($"light: runs evenly around every corner at {w}x{h}", steps.All(x => x > -limit * 0.4 && x < limit), $"steps {steps.Min():0.0000} to {steps.Max():0.0000}, limit {limit:0.0000}");
            foreach (var x in s) x.Dispose();
        }
        GlowLook Look(GlowMode m, double lap, double travel = 1, double balance = 0.6) => new(ColorPair.Default, lap, 3, 40, 1, 1, m, balance, travel);
        List<(double Level, double Second)> Ring(GlowLook k) => Enumerable.Range(0, 1000).Select(i => GlowPainter.Ring(i / 1000.0, k)).ToList();
        var chase = Ring(Look(GlowMode.Chase, 0.3));
        check("light: Chase has one bright head and leaves half the border almost dark", chase.Max(x => x.Level) > 0.97 && chase.Count(x => x.Level < 0.08) > 450 && Math.Abs(chase.FindIndex(x => x.Level == chase.Max(y => y.Level)) - 300) < 5, "");
        var split = Ring(Look(GlowMode.Split, 0.3));
        check("light: Split has two heads in two colours, opposite each other", split[299].Level > 0.9 && split[299].Second < 0.1 && split[799].Level > 0.9 && split[799].Second > 0.9, "");
        check("light: no sudden steps", new[] { GlowMode.Chase, GlowMode.Split, GlowMode.Pulse }.All(m => { var r = Ring(Look(m, 0.99, m == GlowMode.Pulse ? 0 : 1)); return r.Zip(r.Skip(1).Append(r[0])).All(z => Math.Abs(z.First.Level - z.Second.Level) < 0.06); }), "");
        check("light: paused is an even border", Ring(Look(GlowMode.Chase, 0.3, 0)).All(x => x.Level == 1), "");
        double first = 1 - Ring(Look(GlowMode.Pulse, 0, 0)).Average(x => x.Second), half = 1 - Ring(Look(GlowMode.Pulse, 0, 0, 0.5)).Average(x => x.Second);
        check("light: balance 60/40 favours the first colour", first is > 0.57 and < 0.65 && Math.Abs(half - 0.5) < 0.01, $"{first:0.00}");
    }
}
