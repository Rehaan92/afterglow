using System.Globalization;
using System.Text.RegularExpressions;

namespace Afterglow.Core;

public sealed record TimedWord(string Text, double Start, double End, bool SpaceBefore = true)
{
    /// <summary>Glyph from Segoe Fluent Icons / Segoe MDL2 Assets, or null.</summary>
    public string? Icon { get; init; }
}

public sealed record LyricLine(double Start, double End, IReadOnlyList<TimedWord> Words);

/// <summary>The few words that are on screen together.</summary>
public sealed record Phrase(double Start, double End, IReadOnlyList<TimedWord> Words);

public static partial class LrcParser
{
    [GeneratedRegex(@"\[(\d+):(\d{1,2})(?:[.:](\d{1,3}))?\]")] private static partial Regex LineTag();
    [GeneratedRegex(@"<(\d+):(\d{1,2})(?:[.:](\d{1,3}))?>")] private static partial Regex WordTag();
    [GeneratedRegex(@"^\s*\[offset:\s*([+-]?\d+)\s*\]", RegexOptions.IgnoreCase)] private static partial Regex OffsetTag();

    public static List<LyricLine> Parse(string lrc, double duration = 0)
    {
        double offset = 0;
        var raw = new List<(double Start, string Text)>();
        foreach (var row in lrc.Split('\n'))
        {
            if (OffsetTag().Match(row) is { Success: true } o)
            {
                offset = int.Parse(o.Groups[1].Value, CultureInfo.InvariantCulture) / 1000.0;
                continue;
            }
            // A line may carry several time tags at its start ("[00:10.00][01:10.00]text").
            int pos = 0;
            var stamps = new List<double>();
            string line = row.Trim();
            while (LineTag().Match(line, pos) is { Success: true } m && m.Index == pos)
            {
                stamps.Add(Seconds(m));
                pos = m.Index + m.Length;
                while (pos < line.Length && line[pos] == ' ') pos++;
            }
            foreach (var s in stamps) raw.Add((s, line[pos..].Trim()));
        }
        raw = raw.OrderBy(r => r.Start).ToList();

        var result = new List<LyricLine>();
        for (int i = 0; i < raw.Count; i++)
        {
            if (raw[i].Text.Length == 0) continue;       // blank line = the previous line ends here
            double start = raw[i].Start;
            double end = i + 1 < raw.Count ? raw[i + 1].Start : duration > start ? duration : start + 5;
            // A positive LRC offset means the lyrics should appear sooner.
            var words = WordTag().IsMatch(raw[i].Text)
                ? FromWordTags(raw[i].Text, start, end)
                : Estimate(raw[i].Text, start, end);
            if (words.Count == 0) continue;
            if (offset != 0)
                words = words.Select(w => w with { Start = w.Start - offset, End = w.End - offset }).ToList();
            result.Add(new LyricLine(start - offset, end - offset, words));
        }
        return result;
    }

    static double Seconds(Match m)
    {
        double s = int.Parse(m.Groups[1].Value) * 60 + int.Parse(m.Groups[2].Value);
        if (m.Groups[3].Success)
            s += double.Parse("0." + m.Groups[3].Value, CultureInfo.InvariantCulture);
        return s;
    }

    static List<TimedWord> FromWordTags(string text, double start, double end)
    {
        var tags = WordTag().Matches(text);
        var words = new List<TimedWord>();
        void Add(string part, double from, double to)
        {
            if (part.Trim().Length > 0) words.AddRange(Spread(Tokenize(part), from, Math.Max(from + 0.05, to)));
        }
        Add(text[..tags[0].Index], start, Seconds(tags[0]));
        for (int i = 0; i < tags.Count; i++)
        {
            int from = tags[i].Index + tags[i].Length;
            int to = i + 1 < tags.Count ? tags[i + 1].Index : text.Length;
            double s = Seconds(tags[i]);
            Add(text[from..to], s, i + 1 < tags.Count ? Seconds(tags[i + 1]) : Math.Min(end, s + 1.2));
        }
        return words;
    }

    /// <summary>Shares a line's time between its words by length, without stretching over long pauses.</summary>
    public static List<TimedWord> Estimate(string text, double start, double end)
    {
        var tokens = Tokenize(text);
        double natural = tokens.Sum(t => Weight(t.Text)) * 0.14 + 0.5;
        double span = Math.Min((end - start) * 0.94, natural);
        return Spread(tokens, start, start + Math.Max(0.1, span));
    }

