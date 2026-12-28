namespace Afterglow.Dj;

/// <summary>
/// Listens to a song once: how fast it is and where its beats fall, its key, how loud and lively it is, how it is built, and where
/// someone probably sings. Everything happens on this PC.
/// </summary>
public static class Analyzer
{
    const int Rate = Pcm.Rate, Hop = 441, Size = 1024;       // 100 steps per second
    const double Step = (double)Hop / Rate;
    public const int Columns = 600;

    public static SongFacts Run(Pcm pcm, CancellationToken cancel = default)
    {
        var facts = new SongFacts { Version = SongFacts.Latest, Duration = pcm.Seconds };
        Ends(pcm, facts);
        Loud(pcm, facts);
        cancel.ThrowIfCancellationRequested();
        var h = Hear(pcm, cancel);
        FindBeat(h, pcm, facts, cancel);
        cancel.ThrowIfCancellationRequested();
        FindKey(pcm, facts, cancel);
        Build(h, facts);
        FindVoice(h, facts);
        facts.Shape = Shape(pcm, Columns);
        return facts;
    }

    // ---- silence, loudness ----

    static void Ends(Pcm p, SongFacts f)
    {
        const int block = 441;
        int n = p.Frames / block, first = 0, last = n - 1;
        bool Sounds(int b)
        {
            for (int i = b * block * 2; i < (b + 1) * block * 2; i++) if (Math.Abs((int)p.Data[i]) > 130) return true;      // about -48 dB
            return false;
        }
        while (first < n && !Sounds(first)) first++;
        while (last > first && !Sounds(last)) last--;
        (f.Start, f.End) = first >= n ? (0, p.Seconds) : (first * block / (double)Rate, Math.Min(p.Seconds, (last + 1) * block / (double)Rate));
    }

    /// <summary>Loudness as broadcasters measure it (ITU-R BS.1770): what the ear hears, leaving out the quiet parts.</summary>
    static void Loud(Pcm p, SongFacts f)
    {
        // The two filters of the standard for 44.1 kHz
        double[] b1 = [1.5308412300503478, -2.6509799951547297, 1.1690790799215869], a1 = [-1.6636551132560204, 0.7125954280732254];
        double[] b2 = [1, -2, 1], a2 = [-1.9891696736297957, 0.9891990357870394];
        int block = Rate / 10;
        var power = new double[p.Frames / block];
        int peak = 0;
        for (int c = 0; c < 2; c++)
        {
            double x1 = 0, x2 = 0, y1 = 0, y2 = 0, z1 = 0, z2 = 0;
            for (int b = 0, i = c; b < power.Length; b++)
            {
                double sum = 0;
                for (int k = 0; k < block; k++, i += 2)
                {
                    int s = p.Data[i];
                    peak = Math.Max(peak, Math.Abs(s));
                    double x = s / 32768.0, y = b1[0] * x + b1[1] * x1 + b1[2] * x2 - a1[0] * y1 - a1[1] * y2, z = b2[0] * y + b2[1] * y1 + b2[2] * y2 - a2[0] * z1 - a2[1] * z2;
                    (x2, x1, y2, y1, z2, z1) = (x1, x, y1, y, z1, z);
                    sum += z * z;
                }
                power[b] += sum / block;
            }
        }
        f.Peak = Math.Max(0.001, peak / 32768.0);
        var parts = new List<double>();
        for (int i = 0; i + 4 <= power.Length; i++) parts.Add((power[i] + power[i + 1] + power[i + 2] + power[i + 3]) / 4);
        if (parts.Count == 0) parts.Add(power.Length > 0 ? power.Average() : 1e-6);
        static double Lufs(double p) => -0.691 + 10 * Math.Log10(p + 1e-12);
        var heard = parts.Where(x => Lufs(x) > -70).ToList();
        if (heard.Count > 0) { double gate = Lufs(heard.Average()) - 10; heard = heard.Where(x => Lufs(x) > gate).ToList(); }
        f.Loudness = heard.Count > 0 ? Math.Clamp(Lufs(heard.Average()), -60, 0) : -60;
    }

    // ---- hearing ----

    /// <summary>What the ear gets, a hundred times per second.</summary>
    sealed class Heard
    {
        public required float[] Onset, LowOnset, Power, Low, MidPart, Middle, Bright;
        public int Count => Onset.Length;
    }

