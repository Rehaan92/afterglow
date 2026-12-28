using System.Text.Json.Serialization;
using Afterglow.Core;

namespace Afterglow.Dj;

/// <summary>A stretch of a song, in seconds.</summary>
public readonly record struct Span(double From, double To)
{
    [JsonIgnore] public double Length => To - From;
    public double Shared(Span o) => Math.Max(0, Math.Min(To, o.To) - Math.Max(From, o.From));
}

public enum VoiceSource { Unknown, Estimate, Lyrics }

/// <summary>What was found out about a song by listening to it once. Times are in seconds from the start of the file.</summary>
public sealed class SongFacts
{
    /// <summary>Raise this when songs have to be scanned again.</summary>
    public const int Latest = 1;
    public int Version { get; set; }

    public double Duration { get; set; }
    /// <summary>Where the sound really begins and ends, without the silence around it.</summary>
    public double Start { get; set; }
    public double End { get; set; }

    /// <summary>0 when there is no beat that others could be lined up with.</summary>
    public double Bpm { get; set; }
    /// <summary>0..1: how clearly the beat stands out.</summary>
    public double BeatClarity { get; set; }
    /// <summary>The time of one beat that begins a bar and a phrase. The others follow from the speed.</summary>
    public double FirstBeat { get; set; }
    /// <summary>For songs whose speed wanders: every beat, the first of which begins a bar. Empty when the speed is steady.</summary>
    public double[] Beats { get; set; } = [];
    /// <summary>The user has corrected the speed or tapped the beat.</summary>
    public bool ByHand { get; set; }

    /// <summary>0..11 from C, or -1 when unclear.</summary>
    public int Key { get; set; } = -1;
    public bool Minor { get; set; }
    /// <summary>0..1.</summary>
    public double KeyClarity { get; set; }

    /// <summary>0..1.</summary>
    public double Energy { get; set; }
    /// <summary>How loud it is overall, in LUFS, and its highest peak, 1 being the most a file can hold.</summary>
    public double Loudness { get; set; } = -14;
    public double Peak { get; set; } = 1;
    /// <summary>0 dark .. 1 bright.</summary>
    public double Brightness { get; set; }

    /// <summary>Where the song has got going, and from where it only runs out.</summary>
    public double IntroEnd { get; set; }
    public double OutroStart { get; set; }
    public List<Span> Quiet { get; set; } = [];
    /// <summary>The liveliest part, for highlights.</summary>
    public Span Best { get; set; }

    /// <summary>Where someone sings.</summary>
    public List<Span> Voice { get; set; } = [];
    public VoiceSource VoiceFrom { get; set; }

    /// <summary>The whole song as columns of three bytes: deep, middle and high.</summary>
    public byte[] Shape { get; set; } = [];

    [JsonIgnore] public bool HasBeat => Bpm > 0;
    [JsonIgnore] public double Beat => Bpm > 0 ? 60 / Bpm : 0.5;
    [JsonIgnore] public string KeyName => Key < 0 ? "?" : Keys.Name(Key, Minor);
    /// <summary>The key as DJs write it, such as 8A: neighbours on the wheel go together.</summary>
    [JsonIgnore] public string Camelot => Key < 0 ? "?" : Keys.Camelot(Key, Minor);

    /// <summary>The number of the beat at a time, with its fraction. Beat 0 begins a phrase; before it they are negative.</summary>
    public double BeatAt(double t)
    {
        var b = Beats;
        if (b.Length < 2) return (t - FirstBeat) / Beat;
        if (t <= b[0]) return (t - b[0]) / (b[1] - b[0]);
        if (t >= b[^1]) return b.Length - 1 + (t - b[^1]) / (b[^1] - b[^2]);
        int i = Array.BinarySearch(b, t);
        if (i < 0) i = ~i - 1;
        i = Math.Min(i, b.Length - 2);
        return i + (t - b[i]) / (b[i + 1] - b[i]);
    }

    public double TimeOf(double beat)
    {
        var b = Beats;
        if (b.Length < 2) return FirstBeat + beat * Beat;
        if (beat <= 0) return b[0] + beat * (b[1] - b[0]);
        if (beat >= b.Length - 1) return b[^1] + (beat - (b.Length - 1)) * (b[^1] - b[^2]);
        int i = (int)beat;
        return b[i] + (beat - i) * (b[i + 1] - b[i]);
    }

