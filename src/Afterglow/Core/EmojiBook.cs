using System.IO;
using System.Text.Json;

namespace Afterglow.Core;

public enum EmojiLevel { Off, Some, Maximum }
/// <summary>Colour emojis, icons in the colour of the lyrics, or an icon where one exists and an emoji otherwise.</summary>
public enum IconStyle { Emoji, Matching, Mixed }

/// <summary>Chooses emojis for lyrics from emojis.json: phrases first, then words in any form, then the mood of the line.</summary>
public sealed class EmojiBook
{
    /// <summary>With "Some", the least time between two emojis.</summary>
    const double SomeGap = 7;

    readonly Dictionary<string, string[]> _words = [];
    readonly Dictionary<string, List<(string[] Tokens, string[] Emojis)>> _phrases = [];
    readonly HashSet<string> _known = [], _skip = [];
    readonly Dictionary<string, string> _forms = [];
    readonly List<(HashSet<string> Words, string[] Emojis)> _moods = [];
    string[] _anyMood = [];

    public int Count { get; private set; }

    /// <param name="canShow">Leaves out emojis that this version of Windows can't draw.</param>
    public static EmojiBook Parse(string json, Func<string, bool>? canShow = null)
    {
        var book = new EmojiBook();
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        var root = doc.RootElement;
        string[] Emojis(JsonElement e) => (e.GetString() ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(x => canShow?.Invoke(x) ?? true).ToArray();

        foreach (var group in root.GetProperty("words").EnumerateObject())
            foreach (var row in group.Value.EnumerateObject())
            {
                var emojis = Emojis(row.Value);
                foreach (var entry in row.Name.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                {
                    var tokens = entry.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Plain).Where(t => t.Length > 0).ToArray();
                    if (tokens.Length == 0) continue;
                    book.Count++;
                    if (emojis.Length == 0) continue;
                    foreach (var t in tokens) book._known.Add(t);
                    if (tokens.Length == 1) { book._words[tokens[0]] = emojis; continue; }
                    if (!book._phrases.TryGetValue(tokens[0], out var list)) book._phrases[tokens[0]] = list = [];
                    list.Add((tokens, emojis));
                }
            }
        foreach (var list in book._phrases.Values) list.Sort((a, b) => b.Tokens.Length - a.Tokens.Length);
        if (root.TryGetProperty("forms", out var forms)) foreach (var f in forms.EnumerateObject()) book._forms[Plain(f.Name)] = Plain(f.Value.GetString() ?? "");
        if (root.TryGetProperty("skip", out var skip)) book._skip.UnionWith((skip.GetString() ?? "").Split(' ').Select(Plain));
        if (root.TryGetProperty("moods", out var moods))
            foreach (var m in moods.EnumerateObject())
                if (m.Name.Trim().Length == 0) book._anyMood = Emojis(m.Value);
                else if (Emojis(m.Value) is { Length: > 0 } e) book._moods.Add((m.Name.Split(' ').Select(Plain).ToHashSet(), e));
        return book;
    }

    /// <summary>Lower case, straight apostrophes, no punctuation around it.</summary>
    static string Plain(string word)
    {
        var s = word.Replace('\u2019', '\'').ToLowerInvariant();
        int a = 0, b = s.Length;
        while (a < b && !char.IsLetterOrDigit(s[a])) a++;
        while (b > a && !char.IsLetterOrDigit(s[b - 1])) b--;
        return s[a..b];
    }

    /// <summary>The word itself, then the plain words it may be a form of: running, runs, run's, runnin'.</summary>
    IEnumerable<string> Forms(string raw)
    {
        string w = Plain(raw);
        if (w.Length == 0) yield break;
        yield return w;
        if (_forms.TryGetValue(w, out var other)) yield return other;
        int cut = w.IndexOf('\'');
        if (cut > 0) { w = w[..cut]; yield return w; }
        else if (w.EndsWith("in", StringComparison.Ordinal) && raw.TrimEnd('.', ',', '!', '?', ';', ')', '"').EndsWith('\'') || raw.TrimEnd('.', ',', '!', '?', ';', ')', '"').EndsWith('\u2019')) w += "g";

        string? stem = null;
        if (w.Length > 4 && w.EndsWith("ies", StringComparison.Ordinal)) yield return w[..^3] + "y";
        if (w.Length > 4 && w.EndsWith("ied", StringComparison.Ordinal)) yield return w[..^3] + "y";
        if (w.Length > 4 && w.EndsWith("es", StringComparison.Ordinal)) yield return w[..^2];
        if (w.Length > 3 && w.EndsWith('s') && !w.EndsWith("ss", StringComparison.Ordinal)) yield return w[..^1];
        if (w.Length > 5 && w.EndsWith("ing", StringComparison.Ordinal)) stem = w[..^3];
        else if (w.Length > 4 && w.EndsWith("ed", StringComparison.Ordinal)) stem = w[..^2];
        if (stem is null) yield break;
        yield return stem;
        yield return stem + "e";
        if (stem.Length > 3 && stem[^1] == stem[^2]) yield return stem[..^1];
    }

    /// <summary>Returns the same lines with emojis attached to words.</summary>
    public List<LyricLine> Decorate(IReadOnlyList<LyricLine> lines, EmojiLevel level, IconStyle style = IconStyle.Emoji)
    {
        if (level == EmojiLevel.Off) return [.. lines];
        var used = new Dictionary<string, int>();        // when each emoji was last shown
        int turn = 0;
        double last = double.NegativeInfinity;
        string Next(string[] options)
        {
            // Whichever was shown longest ago; new ones in the order they are listed.
            string best = options.MinBy(e => used.GetValueOrDefault(e))!;
            used[best] = ++turn;
            return best;
        }

        string? Pick(string[] options)
        {
            if (style == IconStyle.Emoji) return Next(options);
            var icons = options.Select(IconShapes.For).OfType<string>().Distinct().ToArray();
            return icons.Length > 0 ? Next(icons) : style == IconStyle.Mixed ? Next(options) : null;
        }

        var result = new List<LyricLine>();
        foreach (var line in lines)
        {
            var words = line.Words.ToList();
            var forms = words.Select(w => Forms(w.Text).ToList()).ToList();
            bool any = false;
            for (int i = 0; i < words.Count; i++)
            {
                var (options, length) = Match(forms, i);
                if (options is null) continue;
                int at = i + length - 1;
                i = at;
                any = true;
                if (level == EmojiLevel.Some && words[at].Start - last < SomeGap) continue;
                if (Pick(options) is not { } icon) continue;
                last = words[at].Start;
                words[at] = words[at] with { Icon = icon };
            }
            if (!any && level == EmojiLevel.Maximum && words.Count > 0 && Mood(forms) is { Length: > 0 } mood)
                words[^1] = words[^1] with { Icon = Pick(mood) };
            result.Add(line with { Words = words });
        }
        return result;
    }

    /// <summary>The longest phrase that starts here, or else this word.</summary>
    (string[]? Emojis, int Length) Match(List<List<string>> line, int at)
    {
        foreach (var first in line[at])
            if (_phrases.TryGetValue(first, out var list))
                foreach (var (tokens, emojis) in list)
                    if (at + tokens.Length <= line.Count && Enumerable.Range(1, tokens.Length - 1).All(k => line[at + k].Contains(tokens[k])))
                        return (emojis, tokens.Length);
        if (line[at].Count == 0 || _skip.Contains(line[at][0])) return (null, 0);
        foreach (var form in line[at]) if (!_skip.Contains(form) && _words.TryGetValue(form, out var e)) return (e, 1);
        return (null, 0);
    }

    string[] Mood(List<List<string>> line)
    {
        var best = _moods.Select(m => (m.Emojis, Hits: line.Count(w => w.Any(m.Words.Contains)))).OrderByDescending(m => m.Hits).FirstOrDefault();
        return best.Hits > 0 ? best.Emojis : _anyMood;
    }
}