    static Heard Hear(Pcm p, CancellationToken cancel)
    {
        // Half the rate is enough: nothing here needs more than 11 kHz.
        int n = p.Frames / 2;
        float[] mid = new float[n], side = new float[n];
        for (int i = 0; i < n; i++)
        {
            int l = p.Data[i * 4] + p.Data[i * 4 + 2], r = p.Data[i * 4 + 1] + p.Data[i * 4 + 3];
            (mid[i], side[i]) = ((l + r) / 131072f, (l - r) / 131072f);
        }
        int steps = Math.Max(1, (int)(p.Frames / (double)Hop));
        var h = new Heard { Onset = new float[steps], LowOnset = new float[steps], Power = new float[steps], Low = new float[steps], MidPart = new float[steps], Middle = new float[steps], Bright = new float[steps] };
        var window = new float[Size];
        for (int i = 0; i < Size; i++) window[i] = 0.5f - 0.5f * MathF.Cos(2 * MathF.PI * i / Size);
        double bin = Rate / 2.0 / Size;
        // Bands that get wider upwards, like hearing
        const int bands = 28;
        var band = new int[Size / 2];
        for (int k = 0; k < Size / 2; k++) band[k] = Math.Clamp((int)(bands * Math.Log(Math.Max(1, k * bin / 40)) / Math.Log(10500.0 / 40)), 0, bands - 1);
        int cores = Math.Clamp(Environment.ProcessorCount / 4, 1, 4), share = steps / cores + 1;
        var levels = new float[steps][];
        Parallel.For(0, cores, new ParallelOptions { MaxDegreeOfParallelism = cores }, c =>
        {
            var fft = new Fft(Size);
            float[] re = new float[Size], im = new float[Size];
            for (int s = c * share; s < Math.Min(steps, (c + 1) * share); s++)
            {
                if ((s & 1023) == 0 && cancel.IsCancellationRequested) return;
                int at = (int)(s * (long)Hop / 2) - Size / 2;
                // Two real signals fit into one transform: the middle and the sides.
                for (int i = 0; i < Size; i++) { int j = at + i; bool ok = j >= 0 && j < n; re[i] = ok ? mid[j] * window[i] : 0; im[i] = ok ? side[j] * window[i] : 0; }
                fft.Run(re, im);
                var level = new float[bands];
                float all = 0, low = 0, centre = 0, sides = 0, weighted = 0, sum = 0;
                for (int k = 1; k < Size / 2; k++)
                {
                    int m = Size - k;
                    float ar = (re[k] + re[m]) / 2, ai = (im[k] - im[m]) / 2, br = (im[k] + im[m]) / 2, bi = (re[m] - re[k]) / 2;
                    float pm = ar * ar + ai * ai, ps = br * br + bi * bi, both = pm + ps;
                    double hz = k * bin;
                    level[band[k]] += both;
                    all += both;
                    if (hz < 160) low += both;
                    if (hz is > 300 and < 3600) { centre += pm; sides += ps; }
                    float a = MathF.Sqrt(both);
                    weighted += a * (float)hz; sum += a;
                }
                for (int b = 0; b < bands; b++) level[b] = MathF.Log(1 + level[b] * 40);
                levels[s] = level;
                (h.Power[s], h.Low[s], h.Middle[s], h.MidPart[s], h.Bright[s]) = (all, low, centre, centre / (centre + sides + 1e-9f), sum > 1e-6 ? weighted / sum : 0);
            }
        });
        cancel.ThrowIfCancellationRequested();
        for (int s = 2; s < steps; s++)
        {
            float up = 0, deep = 0;
            for (int b = 0; b < bands; b++)
            {
                // Against two steps earlier, taking the louder neighbour, so that a sliding note is not a beat
                float before = levels[s - 2][b];
                if (b > 0) before = Math.Max(before, levels[s - 2][b - 1]);
                if (b < bands - 1) before = Math.Max(before, levels[s - 2][b + 1]);
                float d = levels[s][b] - before;
                if (d <= 0) continue;
                up += d;
                if (b < 7) deep += d;
            }
            (h.Onset[s], h.LowOnset[s]) = (up, deep);
        }
        return h;
    }

    // ---- speed and beats ----

