using Afterglow.Core;
using Afterglow.Glow;
using Afterglow.Services;

static class Lights
{
    /// <summary>
    /// The painter takes several short cuts. This works some pixels out the long way, and compares the paths for newer and older processors.
    /// </summary>
    static unsafe void Pixels(Action<string, bool, string> check)
    {
        int differ = 0, wrong = 0, looked = 0;
        foreach (var (w, h) in new[] { (1920, 1200), (1366, 768), (1083, 1921) })
        {
            var d = new Display("fake", "", -20000, -20000, w, h, 1.5, true);
            int k = 189;
            foreach (var mode in new[] { GlowMode.Pulse, GlowMode.Chase, GlowMode.Split, GlowMode.Liquid })
                foreach (var s in new GlowStrip[] { new(d, 0, 0, w, k), new(d, w - k, k, k, h - 2 * k), new(d, 0, h - k, w, k), new(d, 0, k, k, h - 2 * k) })
                {
                    var look = new GlowLook(ColorPair.Default, 0.37, 5, 48, 0.9, 0.7, mode, 0.6, mode == GlowMode.Pulse ? 0 : 1, 0.7, 0.8);
                    if (mode == GlowMode.Liquid) look = look with { Thickness = 18, HaloLength = 90 };
                    int slack = mode == GlowMode.Liquid ? 6 : 1;         // straight lines between the samples, instead of the curve
                    var painter = new GlowPainter();
                    painter.Prepare(look);
                    painter.Paint(s, look, k);
                    var fast = new Span<uint>(s.Pixels, s.Width * s.Height).ToArray();
                    new Span<uint>(s.Pixels, s.Width * s.Height).Clear();
                    painter.Wide = false;
                    painter.Paint(s, look, k);
                    for (int i = 0; i < fast.Length; i++) if (fast[i] != s.Pixels[i]) differ++;
                    for (int y = 0; y < s.Height; y += 7)
                        for (int x = 0; x < s.Width; x += x < 200 || x > s.Width - 200 ? 1 : 37)
                        {
                            looked++;
                            uint got = fast[y * s.Width + x], want = painter.Slowly(s, look, k, x, y);
                            for (int c = 0; c < 32; c += 8) if (Math.Abs((int)(got >> c & 255) - (int)(want >> c & 255)) > slack) { wrong++; break; }
                        }
                    s.Dispose();
                }
        }
        check("light: newer and older processors draw the same picture", differ == 0, $"{differ} pixels differ");
        check("light: the picture matches the long calculation", wrong == 0, $"{wrong} of {looked} wrong");
    }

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
        Flashes(check);
        var liquid = Look(GlowMode.Liquid, 0.3) with { Wave = 0.4 };
        var flow = Ring(liquid);
        List<double> Thick(GlowLook k) => Enumerable.Range(0, 1000).Select(i => GlowPainter.Swell(i / 1000.0, k)).ToList();
        var calm = Thick(liquid);
        var loud = Thick(liquid with { Bass = 1 });
        var body = calm.Where((_, i) => flow[i].Level > 0.8).ToList();
        int waves = body.Zip(body.Skip(1), body.Skip(2)).Count(z => z.Second > z.First && z.Second >= z.Third);
        check("light: Liquid fades to nothing at both ends", flow.Count(x => x.Level == 0) is > 300 and < 400 && flow.Max(x => x.Level) > 0.98 && flow.Zip(flow.Skip(1).Append(flow[0])).All(z => Math.Abs(z.First.Level - z.Second.Level) < 0.03), $"{flow.Count(x => x.Level == 0) / 10.0:0}% dark");
        check("light: Liquid swells and thins in waves, and more so with the bass", waves >= 2 && body.Max() > body.Min() * 1.6 && loud.Max() > calm.Max() * 1.25 && calm.Zip(calm.Skip(1)).All(z => Math.Abs(z.First - z.Second) < 0.05), $"{waves} waves, {body.Min():0.00} to {body.Max():0.00}, with bass {loud.Max():0.00}");
        check("light: Liquid goes from one colour to the other along its length", flow[(300 - 60 + 1000) % 1000].Second < 0.25 && flow[(300 - 560 + 1000) % 1000].Second > 0.9, "");
        check("light: paused is an even border", Thick(Look(GlowMode.Liquid, 0.3, 0)).All(x => Math.Abs(x - 0.3) < 1e-9) && Ring(Look(GlowMode.Chase, 0.3, 0)).All(x => x.Level == 1), "");
        Pixels(check);
        double first = 1 - Ring(Look(GlowMode.Pulse, 0, 0)).Average(x => x.Second), half = 1 - Ring(Look(GlowMode.Pulse, 0, 0, 0.5)).Average(x => x.Second);
        check("light: balance 60/40 favours the first colour", first is > 0.57 and < 0.65 && Math.Abs(half - 0.5) < 0.01, $"{first:0.00}");
    }

    /// <summary>Beat Flash with made-up songs: on the beat, soft, and never more than twice in any second.</summary>
    static void Flashes(Action<string, bool, string> check)
    {
        (List<double> Starts, double Step, double Top) Song(Func<double, double> bass, double fps, double seconds = 60)
        {
            var f = new BeatFlash();
            var starts = new List<double>();
            double dt = 1 / fps, level = 0, last = 0, low = 0, step = 0, top = 0; bool up = false;
            for (double t = 0; t < seconds; t += dt)
            {
                double b = bass(t);
                level += (b - level) * (1 - Math.Exp(-dt / (b > level ? 0.012 : 0.28)));       // as the light hears it
                double x = f.Next(level, dt);
                step = Math.Max(step, Math.Abs(x - last) / dt / 60);
                if (!up && x > low + 0.1) { up = true; starts.Add(t); } else if (up && x < last) { up = false; low = x; }
                if (!up) low = Math.Min(low, x);
                (last, top) = (x, Math.Max(top, x));
            }
            return (starts, step, top);
        }
        static double Kick(double t, double bpm) { double p = t * bpm / 60 % 1 * 60 / bpm; return p < 0.05 ? 1 : 0.1; }
        static int Most(List<double> s) => s.Count == 0 ? 0 : s.Max(a => s.Count(b => b >= a && b < a + 0.98));
        bool limit = true, there = true, on = true; double step = 0; string at = "";
        foreach (double fps in new[] { 30.0, 60, 75 }) foreach (double bpm in new[] { 60.0, 90, 100, 120, 128, 140, 174, 200 })
        {
            var (s, d, top) = Song(t => Kick(t, bpm), fps);
            limit &= Most(s) <= 2;
            there &= s.Count >= 50 && top > 0.95;
            double beat = 60 / bpm;
            on &= s.All(x => x % beat < 0.11 || beat - x % beat < 0.02);
            step = Math.Max(step, d);
            at += $" {fps}/{bpm}: {s.Count}";
        }
        check("flash: never more than two in a second, at any tempo", limit, at);
        check("flash: every strong beat it may show, and always on the beat", there && on, $"{there} {on} {at}");
        check("flash: it rises and sinks softly", step < 0.35, $"{step:0.00} a frame");
        var random = new Random(5);
        double noise = 0, until = 0;
        var wild = Song(t => { if (t > until) { until = t + random.NextDouble() * 0.15; noise = random.NextDouble() < 0.5 ? 1 : 0; } return noise; }, 60, 300);
        check("flash: not even with wild noise", Most(wild.Starts) <= 2 && wild.Starts.Count > 50, $"{Most(wild.Starts)} of {wild.Starts.Count}");
        check("flash: a long deep note is one beat, and quiet bass is none", Song(t => t > 1 ? 0.9 : 0, 60).Starts.Count == 1 && Song(t => Kick(t, 100) * 0.3, 60).Starts.Count == 0, "");
    }
}
