using System.Diagnostics;
using Afterglow.Core;
using Afterglow.Dj;

/// <summary>The mixer: every transition between songs of all kinds, worked out in memory.</summary>
static partial class DjChecks
{
    static readonly Dictionary<string, LoadedSong> Loaded = [];

    /// <summary>A made-up song as the app would have it: scanned, with its lyrics.</summary>
    static LoadedSong Get(MadeSong s, bool lyrics = true)
    {
        lock (Loaded) if (Loaded.TryGetValue(s.Title + lyrics, out var there)) return there;
        var pcm = s.Make();
        var facts = Analyzer.Run(pcm);
        string? lrc = lyrics && s.Sings ? s.Lrc() : null;
        var words = LyricsTimeline.FromLrc(lrc, pcm.Seconds);
        if (words is not null) facts.SetLyrics(words);
        var l = new LoadedSong(new DjSong { Id = s.Title, Title = s.Title, Artist = s.Artist, Path = s.Title + ".wav", Facts = facts }, pcm, facts) { Lrc = lrc, Lyrics = words };
        lock (Loaded) return Loaded[s.Title + lyrics] = l;
    }

    static MadeSong Named(string title) => MadeSong.Mixed.First(s => s.Title == title);

    /// <summary>Smooth, deep tones in which every click stands out.</summary>
    static LoadedSong Tone(string name, double hz, double seconds, double bpm)
    {
        int n = (int)(seconds * Pcm.Rate);
        var d = new short[n * 2];
        for (int i = 0; i < n; i++) { double t = i / (double)Pcm.Rate, v = 0.5 * Math.Sin(2 * Math.PI * hz * t) + 0.25 * Math.Sin(2 * Math.PI * hz * 2.5 * t + 1), fade = Math.Min(1, Math.Min(t / 0.05, (seconds - t) / 0.05)); d[i * 2] = (short)(v * fade * 14000); d[i * 2 + 1] = (short)(v * fade * 13000); }
        var f = new SongFacts { Version = 1, Duration = seconds, Start = 0, End = seconds, Bpm = bpm, BeatClarity = 1, FirstBeat = 0, Energy = 0.5, Loudness = -14, Peak = 0.4, IntroEnd = 8, OutroStart = seconds - 8, Key = 0, KeyClarity = 1, Best = new Span(seconds / 3, seconds * 2 / 3) };
        return new LoadedSong(new DjSong { Id = name, Title = name, Artist = name, Facts = f }, new Pcm(d, n), f);
    }

    static float[] Play(Mixer m, double seconds, Action<double, float[]>? each = null)
    {
        int block = 480, blocks = (int)(seconds * Pcm.Rate / block);
        var all = new float[blocks * block * 2];
        for (int i = 0; i < blocks; i++) { var b = all.AsSpan(i * block * 2, block * 2); m.Render(b); each?.Invoke(i * block / (double)Pcm.Rate, all); }
        return all;
    }

    /// <summary>The largest jump from one sample to the next that the samples before do not explain.</summary>
    static (double Worst, double At) Jump(float[] x, double from = 0)
    {
        double worst = 0; int at = 0;
        for (int i = Math.Max(4, (int)(from * Pcm.Rate) * 2); i < x.Length; i++) { double d = Math.Abs(x[i] - 2.0 * x[i - 2] + x[i - 4]); if (d > worst) (worst, at) = (d, i / 2); }
        return (worst, at / (double)Pcm.Rate);
    }

    static double Quietest(float[] x, double from, double to, double window = 0.12)
    {
        int w = (int)(window * Pcm.Rate), a = (int)(from * Pcm.Rate), b = Math.Min(x.Length / 2, (int)(to * Pcm.Rate));
        double least = 1;
        for (int s = a; s + w <= b; s += w / 2) { double e = 0; for (int i = s; i < s + w; i++) e += x[i * 2] * x[i * 2] + x[i * 2 + 1] * x[i * 2 + 1]; least = Math.Min(least, Math.Sqrt(e / w / 2)); }
        return least;
    }