    static float[] Lively(float[] x)
    {
        // Only what stands out from the second around it counts.
        int n = x.Length, w = 50;
        var sum = new double[n + 1];
        for (int i = 0; i < n; i++) sum[i + 1] = sum[i] + x[i];
        var y = new float[n];
        for (int i = 0; i < n; i++)
        {
            int a = Math.Max(0, i - w), b = Math.Min(n, i + w + 1);
            y[i] = Math.Max(0, x[i] - (float)((sum[b] - sum[a]) / (b - a)));
        }
        double rms = Math.Sqrt(y.Sum(v => (double)v * v) / Math.Max(1, n)) + 1e-9;
        for (int i = 0; i < n; i++) y[i] = (float)Math.Min(6, y[i] / rms);
        return y;
    }

    static double At(float[] x, double i)
    {
        int k = (int)Math.Floor(i);
        if (k < 0 || k + 1 >= x.Length) return 0;
        double t = i - k;
        return x[k] * (1 - t) + x[k + 1] * t;
    }

    const double Slowest = 62, Fastest = 188;

    static void FindBeat(Heard h, Pcm pcm, SongFacts f, CancellationToken cancel)
    {
        var x = Lively(h.Onset);
        int n = x.Length;
        if (f.End - f.Start < 4) return;

        // How alike the song is to itself some time later
        int most = Math.Min(n / 2, (int)(4 * 60 / Slowest / Step) + 4);
        var alike = new double[most];
        double zero = x.Sum(v => (double)v * v);
        if (zero <= 0) return;
        Parallel.For(0, most, new ParallelOptions { MaxDegreeOfParallelism = 4 }, lag => { double s = 0; for (int i = lag; i < n; i++) s += x[i] * x[i - lag]; alike[lag] = s / zero * n / (n - lag); });
        double mean = alike.Skip(20).DefaultIfEmpty().Average();
        double Like(double lag) { int k = (int)lag; if (k + 1 >= most) return mean; double t = lag - k; return alike[k] * (1 - t) + alike[k + 1] * t; }

        double Score(double bpm)
        {
            double lag = 60 / bpm / Step, s = 0;
            foreach (var (k, w) in new[] { (1, 1.0), (2, 0.8), (3, 0.35), (4, 0.6) }) s += w * (Like(lag * k) - mean);
            // Half a beat later there is often a softer sound; as strong as the beat itself means that this is half the speed.
            s -= 0.25 * Math.Max(0, Like(lag * 0.5) - mean);
            double octaves = Math.Log2(bpm / 122);
            return s * Math.Exp(-octaves * octaves / (2 * 0.55 * 0.55));
        }
        double guess = 0, top = double.MinValue;
        for (double b = Slowest; b <= Fastest; b *= 1.002) if (Score(b) is var s && s > top) (guess, top) = (b, s);
        cancel.ThrowIfCancellationRequested();

        // One steady speed through the whole song: the grid that hits most.
        double from = f.Start / Step, to = f.End / Step, length = to - from;
        (double Bpm, double Phase, double Hits) Grid(double low, double high, double by)
        {
            var speeds = new List<double>();
            for (double b = low; b <= high; b += by) speeds.Add(b);
            var best = new (double, double, double)[speeds.Count];
            Parallel.For(0, speeds.Count, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
            {
                double period = 60 / speeds[i] / Step, max = -1, phase = 0;
                for (double p = 0; p < period; p += 1)
                {
                    double s = 0; int c = 0;
                    for (double t = from + p; t < to; t += period, c++) s += At(x, t);
                    if (c > 0 && s / c > max) (max, phase) = (s / c, p);
                }
                best[i] = (speeds[i], phase, max);
            });
            return best.MaxBy(b => b.Item3);
        }
        // A step in speed that moves the last beat by about one hundredth of a second
        double fine = Math.Max(0.004, guess * guess * Step / 60 / Math.Max(8, length * Step * guess / 60));
        var grid = Grid(guess * 0.985, guess * 1.015, fine * 2);
        grid = Grid(grid.Bpm - fine * 3, grid.Bpm + fine * 3, fine / 2);
        // Most songs were made at a whole number.
        double whole = Math.Round(grid.Bpm);
        if (Math.Abs(grid.Bpm - whole) < Math.Max(0.06, fine * 2) && Grid(whole, whole, 1) is var w1 && w1.Hits > grid.Hits * 0.97) grid = w1;

        double period = 60 / grid.Bpm / Step;
        double average = 0; for (int i = (int)from; i < (int)to; i++) average += x[i];
        average /= Math.Max(1, (int)to - (int)from);

        // Does the song keep to it? Look at how far the beats are off, eight at a time.
        var beats = Follow(x, from, to, period);
        double free = beats.Count > 4 ? beats.Average(b => Near(x, b)) : 0, kept = grid.Hits;
        double off = 0; int groups = 0;
        for (double t = from + grid.Phase; t + period * 8 < to; t += period * 8)
        {
            double bestAt = 0, max = -1, all = 0; int c = 0;
            for (double d = -period * 0.4; d <= period * 0.4; d += 1, c++)
            {
                double s = 0;
                for (int k = 0; k < 8; k++) s += At(x, t + k * period + d);
                all += s;
                if (s > max) (max, bestAt) = (s, d);
            }
            if (max < 2.2 * all / c) continue;                          // a part without drums says nothing
            off += Math.Abs(bestAt) * Step > 0.035 ? 1 : 0;
            groups++;
        }
        bool steady = groups < 3 || off / groups < 0.25;

        double hits = steady ? kept : free;
        double regular = Math.Clamp((Like(period) + Like(period * 2)) / 2 - mean, 0, 1);
        double clear = Math.Clamp((hits / Math.Max(0.05, average) - 1.6) / 4, 0, 1);
        // Both have to be there: something that repeats, and beats that stand out.
        f.BeatClarity = Math.Clamp(Math.Sqrt(clear * Math.Clamp(regular * 3.2, 0, 1)), 0, 1);
        if (f.BeatClarity < 0.3) return;

        if (steady)
        {
            f.Bpm = Math.Round(grid.Bpm, 3);
            f.FirstBeat = Sharpen(pcm, (from + grid.Phase) * Step, 60 / f.Bpm, f.End);
        }
        else
        {
            var times = Smooth([.. beats.Select(b => b * Step)]);
            if (times.Length < 8) { f.BeatClarity = 0.2; return; }
            var gaps = times.Zip(times.Skip(1), (a, b) => b - a).Order().ToArray();
            (f.Bpm, f.Beats, f.FirstBeat) = (Math.Round(60 / gaps[gaps.Length / 2], 2), times, times[0]);
        }
        Bars(h, f);
    }

