using System.Diagnostics;
using System.IO;
using Afterglow.Core;
using Afterglow.Dj;

/// <summary>AI DJ Mode without speakers: the sound is worked out in memory and looked at there.</summary>
static partial class DjChecks
{
    static double Off(double beats) => Math.Abs(beats - Math.Round(beats));

    /// <summary>Does the scan find what was put into the made-up songs?</summary>
    public static void Scan(Action<string, bool, string> check)
    {
        var songs = new List<MadeSong>(MadeSong.Mixed) { new("Six Eight", "Checks", 74, 1, true, 40, 0.5, 0.6, Seed: 21), new("Hall Take", "Checks", 116, 11, true, 56, 0.6, 0.2, Wander: 0.03, Seed: 22) };
        var notes = new string[songs.Count];
        int speed = 0, beat = 0, bar = 0, key = 0, near = 0, wheel = 0, built = 0; double voice = 0, asked = 0;
        var watch = Stopwatch.StartNew();
        var made = new (Pcm Pcm, SongFacts Facts, double Took)[songs.Count];
        Parallel.For(0, songs.Count, new ParallelOptions { MaxDegreeOfParallelism = 5 }, i => { var p = songs[i].Make(); var w = Stopwatch.StartNew(); made[i] = (p, Analyzer.Run(p), w.Elapsed.TotalSeconds); });
        for (int i = 0; i < songs.Count; i++)
        {
            var (s, f) = (songs[i], made[i].Facts);
            double r = f.Bpm / s.Bpm; bool octave = Math.Abs(r - 2) < 0.003 || Math.Abs(r - 0.5) < 0.001;
            // Double or half the speed is the same beat to a DJ.
            bool right = octave || Math.Abs(r - 1) < 0.0012 || s.Wander > 0 && Math.Abs(r - 1) < 0.035;
            // How far the found beats are from the real ones, and whether bars begin where they should
            double worst = 0, barOff = 0;
            if (f.HasBeat && s.Wander == 0) for (int b = 4; b < s.Bars * 4 - 4; b += 5) worst = Math.Max(worst, Off(f.BeatAt(s.Lead + b * s.Beat) * (octave ? 1 : 1)) * f.Beat * 1000);
            if (f.HasBeat) barOff = Off(f.BeatAt(s.Lead) / 4) * 4;
            double hit = 0; foreach (var v in s.Voice) hit += f.Sung(v.From, v.To);
            double sung = s.Voice.Sum(v => v.Length), wrong = f.Voice.Sum(v => v.Length) - hit;
            if (right) speed++; if (worst < 6) beat++; if (barOff < 0.1) bar++;
            bool keyRight = f.Key == s.Key && f.Minor == s.Minor, related = keyRight || f.Key == (s.Minor ? (s.Key + 3) % 12 : (s.Key + 9) % 12) && f.Minor != s.Minor;
            if (keyRight) key++; if (related) near++;
            if (Keys.Match(new SongFacts { Key = s.Key, Minor = s.Minor, KeyClarity = 1 }, new SongFacts { Key = f.Key, Minor = f.Minor, KeyClarity = 1 }) > 0.6) wheel++;
            if (Math.Abs(f.IntroEnd - s.Lead - s.IntroBars * 4 * s.Beat) < 9 && Math.Abs(f.OutroStart - s.Lead - (s.Bars - s.OutroBars) * 4 * s.Beat) < 9) built++;
            if (s.Sings) { voice += hit - wrong; asked += sung; }
            notes[i] = $"{s.Title}: {s.Bpm} -> {f.Bpm:0.00} ({f.BeatClarity:0.00}), beats {worst:0.0} ms, bar {barOff:0.0}, {Keys.Name(s.Key, s.Minor)} -> {f.KeyName} {f.Camelot} ({f.KeyClarity:0.00}), energy {f.Energy:0.00} for {s.Lively}, {f.Loudness:0.0} LUFS, intro {s.Lead + s.IntroBars * 4 * s.Beat:0} -> {f.IntroEnd:0}, outro {s.Lead + (s.Bars - s.OutroBars) * 4 * s.Beat:0} -> {f.OutroStart:0}, quiet {string.Join(" ", f.Quiet.Select(q => $"{q.From:0}-{q.To:0}"))}, sung {sung:0}: found {hit:0} wrong {wrong:0}, {made[i].Took:0.0} s";
        }
        foreach (var n in notes) Console.WriteLine("       " + n);
        check("the speed is right", speed == songs.Count, $"{speed} of {songs.Count}");
        check("beats are found to a few thousandths of a second", beat >= songs.Count, $"{beat}");
        check("bars begin where they should", bar >= songs.Count - 1, $"{bar}");
        check("the key is right, or its close relative", near >= songs.Count - 2 && wheel == songs.Count, $"{key}, {near} with relatives, {wheel} with neighbours");
        check("most of the singing is guessed right without lyrics", voice / asked > 0.6, $"{voice / asked:0.00}");
        check("a song without singing is not guessed to be all singing", made[9].Facts.Voice.Sum(v => v.Length) < 20, $"{made[9].Facts.Voice.Sum(v => v.Length):0} s");
        check("intros and outros are found", built >= songs.Count - 2, $"{built} of {songs.Count}");
        check("livelier songs have more energy", made[4].Facts.Energy > made[0].Facts.Energy && made[0].Facts.Energy > made[2].Facts.Energy, "");
        check("the quieter song is measured as quieter", made[3].Facts.Loudness < made[0].Facts.Loudness - 5, "");
        check("a scan takes seconds", made.Max(m => m.Took) < 8, $"{made.Max(m => m.Took):0.0} s at most");

        // Songs without a beat: no wrong beat may be claimed
        var pads = new MadeSong("Drift", "Checks", 60, 4, false, 30, 0.1, Drums: false, Sings: false, Seed: 30).Make();
        var noise = new short[Pcm.Rate * 40 * 2]; var rnd = new Random(4); double low = 0;
        for (int i = 0; i < noise.Length; i++) { low = low * 0.98 + (rnd.NextDouble() - 0.5) * 0.2; noise[i] = (short)(low * 9000 * (1 + 0.5 * Math.Sin(i / 90000.0))); }
        var rain = Analyzer.Run(new Pcm(noise, noise.Length / 2));
        check("rain has no beat", !rain.HasBeat, $"{rain.Bpm:0.0}, {rain.BeatClarity:0.00}");
        var rubato = new short[Pcm.Rate * 60 * 2]; double when = 0.3;
        while (when < 58) { double hz = 220 * Math.Pow(2, rnd.Next(12) / 12.0); int a = (int)(when * Pcm.Rate); for (int i = 0; i < Pcm.Rate * 2 && a + i < rubato.Length / 2; i++) { double x = i / (double)Pcm.Rate; int v = (int)(6000 * Math.Exp(-x * 2) * Math.Min(1, x * 200) * Math.Sin(2 * Math.PI * hz * x)); rubato[(a + i) * 2] = (short)Math.Clamp(rubato[(a + i) * 2] + v, -32000, 32000); rubato[(a + i) * 2 + 1] = rubato[(a + i) * 2]; } when += 0.25 + rnd.NextDouble() * 1.4; }
        var free = Analyzer.Run(new Pcm(rubato, rubato.Length / 2));
        check("a free piano piece has no beat", !free.HasBeat, $"{free.Bpm:0.0}, {free.BeatClarity:0.00}");
        var pad = Analyzer.Run(pads);
        Console.WriteLine($"       slow chords with a plucked bass: {pad.Bpm:0.0} ({pad.BeatClarity:0.00})");
        foreach (double sec in new[] { 0.6, 2, 5 })
        {
            var tiny = new Pcm(made[0].Pcm.Data[..((int)(sec * Pcm.Rate) * 2)], (int)(sec * Pcm.Rate));
            var t = Analyzer.Run(tiny);
            check($"{sec} seconds of a song can be scanned", t.End > t.Start && t.End <= sec + 0.01, $"{t.Start:0.00}-{t.End:0.00}, {t.Bpm:0}");
        }
        var silent = Analyzer.Run(new Pcm(new short[Pcm.Rate * 6], Pcm.Rate * 3));
        check("silence can be scanned", !silent.HasBeat && double.IsFinite(silent.Loudness) && double.IsFinite(silent.Energy), "");
        Console.WriteLine($"       all of it took {watch.Elapsed.TotalSeconds:0.0} s");
    }
}