    /// <summary>No click anywhere: speed changes, all transitions, pausing, skipping and moving the controls.</summary>
    public static void Smooth(Action<string, bool, string> check)
    {
        // The steepest curve that these tones have themselves
        double limit = 0.5 * 28000 / 32768 * Math.Pow(2 * Math.PI * 275 * 1.0 / Pcm.Rate, 2) * 6;
        LoadedSong a = Tone("a", 110, 60, 120), b = Tone("b", 82, 60, 124), c = Tone("c", 97, 60, 90);
        foreach (double rate in new[] { 1, 1.0005, 0.94, 0.97, 1.03, 1.06 })
        {
            var s = new Stretch(a.Pcm) { Rate = rate };
            s.Jump(4410, false);
            var x = new float[Pcm.Rate * 20 * 2];
            for (int i = 0; i < x.Length; i += 256) s.Read(x.AsSpan(i, Math.Min(256, x.Length - i)), Math.Min(256, x.Length - i) / 2);
            // The pitch: count how often the deepest tone passes zero upwards after smoothing
            double lp = 0; int turns = 0; double last = 0;
            for (int i = 0; i < x.Length; i += 2) { lp += (x[i] - lp) * 0.012; if (last < 0 && lp >= 0) turns++; last = lp; }
            var j = Jump(x, 0.01);
            check($"at {rate:0.0000} of its speed: same pitch, no click", j.Worst < limit && Math.Abs(turns / 20.0 - 110) < 1.2 && Math.Abs((s.Position - 4410) / Pcm.Rate - 20 * rate) < 0.001, $"{turns / 20.0:0.0} Hz, {j.Worst:0.00000} at {j.At:0.00} of {limit:0.00000}");
        }
        foreach (var kind in Enum.GetValues<TransitionKind>())
            foreach (var (to, what) in new[] { (b, "fits"), (c, "does not fit") })
            {
                var m = new Mixer();
                m.Load(0, a); m.Load(1, to);
                m.Start(0, 30);
                var p = Planner.Plan(a, to, 30, 1, new MixWish(kind, 8, 0.9));
                m.Arm(p with { StartA = 34 });
                var x = Play(m, 4 + p.Seconds + 6);
                var j = Jump(x);
                var now = m.Now;
                check($"{kind.Name()}, a song that {what}: no click, no gap", j.Worst < limit * (p.Kind == TransitionKind.FilterSweep ? 1.6 : 1) && now.Main == 1 && !now.PlayingA && Quietest(x, 0.05, 9e9) > (p.LoopBeats > 0 ? 0.004 : 0.03), $"as {p.Kind.Name()}, {j.Worst:0.00000} at {j.At:0.00}, quietest {Quietest(x, 0.05, 9e9):0.000}");
            }
        {
            var m = new Mixer();
            m.Load(0, a); m.Load(1, b); m.Start(0, 5);
            int byHand = -1;
            var x = Play(m, 16, (t, _) =>
            {
                if (Math.Abs(t - 8) < 0.00545) byHand = m.Now.Main;
                bool Is(double s) => Math.Abs(t - s) < 0.00545;
                if (Is(1)) m.Paused = true; if (Is(2)) m.Paused = false;
                if (Is(3)) m.Seek(30);
                if (Is(4)) m.Volume = 0.3; if (Is(5)) m.Volume = 1;
                if (Is(6)) m.SetKnobs(0, k => k with { Low = 0 }); if (Is(6.5)) m.SetKnobs(0, k => k with { Low = 1, Mid = 0.2 });
                if (Is(7)) m.SetCross(1); if (Is(9)) m.HandBack();
                if (Is(10)) { m.Load(0, c); m.Arm(MixPlan.Straight(b, c, m.Now.PosB + 1) with { Kind = TransitionKind.SmoothFade, Beats = 16, Main = 8, BeatA = 0.5 }); }
                if (Is(12)) m.Rush(0.2);
            });
            var j = Jump(x);
            // The volume and the pause are fades, which are steeper than the tones but still soft.
            check("pause, seek, volume, tone, crossfader and a skip in the middle of a change: no click", j.Worst < limit * 1.5 && m.Now.Main == 0, $"{j.Worst:0.00000} at {j.At:0.00}");
            check("moving the crossfader starts the other song on the next beat", byHand == 1 && Quietest(x, 6.6, 8) > 0.02, $"{Quietest(x, 6.6, 8):0.000}");
            foreach (var (back, name) in new[] { (false, "given back in the middle"), (true, "moved back again") })
            {
                m = new Mixer();
                m.Load(0, a); m.Load(1, b); m.Start(0, 5);
                int middle = -1;
                var y = Play(m, 8, (t, _) =>
                {
                    bool Is(double s) => Math.Abs(t - s) < 0.00545;
                    if (t is > 1 and < 3) m.SetCross((t - 1) * 0.35);
                    if (Is(3.5)) middle = m.Now.Main;
                    if (Is(4)) { if (back) m.SetCross(0); else m.HandBack(); }
                });
                var jy = Jump(y);
                var end = m.Now;
                check($"a change by hand, {name}", middle == 1 && !m.Mixing && end.Main == (back ? 0 : 1) && end.PlayingA == back && end.PlayingB != back && jy.Worst < limit * 1.5 && Quietest(y, 0.1, 8) > 0.03, $"{middle}, {end.Main}, {jy.Worst:0.0000} at {jy.At:0.00}, {Quietest(y, 0.1, 8):0.000}");
            }
            check("a pause is silent and the song waits", Quietest(x, 1.2, 1.9) < 1e-6, "");
        }
    }