    static double Near(float[] x, double at) => Math.Max(At(x, at), Math.Max(At(x, at - 1), At(x, at + 1)));

    /// <summary>The path through the song that hits the most beats while its speed changes only a little (Ellis, 2007).</summary>
    static List<double> Follow(float[] x, double from, double to, double period)
    {
        int n = x.Length, a = (int)(period * 0.6), b = (int)(period * 1.6);
        var score = new double[n];
        var back = new int[n];
        var cost = new double[b + 1];
        for (int d = a; d <= b; d++) { double l = Math.Log(d / period); cost[d] = -60 * l * l; }
        for (int i = 0; i < n; i++)
        {
            double best = 0; int prev = -1;
            for (int d = a; d <= b && d <= i; d++) if (score[i - d] + cost[d] is var s && s > best) (best, prev) = (s, i - d);
            (score[i], back[i]) = (x[i] + best, prev);
        }
        int end = Math.Clamp((int)to - 1, 0, n - 1);
        for (int i = Math.Max(0, end - (int)(period * 1.5)); i <= Math.Min(n - 1, (int)to); i++) if (score[i] > score[end]) end = i;
        var beats = new List<double>();
        for (int i = end; i >= 0 && i >= from - period; i = back[i]) beats.Add(i);
        beats.Reverse();
        return beats;
    }

    /// <summary>Evens out the hundredths of a second that single beats are off.</summary>
    static double[] Smooth(double[] t)
    {
        const int near = 4;
        var y = new double[t.Length];
        for (int i = 0; i < t.Length; i++)
        {
            double sx = 0, sy = 0, sxx = 0, sxy = 0; int c = 0;
            for (int k = Math.Max(0, i - near); k <= Math.Min(t.Length - 1, i + near); k++, c++) { double d = k - i; sx += d; sy += t[k]; sxx += d * d; sxy += d * t[k]; }
            double slope = (c * sxy - sx * sy) / Math.Max(1e-9, c * sxx - sx * sx);
            y[i] = (sy - slope * sx) / c;
        }
        return y;
    }