    /// <summary>The length of a beat around a time.</summary>
    public double BeatNear(double t)
    {
        if (Beats.Length < 2) return Beat;
        double at = BeatAt(t);
        return (TimeOf(at + 8) - TimeOf(at - 8)) / 16;
    }

    /// <summary>Seconds of singing within a stretch.</summary>
    public double Sung(double from, double to)
    {
        double sum = 0;
        foreach (var v in Voice) { if (v.From >= to) break; sum += v.Shared(new Span(from, to)); }
        return sum;
    }

    /// <summary>The words tell exactly where someone sings.</summary>
    public void SetLyrics(LyricsTimeline lyrics)
    {
        var all = new List<Span>();
        foreach (var line in lyrics.Lines)
        {
            double from = line.Words[0].Start - 0.15, to = Math.Min(line.End, line.Words[^1].End + 0.35);
            // Between two lines a singer only breathes.
            if (all.Count > 0 && from - all[^1].To < 1.2) all[^1] = all[^1] with { To = Math.Max(all[^1].To, to) }; else all.Add(new Span(from, to));
        }
        (Voice, VoiceFrom) = (all, VoiceSource.Lyrics);
    }

    /// <summary>A speed set by hand. The beats keep the place that fits the sound best.</summary>
    public void SetBeat(double bpm, double beat)
    {
        (Bpm, FirstBeat, Beats, ByHand, BeatClarity) = (Math.Clamp(bpm, 40, 240), beat, [], true, Math.Max(BeatClarity, 0.6));
    }

    public SongFacts Copy() => (SongFacts)MemberwiseClone();
}

public static class Keys
{
    static readonly string[] Names = ["C", "D\u266D", "D", "E\u266D", "E", "F", "F\u266F", "G", "A\u266D", "A", "B\u266D", "B"];
    public static string Name(int key, bool minor) => Names[key] + (minor ? " minor" : " major");
    /// <summary>1..12 on the wheel of fifths; a major key and its minor relative share a number.</summary>
    static int Number(int key, bool minor) { int major = minor ? (key + 3) % 12 : key; return (major * 7 + 7) % 12 + 1; }
    public static string Camelot(int key, bool minor) => Number(key, minor) + (minor ? "A" : "B");

    /// <summary>0..1: how well two songs sound together. 0.6 when a key is not known.</summary>
    /// <param name="shift">Half tones by which the first one is higher, because it plays at another speed; 0 here, since the pitch is kept.</param>
    public static double Match(SongFacts a, SongFacts b)
    {
        if (a.Key < 0 || b.Key < 0) return 0.6;
        int d = Math.Abs(Number(a.Key, a.Minor) - Number(b.Key, b.Minor));
        d = Math.Min(d, 12 - d);
        double m = (d, a.Minor == b.Minor) switch { (0, true) => 1, (0, false) => 0.92, (1, true) => 0.9, (1, false) => 0.62, (2, true) => 0.55, (2, false) => 0.35, (3, _) => 0.3, _ => 0.12 };
        // An unclear key counts for less.
        double sure = Math.Min(a.KeyClarity, b.KeyClarity);
        return 0.6 + (m - 0.6) * Math.Clamp(sure * 1.6, 0.25, 1);
    }
}

public static class Tempo
{
    /// <summary>The most a song may be sped up or slowed down.</summary>
    public const double Most = 0.06;

    /// <summary>What b has to be played at to run with a, choosing half or double time where that is closer. 1 means that they run together as they are.</summary>
    /// <param name="fold">How many beats of a pass for one of b: 0.5, 1 or 2.</param>
    public static double Ratio(double a, double b, out double fold)
    {
        (fold, double best) = (1, a / b);
        if (a <= 0 || b <= 0) return double.PositiveInfinity;
        foreach (double f in new[] { 0.5, 2 }) if (Math.Abs(Math.Log(a / b / f)) < Math.Abs(Math.Log(best))) (fold, best) = (f, a / b / f);
        return best;
    }
}
