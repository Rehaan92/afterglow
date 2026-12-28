using System.IO;
using System.Text;
using Afterglow.Dj;

/// <summary>Made-up songs whose speed, key and singing are known exactly. Everything in them is generated.</summary>
sealed record MadeSong(string Title, string Artist, double Bpm, int Key, bool Minor, int Bars, double Lively = 0.6, double Lead = 0, int IntroBars = 8, int OutroBars = 8, bool Drums = true, double Wander = 0, double Gain = 1, int Seed = 1, bool Sings = true)
{
    public double Beat => 60 / Bpm;
    public List<Span> Voice { get; } = [];
    public double Seconds { get; private set; }

    static readonly string Kept = Path.Combine(Path.GetTempPath(), "afterglow-checks");

    /// <summary>The same song is only worked out once; later checks find it in the temp folder.</summary>
    public Pcm Make()
    {
        string about = $"3|{Title}|{Bpm}|{Key}|{Minor}|{Bars}|{Lively}|{Lead}|{IntroBars}|{OutroBars}|{Drums}|{Wander}|{Gain}|{Seed}|{Sings}";
        string file = Path.Combine(Kept, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(about)))[..20]);
        try
        {
            if (File.Exists(file + ".pcm"))
            {
                var bytes = File.ReadAllBytes(file + ".pcm");
                var there = new short[bytes.Length / 2];
                Buffer.BlockCopy(bytes, 0, there, 0, bytes.Length);
                Voice.Clear();
                Voice.AddRange(System.Text.Json.JsonSerializer.Deserialize<List<Span>>(File.ReadAllText(file + ".json"))!);
                Seconds = there.Length / 2 / (double)Pcm.Rate;
                return new Pcm(there, there.Length / 2);
            }
        }
        catch (IOException) { }
        var p = Work();
        Directory.CreateDirectory(Kept);
        string part = file + ".new" + Environment.ProcessId + "-" + Environment.CurrentManagedThreadId;
        File.WriteAllText(file + ".json", System.Text.Json.JsonSerializer.Serialize(Voice));
        File.WriteAllBytes(part, System.Runtime.InteropServices.MemoryMarshal.AsBytes(p.Data.AsSpan(0, p.Frames * 2)).ToArray());
        File.Move(part, file + ".pcm", true);
        return p;
    }

    Pcm Work()
    {
        Voice.Clear();
        const int rate = Pcm.Rate;
        var r = new Random(Seed);
        int beats = Bars * 4;
        // The times of the beats, with a speed that may wander like that of a live band
        var at = new double[beats + 5];
        at[0] = Lead;
        for (int i = 1; i < at.Length; i++) at[i] = at[i - 1] + Beat * (1 + Wander * Math.Sin(i * 0.09));
        Seconds = at[beats] + 0.4;
        int n = (int)(Seconds * rate);
        float[] l = new float[n], rr = new float[n];
        void Add(double t, double length, Func<double, double> wave, double pan = 0)
        {
            int from = (int)Math.Round(t * rate), count = (int)(length * rate);
            for (int i = Math.Max(0, -from); i < count && from + i < n; i++) { float v = (float)wave(i / (double)rate); l[from + i] += v * (float)(1 - Math.Max(0, pan)); rr[from + i] += v * (float)(1 + Math.Min(0, pan)); }
        }
        double Hz(int note) => 440 * Math.Pow(2, (note - 69) / 12.0);
        int[] scale = Minor ? [0, 2, 3, 5, 7, 8, 10] : [0, 2, 4, 5, 7, 9, 11];
        // Chords on the first, sixth, fourth and fifth step (first, sixth, third and seventh in minor)
        int[] steps = Minor ? [0, 5, 2, 6] : [0, 5, 3, 4];
        int Note(int step, int octave) => 12 * (octave + 1) + Key + scale[(step % 7 + 7) % 7] + 12 * (int)Math.Floor(step / 7.0);

        for (int b = 0; b < beats; b++)
        {
            int bar = b / 4, inBar = b % 4;
            double t = at[b], beat = at[b + 1] - t;
            bool body = bar >= IntroBars && bar < Bars - OutroBars, calm = body && Bars >= 48 && (bar - IntroBars) % 32 is >= 24 and < 28;
            if (Drums && !calm)
            {
                double kick = 0.75;
                Add(t, 0.28, x => kick * Math.Exp(-x * 13) * Math.Sin(2 * Math.PI * (48 * x + 5.5 * (1 - Math.Exp(-x * 45)))));
                if (inBar is 1 or 3) { var noise = new Random(b); double last = 0; Add(t, 0.18, x => { double w = noise.NextDouble() * 2 - 1; last = last * 0.4 + w * 0.6; return 0.30 * Math.Exp(-x * 22) * last + 0.18 * Math.Exp(-x * 25) * Math.Sin(2 * Math.PI * 190 * x); }); }
                if (Lively > 0.3) for (int e = 0; e < (Lively > 0.7 ? 4 : 2); e++) { var noise = new Random(b * 7 + e); double prev = 0; Add(t + beat * e / (Lively > 0.7 ? 4 : 2), 0.05, x => { double w = noise.NextDouble() * 2 - 1, high = w - prev; prev = w; return 0.09 * Lively * Math.Exp(-x * 70) * high; }, 0.3); }
            }
            int root = steps[bar % 4];
            if (body && !calm || !Drums) if (inBar is 0 or 2 || Lively > 0.6) { double hz = Hz(Note(root, 2)); Add(t, beat * 0.9, x => 0.22 * Math.Min(1, x * 200) * Math.Exp(-x * 2.5) * (Math.Sin(2 * Math.PI * hz * x) + 0.35 * Math.Sin(4 * Math.PI * hz * x))); }
            if (inBar == 0)
            {
                double loud = (body ? 0.075 : 0.045) * (calm ? 0.5 : 1), length = at[b + 4 < at.Length ? b + 4 : b + 1] - t;
                foreach (int k in new[] { 0, 2, 4 })
                {
                    double hz = Hz(Note(root + k, 4)), side = (k - 2) * 0.35;
                    Add(t, length, x => { double a = loud * Math.Min(1, x * 8) * Math.Min(1, (length - x) * 8), s = 0; for (int o = 1; o <= 4; o++) s += Math.Sin(2 * Math.PI * hz * o * x + o) / (o * o); return a * s; }, side);
                }
            }
            // Singing: syllables in the middle, eight bars on and four bars off
            if (Sings && body && (bar - IntroBars) % 12 < 8 && bar < Bars - OutroBars - 1)
            {
                if (inBar == 0 && (bar - IntroBars) % 12 == 0) Voice.Add(new Span(t, t));
                Voice[^1] = Voice[^1] with { To = at[b + 1] };
                for (int e = 0; e < 2; e++)
                {
                    double hz = Hz(Note(root + r.Next(0, 5), 4)), long_ = beat * 0.42, form = 500 + r.Next(5) * 150;
                    Add(t + beat * e / 2, long_, x =>
                    {
                        double env = Math.Min(1, x * 40) * Math.Min(1, (long_ - x) * 25), s = 0, vib = 0.02 * Math.Sin(2 * Math.PI * 5.5 * x);
                        for (int o = 1; o <= 12; o++) { double f = hz * o; s += Math.Sin(2 * Math.PI * f * x + vib * o * 4) * (0.15 + Math.Exp(-Math.Pow((f - form) / 260, 2)) + 0.6 * Math.Exp(-Math.Pow((f - 2400) / 500, 2))) / Math.Sqrt(o); }
                        return 0.13 * env * s;
                    });
                }
            }
        }
        float peak = 0;
        for (int i = 0; i < n; i++) peak = Math.Max(peak, Math.Max(Math.Abs(l[i]), Math.Abs(rr[i])));
        var data = new short[n * 2];
        for (int i = 0; i < n; i++) { data[i * 2] = (short)(l[i] / peak * 30000 * Gain); data[i * 2 + 1] = (short)(rr[i] / peak * 30000 * Gain); }
        return new Pcm(data, n);
    }

    /// <summary>Lyrics that fit the made-up singing, one line for every two bars.</summary>
    public string Lrc()
    {
        var s = new StringBuilder();
        string Stamp(double t) => $"[{(int)(t / 60):00}:{(t % 60).ToString("00.00", System.Globalization.CultureInfo.InvariantCulture)}]";
        int line = 0;
        foreach (var v in Voice)
        {
            for (double t = v.From; t < v.To - Beat * 4; t += Beat * 8) s.Append($"{Stamp(t)}{Title} line number {++line} is a test\n");
            s.Append(Stamp(v.To) + "\n");
        }
        return s.ToString();
    }

    static void Info(BinaryWriter w, string id, string text) { var b = Encoding.UTF8.GetBytes(text + "\0"); w.Write(Encoding.ASCII.GetBytes(id)); w.Write(b.Length); w.Write(b); if (b.Length % 2 == 1) w.Write((byte)0); }

    public static void Wav(string file, Pcm p, string title, string artist)
    {
        using var w = new BinaryWriter(File.Create(file));
        var info = new MemoryStream();
        var iw = new BinaryWriter(info);
        iw.Write("INFO"u8); Info(iw, "INAM", title); Info(iw, "IART", artist); Info(iw, "IPRD", "Checks");
        int bytes = p.Frames * 4;
        w.Write("RIFF"u8); w.Write(36 + bytes + 8 + (int)info.Length); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)2);
        w.Write(Pcm.Rate); w.Write(Pcm.Rate * 4); w.Write((short)4); w.Write((short)16);
        w.Write("LIST"u8); w.Write((int)info.Length); w.Write(info.ToArray());
        w.Write("data"u8); w.Write(bytes);
        w.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(p.Data.AsSpan(0, p.Frames * 2)));
    }

    /// <summary>Songs of all kinds for a set.</summary>
    public static MadeSong[] Mixed =>
    [
        new("Copper Sky", "Tin Harbour", 120, 9, true, 56, 0.6, 0.21, Seed: 1), new("Paper Engine", "Mira Vale", 124, 4, true, 56, 0.8, 0.05, Seed: 2), new("Slow Lantern", "Tin Harbour", 86, 0, false, 40, 0.25, 0.4, Seed: 3),
        new("Night Bus", "Odd Street", 122.5, 9, true, 56, 0.7, 0, Seed: 4, Gain: 0.4), new("Glass Runner", "Mira Vale", 172, 7, false, 80, 0.95, 0.12, Seed: 5), new("Harbour Bell", "Low Choir", 95, 5, false, 48, 0.4, 0.3, Seed: 6),
        new("Velvet Clock", "Odd Street", 128, 2, true, 64, 0.85, 0.02, Seed: 7), new("Tall Grass", "Low Choir", 103.7, 10, false, 48, 0.5, 0.17, Seed: 8), new("Red Antenna", "Pale Motor", 140, 6, true, 64, 0.9, 0.08, Seed: 9),
        new("Quiet Machine", "Pale Motor", 118, 3, false, 48, 0.55, 0.33, Seed: 10, Sings: false),
    ];
}