    /// <summary>Finds the attack of the beats to the thousandth of a second, by laying all beats of the song over each other.</summary>
    static double Sharpen(Pcm p, double first, double beat, double end)
    {
        const int cell = 44;                                             // one millisecond
        int half = 45;
        var sum = new double[half * 2 + 1];
        for (double t = first; t < end; t += beat)
        {
            int middle = (int)(t * Rate);
            for (int k = -half; k <= half; k++)
            {
                int a = (middle + k * cell) * 2, b = a + cell * 2;
                if (a < 0 || b >= p.Data.Length || b / 2 > p.Frames) continue;
                double e = 0;
                for (int i = a; i < b; i += 4) { double s = p.Data[i] / 32768.0; e += s * s; }
                sum[k + half] += Math.Sqrt(e);
            }
        }
        // The steepest rise over five milliseconds
        double best = 0; int at = half;
        for (int k = 5; k + 5 < sum.Length; k++)
        {
            double rise = 0;
            for (int j = 0; j < 5; j++) rise += sum[k + j] - sum[k - 1 - j];
            rise *= 1 - 0.3 * Math.Abs(k - half) / half;
            if (rise > best) (best, at) = (rise, k);
        }
        return first + (at - half) * cell / (double)Rate;
    }

    /// <summary>Finds the beat that begins a bar, and the bar that begins a phrase of eight bars, and makes that beat number 0.</summary>
    static void Bars(Heard h, SongFacts f)
    {
        int count = (int)f.BeatAt(f.End);
        if (count < 16) return;
        double Sum(float[] x, double from, double to) { double s = 0; int a = Math.Max(0, (int)(from / Step)), b = Math.Min(x.Length, (int)(to / Step)); for (int i = a; i < b; i++) s += x[i]; return b > a ? s / (b - a) : 0; }
        var deep = new double[count];
        var level = new double[count];
        for (int i = 0; i < count; i++)
        {
            double t = f.TimeOf(i), next = f.TimeOf(i + 1);
            deep[i] = Sum(h.LowOnset, t - 0.03, t + 0.04);
            level[i] = Math.Log(1e-6 + Sum(h.Power, t, next)) + 0.7 * Math.Log(1e-6 + Sum(h.Low, t, next));
        }
        // Something new begins with a bar: the sound changes there, and the bass comes in.
        double Change(int i, int span)
        {
            if (i < span || i + span > count) return 0;
            double a = 0, b = 0;
            for (int k = 0; k < span; k++) { a += level[i - 1 - k]; b += level[i + k]; }
            return Math.Abs(b - a) / span;
        }
        double average = deep.Average() + 1e-9;
        int bar = 0; double top = double.MinValue;
        for (int p = 0; p < 4; p++)
        {
            double s = 0, big = 0; int c = 0;
            for (int i = p; i < count; i += 4, c++) { s += deep[i] / average; big += Math.Pow(Change(i, 4), 2); }
            s = s / c + 5 * big / c;
            if (s > top) (top, bar) = (s, p);
        }
        int phrase = bar; top = double.MinValue;
        for (int p = bar; p < Math.Min(count, bar + 32); p += 4)
        {
            double s = 0; int c = 0;
            for (int i = p; i < count; i += 32, c++) s += Change(i, 8);
            // The first bar is a good guess when nothing speaks against it.
            s = s / Math.Max(1, c) + (p == bar ? 0.05 : 0);
            if (s > top) (top, phrase) = (s, p);
        }
        // Counting starts with the first phrase that has begun; what is before it has negative numbers.
        while (phrase >= 32) phrase -= 32;
        f.FirstBeat = f.TimeOf(phrase);
        if (f.Beats.Length > 0) f.Beats = f.Beats[phrase..];
    }

    // ---- key ----