    public static void Mix(Action<string, bool, string> check)
    {
        var watch = Stopwatch.StartNew();
        var all = MadeSong.Mixed;
        Parallel.ForEach(all, new ParallelOptions { MaxDegreeOfParallelism = 5 }, s => Get(s));
        Console.WriteLine($"       songs ready after {watch.Elapsed.TotalSeconds:0.0} s");
        var pairs = new (string A, string B, bool Fits)[] { ("Copper Sky", "Paper Engine", true), ("Paper Engine", "Velvet Clock", true), ("Slow Lantern", "Glass Runner", true), ("Red Antenna", "Harbour Bell", false), ("Night Bus", "Tall Grass", false), ("Velvet Clock", "Red Antenna", true), ("Tall Grass", "Quiet Machine", false) };
        var results = new List<string>();
        int clash = 0, bass = 0, gaps = 0, loud = 0, apart = 0, wrong = 0, late = 0, phrase = 0, count = 0, synced = 0;
        Parallel.ForEach(from p in pairs from k in Enum.GetValues<TransitionKind>() from n in new[] { 8, 32 } select (p, k, n), new ParallelOptions { MaxDegreeOfParallelism = 5 }, job =>
        {
            var ((an, bn, fits), kind, beats) = job;
            LoadedSong a = Get(Named(an)), b = Get(Named(bn));
            var p = Planner.Plan(a, b, 40, 1, new MixWish(kind, beats, 0.5));
            bool rightKind = kind == TransitionKind.Auto || p.Kind == kind || !fits && p.Kind is TransitionKind.EchoOut or TransitionKind.SmoothFade;
            var m = new Mixer();
            m.Load(0, a); m.Load(1, b);
            m.Start(0, Math.Min(p.StartA, p.RateA != 1 ? p.RampFrom : p.StartA) - 4);
            m.Arm(p);
            double before = m.Now.PosA, worst = 0, worstRate = 0, both = 0, handed = -1; float peak = 0;
            // The bass that is let through on both sides at once
            var x = Play(m, 4 + p.Seconds + (p.RateA != 1 ? 14.5 : 0) + 8, (t, _) =>
            {
                var s = m.Now;
                foreach (var r in new[] { s.RateA, s.RateB }) worstRate = Math.Max(worstRate, Math.Abs(r - 1));
                if (handed < 0 && s.Main == 1) handed = t;
                if (s.Beats < 0 || !s.PlayingA || !s.PlayingB) return;
                double la = Math.Cos(s.Cross * Math.PI / 2) * s.A.Low * s.A.Volume, lb = Math.Sin(s.Cross * Math.PI / 2) * s.B.Low * s.B.Volume;
                if (Math.Min(la, lb) > 0.36) both += 480.0 / Pcm.Rate;
                if (p.Synced && p.LoopBeats == 0)
                {
                    double beatA = a.Facts.BeatAt(s.PosA), beatB = b.Facts.BeatAt(s.PosB) * p.Fold, d = beatA - beatB;
                    worst = Math.Max(worst, Math.Abs(d - Math.Round(d)) * a.Facts.Beat * 1000);
                }
            });
            foreach (float v in x) peak = Math.Max(peak, Math.Abs(v));
            double quiet = Quietest(x, 0.1, 9e9), c = p.Clash(), k0 = a.Facts.BeatAt(p.StartA) / 8;
            lock (results)
            {
                count++;
                if (p.Synced) synced++;
                if (!rightKind) wrong++;
                if (c > 0.45) clash++;
                if (both > 0.35) bass++;
                if (quiet < 0.012) gaps++;
                if (peak > 0.97) loud++;
                if (worst > 9) apart++;
                if (m.Now.Main != 1 || handed < 0 || worstRate > 0.0601) late++;
                if (Math.Abs(k0 - Math.Round(k0)) < 0.02) phrase++;
                results.Add($"{an} to {bn}, {kind.Name()} {beats}: {p.Kind.Name()} {p.Beats:0} beats from {p.StartA:0.0} of {a.End:0.0} into {p.StartB:0.0}{(p.Synced ? $", same beat, {(p.RateA - 1) * 100:+0.0;-0.0;0}% and {(p.RateB - 1) * 100:+0.0;-0.0;0}%, {worst:0.0} ms apart" : "")}{(p.VoicesApart ? ", voices apart" : "")}, clash {c:0.0} s, two basses {both:0.0} s, quietest {quiet:0.000}, peak {peak:0.00}, fastest {worstRate * 100:0.0}%");
            }
        });
        results.Sort();
        foreach (var r in results) Console.WriteLine("       " + r);
        check("each transition is used as asked, and Echo Out or Smooth Fade when songs don't fit", wrong == 0, $"{wrong} of {count}, {synced} on one beat");
        check("the beats of both songs stay together", apart == 0 && synced > 40, $"{apart}");
        check("never two basses for more than a moment", bass == 0, $"{bass}");
        check("never two voices at once", clash == 0, $"{clash}");
        check("no gaps", gaps == 0, $"{gaps}");
        check("no peak above the limit", loud == 0, $"{loud}");
        check("never more than 6% faster or slower, and the new song always takes over", late == 0, $"{late}");
        check("changes begin with a phrase", phrase >= count - 4, $"{phrase} of {count}");
        Console.WriteLine($"       all of it took {watch.Elapsed.TotalSeconds:0.0} s");
    }
}
