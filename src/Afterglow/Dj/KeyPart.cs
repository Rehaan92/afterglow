using Afterglow.Core;

namespace Afterglow.Dj;

/// <summary>
/// Finds the part of a song that people wait for. It only reads the times and the lines of the lyrics: a chorus is what comes back. The
/// sound itself is never looked at.
/// </summary>
public static class KeyPart
{
    /// <summary>A chorus and what belongs to it.</summary>
    const double Window = 28;
    /// <summary>Without lyrics: where the first chorus usually is.</summary>
    const double Usual = 0.3;
    /// <summary>A breath before the first word.</summary>
    const double Breath = 1.2;

    static string Plain(LyricLine l) => string.Concat(SpotifyDj.Plain(string.Concat(l.Words.Select(w => w.Text))).Where(char.IsLetterOrDigit));

    /// <returns>Where it begins, and whether the lyrics told that.</returns>
    public static (double Start, KeyFrom From) Find(IReadOnlyList<LyricLine>? lines, double duration)
    {
        double latest = duration > 0 ? Math.Max(0, duration - Window - 4) : 0, usual = Math.Min(Usual * duration, latest);
        if (lines is null || lines.Count < 6) return (usual, KeyFrom.Guess);
        var words = lines.Select(Plain).ToArray();
        var often = words.Where(w => w.Length > 3).GroupBy(w => w).ToDictionary(g => g.Key, g => g.Count());
        double Worth(int i) => often.GetValueOrDefault(words[i]) switch { 0 or 1 => 0.1, 2 => 0.85, _ => 1 };
        double Score(int from)
        {
            double sum = 0, end = lines[from].Start + Window;
            for (int i = from; i < lines.Count && lines[i].Start < end; i++) sum += Worth(i) * Math.Min(6, Math.Min(end, lines[i].End) - lines[i].Start);
            return sum / Window;
        }
        var able = Enumerable.Range(0, lines.Count).Where(i => duration <= 0 || lines[i].Start - Breath <= latest).Select(i => (Line: i, Score: Score(i))).ToList();
        if (able.Count == 0) return (usual, KeyFrom.Guess);
        double best = able.Max(a => a.Score);
        // Nothing comes back: the first line after the usual place, so that at least no word is cut in two.
        int at = best < 0.4 ? able.FindIndex(a => lines[a.Line].Start >= usual) is var u and >= 0 ? able[u].Line : able[^1].Line : able.First(a => a.Score >= best * 0.93 && Worth(a.Line) > 0.5).Line;
        double breath = at > 0 ? Math.Clamp(lines[at].Start - lines[at - 1].Words[^1].End, 0.25, Breath) : Breath;
        return (Math.Max(0, lines[at].Start - breath), KeyFrom.Lyrics);
    }

    /// <summary>Where to stop: after about this long, between two lines.</summary>
    public static double End(IReadOnlyList<LyricLine>? lines, double start, double length, double duration)
    {
        double want = start + length, last = duration > 0 ? duration - 1.2 : double.PositiveInfinity, end = want;
        if (lines is not null)
            for (int i = 0; i + 1 < lines.Count; i++)
            {
                double sung = lines[i].Words[^1].End, next = lines[i + 1].Start;
                if (next < want - 2) continue;
                if (next > want + 10) { if (sung < want) end = want; break; }
                end = Math.Max(want - 2, next - Math.Min(0.3, Math.Max(0, next - sung)));
                break;
            }
        return Math.Max(start + 1, Math.Min(end, last));
    }
}