    static void FindKey(Pcm p, SongFacts f, CancellationToken cancel)
    {
        const int size = 8192, every = 4;                                // 11 kHz, 1.3 Hz apart
        double rate = Rate / (double)every;
        int n = p.Frames / every;
        if (n < size) return;
        var mono = new float[n];
        for (int i = 0; i < n; i++) { int s = 0; for (int k = 0; k < every; k++) s += p.Data[(i * every + k) * 2] + p.Data[(i * every + k) * 2 + 1]; mono[i] = s / (65536f * every); }
        var window = new float[size];
        for (int i = 0; i < size; i++) window[i] = 0.5f - 0.5f * MathF.Cos(2 * MathF.PI * i / size);
        int hop = Math.Max(size / 2, n / 500);
        var fine = new double[120];                                      // ten parts per half tone, so that a song tuned a little off still counts
        int runs = (n - size) / hop + 1;
        Parallel.For(0, Math.Min(4, runs), new ParallelOptions { MaxDegreeOfParallelism = 4 }, () => new double[120], (part, _, mine) =>
        {
            var fft = new Fft(size);
            float[] re = new float[size], im = new float[size];
            var mag = new float[size / 2];
            for (int r = part; r < runs && !cancel.IsCancellationRequested; r += Math.Min(4, runs))
            {
                int at = r * hop;
                for (int i = 0; i < size; i++) (re[i], im[i]) = (mono[at + i] * window[i], 0);
                fft.Run(re, im);
                float total = 0;
                for (int k = 0; k < size / 2; k++) total += mag[k] = MathF.Sqrt(re[k] * re[k] + im[k] * im[k]);
                if (total < 1e-3) continue;
                var here = new double[120];
                double sum = 1e-9;
                for (int k = (int)(60 * size / rate); k < (int)(2000 * size / rate); k++)
                {
                    float m = mag[k];
                    if (m <= mag[k - 1] || m < mag[k + 1]) continue;      // only peaks are notes
                    // The top of the peak lies between the lines.
                    double d = (mag[k + 1] - mag[k - 1]) / (2 * (2 * m - mag[k - 1] - mag[k + 1]) + 1e-9), hz = (k + d) * rate / size;
                    double note = 12 * Math.Log2(hz / 261.6255653);
                    int cell = (int)Math.Floor(((note % 12 + 12) % 12) * 10) % 120;
                    // Deep notes carry the harmony; loud ones should not count for everything.
                    double weight = Math.Sqrt(m) * (hz < 300 ? 1.2 : hz > 1000 ? 0.6 : 1);
                    here[cell] += weight;
                    sum += weight;
                }
                for (int i = 0; i < 120; i++) mine[i] += here[i] / sum;
            }
            return mine;
        }, mine => { lock (fine) for (int i = 0; i < 120; i++) fine[i] += mine[i]; });
        cancel.ThrowIfCancellationRequested();

        int tune = 0; double most = -1;
        for (int t = -5; t < 5; t++)
        {
            double s = 0;
            for (int note = 0; note < 12; note++) for (int d = -1; d <= 1; d++) s += fine[((note * 10 + t + d) % 120 + 120) % 120];
            if (s > most) (most, tune) = (s, t);
        }
        var chroma = new double[12];
        for (int note = 0; note < 12; note++) for (int d = -3; d <= 3; d++) chroma[note] += fine[((note * 10 + tune + d) % 120 + 120) % 120];

        // How much each step of the scale is used in music written in major and in minor
        double[] major = [0.748, 0.060, 0.488, 0.082, 0.670, 0.460, 0.096, 0.715, 0.104, 0.366, 0.057, 0.400], minor = [0.712, 0.084, 0.474, 0.618, 0.049, 0.460, 0.105, 0.747, 0.404, 0.067, 0.133, 0.330];
        var all = new List<(double Fit, int Key, bool Minor)>();
        for (int k = 0; k < 12; k++) { all.Add((Fit(chroma, major, k), k, false)); all.Add((Fit(chroma, minor, k), k, true)); }
        var sorted = all.OrderByDescending(a => a.Fit).ToList();
        var (fit, key, isMinor) = sorted[0];
        if (fit < 0.35) return;
        // Clear when nothing but its close relatives fits as well
        double other = sorted.Skip(1).First(s => !Relative((key, isMinor), (s.Key, s.Minor))).Fit;
        (f.Key, f.Minor, f.KeyClarity) = (key, isMinor, Math.Clamp((fit - 0.35) * 0.7 + (fit - other) * 2.2, 0, 1));

        static bool Relative((int Key, bool Minor) a, (int Key, bool Minor) b) => !a.Minor && b.Minor && (a.Key + 9) % 12 == b.Key || a.Minor && !b.Minor && (a.Key + 3) % 12 == b.Key;
        static double Fit(double[] c, double[] profile, int shift)
        {
            double mc = c.Average(), mp = profile.Average(), a = 0, b = 0, d = 0;
            for (int i = 0; i < 12; i++) { double x = c[(i + shift) % 12] - mc, y = profile[i] - mp; a += x * y; b += x * x; d += y * y; }
            return a / Math.Sqrt(b * d + 1e-12);
        }
    }