    static double Weight(string w)
    {
        int n = 0;
        foreach (char c in w) if (char.IsLetterOrDigit(c)) n += IsCjk(c) ? 3 : 1;
        double pause = w[^1] is ',' or ';' or '.' or '!' or '?' ? 1.5 : 0;
        return Math.Max(1, n) + 1.5 + pause;
    }

    static List<TimedWord> Spread(List<(string Text, bool Space)> tokens, double start, double end)
    {
        double total = tokens.Sum(t => Weight(t.Text)), t = start;
        var words = new List<TimedWord>(tokens.Count);
        foreach (var (text, space) in tokens)
        {
            double next = t + (end - start) * Weight(text) / total;
            words.Add(new TimedWord(text, t, next, space));
            t = next;
        }
        return words;
    }

    static List<(string Text, bool Space)> Tokenize(string text)
    {
        var tokens = new List<(string, bool)>();
        foreach (var part in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.Length > 3 && part.Any(IsCjk))
            {
                // Chinese and Japanese lines have no spaces, so show them in short groups.
                for (int i = 0; i < part.Length; i += 3)
                    tokens.Add((part.Substring(i, Math.Min(3, part.Length - i)), i == 0));
            }
            else tokens.Add((part, true));
        }
        return tokens;
    }

    static bool IsCjk(char c) => c is >= '\u3040' and <= '\u30FF' or >= '\u3400' and <= '\u9FFF';
}

public sealed class LyricsTimeline
{
    const int MaxWords = 4, MaxChars = 20;
    const double Linger = 1.4, IconGap = 7;

    public IReadOnlyList<Phrase> Phrases { get; }

    LyricsTimeline(List<Phrase> phrases) => Phrases = phrases;

    public static LyricsTimeline? FromLrc(string? lrc, double duration = 0)
    {
        if (string.IsNullOrWhiteSpace(lrc)) return null;
        var lines = LrcParser.Parse(lrc, duration);
        if (lines.Count == 0) return null;

        var groups = lines.SelectMany(l => Split(l.Words)).ToList();
        var phrases = new List<Phrase>();
        double lastIcon = double.NegativeInfinity;
        string? lastGlyph = null;
        for (int i = 0; i < groups.Count; i++)
        {
            var words = groups[i].ToList();
            for (int w = 0; w < words.Count; w++)
            {
                var glyph = WordIcons.For(words[w].Text);
                if (glyph is null || glyph == lastGlyph || words[w].Start - lastIcon < IconGap) continue;
                words[w] = words[w] with { Icon = glyph };
                lastIcon = words[w].Start;
                lastGlyph = glyph;
                break;
            }
            double end = words[^1].End + Linger;
            if (i + 1 < groups.Count) end = Math.Min(end, groups[i + 1][0].Start);
            phrases.Add(new Phrase(words[0].Start, end, words));
        }
        return new LyricsTimeline(phrases);
    }

    /// <summary>Splits a line into evenly sized groups so a lone word is not left at the end.</summary>
    static IEnumerable<List<TimedWord>> Split(IReadOnlyList<TimedWord> words)
    {
        int chars = words.Sum(w => w.Text.Length + 1);
        int parts = Math.Max((int)Math.Ceiling(words.Count / (double)MaxWords), (int)Math.Ceiling(chars / (double)(MaxChars + 2)));
        double target = chars / (double)parts;
        var group = new List<TimedWord>();
        double used = 0;
        foreach (var w in words)
        {
            double len = w.Text.Length + 1;
            if (group.Count > 0 && (group.Count >= MaxWords || used + len / 2 > target))
            {
                yield return group;
                group = [];
                used = 0;
            }
            group.Add(w);
            used += len;
        }
        if (group.Count > 0) yield return group;
    }

    /// <summary>Index of the phrase on screen at time t, or -1 during a gap.</summary>
    public int Find(double t)
    {
        int lo = 0, hi = Phrases.Count - 1, found = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (Phrases[mid].Start <= t) { found = mid; lo = mid + 1; } else hi = mid - 1;
        }
        return found >= 0 && t < Phrases[found].End ? found : -1;
    }

    public double NextStart(double t)
    {
        foreach (var p in Phrases) if (p.Start > t) return p.Start;
        return double.PositiveInfinity;
    }
}