    // ---- how it is built ----

    static void Build(Heard h, SongFacts f)
    {
        // Loudness per second, as the ear hears it, with some weight on the bass
        int per = 50, n = Math.Max(1, h.Count / per);
        var level = new double[n];
        for (int i = 0; i < n; i++) { double s = 0; for (int k = 0; k < per; k++) s += h.Power[i * per + k] + 0.6 * h.Low[i * per + k]; level[i] = 10 * Math.Log10(s / per + 1e-9); }
        double sec = per * Step;
        var sorted = level.Order().ToArray();
        double loud = sorted[(int)(n * 0.85)], limit = loud - 7;
        var calm = new double[n];
        for (int i = 0; i < n; i++) { double s = 0; int c = 0; for (int k = Math.Max(0, i - 3); k <= Math.Min(n - 1, i + 3); k++, c++) s += level[k]; calm[i] = s / c; }

        // Drums alone can be as loud as the whole band, so the middle, where voices and chords are, has to be there too.
        var body = new double[n];
        for (int i = 0; i < n; i++) { double s = 0; int c = 0; for (int k = Math.Max(0, (i - 3) * per); k < Math.Min(h.Count, (i + 4) * per); k++, c++) s += h.Middle[k]; body[i] = 10 * Math.Log10(s / c + 1e-9); }
        double usual = body.Order().ElementAt((int)(n * 0.7));
        bool Full(int i) => calm[i] > loud - 4.5 && body[i] > usual - 4;
        int first = Enumerable.Range(0, n).FirstOrDefault(Full, -1), last = Enumerable.Range(0, n).LastOrDefault(Full, -1);
        double length = f.End - f.Start;
        f.IntroEnd = first < 0 ? f.Start : Math.Clamp(first * sec, f.Start, f.Start + length * 0.4);
        f.OutroStart = last < 0 ? f.End : Math.Clamp((last + 1) * sec, f.End - length * 0.4, f.End);
        if (f.HasBeat)
        {
            // Both are where a bar begins.
            double Bar(double t) => f.TimeOf(Math.Round(f.BeatAt(t) / 4) * 4);
            f.IntroEnd = Math.Clamp(Bar(f.IntroEnd), f.Start, f.End);
            f.OutroStart = Math.Clamp(Bar(f.OutroStart), f.IntroEnd, f.End);
        }
        f.Quiet = [];
        for (int i = 0; i < n; i++)
        {
            if (calm[i] > limit || i * sec < f.Start || i * sec > f.End) continue;
            int j = i;
            while (j + 1 < n && calm[j + 1] <= limit) j++;
            if ((j - i + 1) * sec >= 3) f.Quiet.Add(new Span(i * sec, Math.Min(f.End, (j + 1) * sec)));
            i = j;
        }

        // The liveliest half minute
        int window = Math.Clamp((int)(32 / sec), 1, n);
        double run = 0, best = double.MinValue; int at = 0;
        for (int i = 0; i < n; i++)
        {
            run += level[i];
            if (i >= window) run -= level[i - window];
            // Not the very first or last seconds, and of two alike the first
            if (i >= window - 1 && run / window - (double)i / n * 0.3 is var v && v > best) (best, at) = (v, i - window + 1);
        }
        double start = Math.Clamp(at * sec, f.Start, f.End);
        if (f.HasBeat) start = Math.Clamp(f.TimeOf(Math.Round(f.BeatAt(start) / 16) * 16), f.Start, f.End);
        f.Best = new Span(start, Math.Min(f.End, start + window * sec));

        // Lively: loud, bright, busy and fast. The middle of the song counts, not a long intro.
        double bright = 0, busy = 0; int c2 = 0;
        for (int i = (int)(f.IntroEnd / Step); i < Math.Min(h.Count, (int)(f.OutroStart / Step)); i++, c2++) { bright += h.Bright[i]; busy += h.Onset[i]; }
        if (c2 == 0) c2 = 1;
        f.Brightness = Math.Clamp((bright / c2 - 700) / 2600, 0, 1);
        double noise = Math.Clamp((f.Loudness + 24) / 17, 0, 1), action = Math.Clamp((busy / c2 - 0.35) / 2.4, 0, 1), speed = f.HasBeat ? Math.Clamp((f.Bpm - 70) / 80, 0, 1) : 0.2;
        f.Energy = Math.Round(Math.Clamp(0.40 * noise + 0.22 * f.Brightness + 0.23 * action + 0.15 * speed * f.BeatClarity, 0, 1), 3);
    }

    // ---- singing ----

    /// <summary>
    /// A guess for songs without synced lyrics: a voice is in the middle between the speakers, between 300 Hz and 3.6 kHz, louder there than
    /// the rest, and goes up and down with the syllables. A guitar solo in the middle fools it.
    /// </summary>
    static void FindVoice(Heard h, SongFacts f)
    {
        int per = 100, n = h.Count / per;
        if (n < 8) return;
        var likely = new double[n];
        for (int s = 0; s < n; s++)
        {
            double middle = 0, all = 0, part = 0, mean = 0, move = 0;
            for (int i = s * per; i < (s + 1) * per; i++) { middle += h.Middle[i]; all += h.Power[i]; part += h.MidPart[i]; mean += Math.Sqrt(h.Middle[i]); }
            mean /= per;
            for (int i = s * per + 6; i < (s + 1) * per; i++) move += Math.Abs(Math.Sqrt(h.Middle[i]) - Math.Sqrt(h.Middle[i - 6]));
            if (all < 1e-6) continue;
            likely[s] = Math.Sqrt(middle / all) * Math.Clamp(part / per, 0, 1) * Math.Clamp(move / per / (mean + 1e-9) * 2.2, 0, 1);
        }
        var even = new double[n];
        for (int i = 0; i < n; i++) even[i] = (likely[Math.Max(0, i - 1)] + 2 * likely[i] + likely[Math.Min(n - 1, i + 1)]) / 4;
        var sorted = even.Order().ToArray();
        double low = sorted[(int)(n * 0.1)], high = sorted[(int)(n * 0.9)];

        f.VoiceFrom = VoiceSource.Estimate;
        f.Voice = [];
        if (high < 0.16) return;                                         // nothing in this song sounds like a voice
        double limit = Math.Max(0.10, low + (high - low) * 0.42);
        for (int i = 0; i < n; i++)
        {
            if (even[i] < limit) continue;
            int j = i;
            while (j + 1 < n && (even[j + 1] >= limit || j + 2 < n && even[j + 2] >= limit)) j++;
            if (j > i) f.Voice.Add(new Span(i, j + 1));
            i = j;
        }
    }

    // ---- pictures ----

    /// <summary>Columns of three bytes: how strong the deep, middle and high sounds are there.</summary>
    public static byte[] Shape(Pcm p, int columns)
    {
        var shape = new byte[columns * 3];
        int cores = Math.Clamp(Environment.ProcessorCount / 4, 1, 4);
        Parallel.For(0, columns, new ParallelOptions { MaxDegreeOfParallelism = cores }, c =>
        {
            int from = (int)((long)p.Frames * c / columns), to = (int)((long)p.Frames * (c + 1) / columns);
            Column(p, from, to, shape.AsSpan(c * 3, 3));
        });
        return shape;
    }

    /// <summary>The same with a fixed number of columns per second, for the moving picture of a deck.</summary>
    public static byte[] Detail(Pcm p, int perSecond) => Shape(p, Math.Max(1, (int)(p.Seconds * perSecond)));

    static void Column(Pcm p, int from, int to, Span<byte> into)
    {
        double low = 0, wide = 0, peakLow = 0, peakMid = 0, peakHigh = 0;
        // The filters need a moment to settle.
        for (int i = Math.Max(0, from - 900); i < to; i++)
        {
            double x = (p.Data[i * 2] + p.Data[i * 2 + 1]) / 65536.0;
            low += (x - low) * 0.026;                                    // 180 Hz
            wide += (x - wide) * 0.30;                                   // 2.5 kHz
            if (i < from) continue;
            (peakLow, peakMid, peakHigh) = (Math.Max(peakLow, Math.Abs(low)), Math.Max(peakMid, Math.Abs(wide - low)), Math.Max(peakHigh, Math.Abs(x - wide)));
        }
        into[0] = (byte)Math.Min(255, peakLow * 330);
        into[1] = (byte)Math.Min(255, peakMid * 300);
        into[2] = (byte)Math.Min(255, peakHigh * 330);
    }
}
