namespace Afterglow.Core;

/// <summary>The blocks of the Poster style: one for each line of the song, or two for a very long line.</summary>
public sealed class PosterPlan
{
    const int MaxWords = 8, MaxChars = 34;
    /// <summary>A block stays this long after its last word when nothing follows.</summary>
    public const double Linger = 2.2;

    /// <param name="Weight">Letter size: 1 for a normal word, less for small words, more for the word that matters most.</param>
    /// <param name="Row">0 is the top one.</param>
    public sealed record Piece(string Text, double Start, double End, string? Icon, double Weight, int Row);
    public sealed record Block(double Start, double End, IReadOnlyList<Piece> Pieces);

    readonly List<Block> _blocks = [];

    // Words that hold a sentence together without saying much, in the languages that turn up most
    static readonly HashSet<string> Small = [.. ("i a an the is are am was were be been my me your you to of in on at and or but for it its it's i'm i'll i've i'd that this with so as if do did does we he she they them his her our us by from " +
        "you're we're they're that's there there's can could would should will just than then not no " +
        "el la los las un una de del que y en mi tu te se es lo al con por le les des du et je ne pas ce il elle on ma mon ta ton sa der die das ein eine und ist ich du zu im am mit").Split(' ')];

    public PosterPlan(LyricsTimeline lyrics)
    {
        var parts = lyrics.Lines.SelectMany(l => Split(l.Words)).ToList();
        for (int i = 0; i < parts.Count; i++)
        {
            double end = parts[i][^1].End + Linger;
            if (i + 1 < parts.Count) end = Math.Min(end, parts[i + 1][0].Start);
            _blocks.Add(new Block(parts[i][0].Start, end, Compose(parts[i])));
        }
    }

    public int Count => _blocks.Count;
    public Block this[int i] => _blocks[i];

    /// <summary>The block on screen at time t, or -1.</summary>
    public int Find(double t)
    {
        int found = _blocks.FindLastIndex(b => b.Start <= t);
        return found >= 0 && t < _blocks[found].End ? found : -1;
    }

    static IEnumerable<List<TimedWord>> Split(IReadOnlyList<TimedWord> words)
    {
        int chars = words.Sum(w => w.Text.Length + 1), parts = Math.Max((int)Math.Ceiling(words.Count / (double)MaxWords), (int)Math.Ceiling(chars / (double)MaxChars));
        double target = chars / (double)parts, used = 0;
        var group = new List<TimedWord>();
        foreach (var w in words)
        {
            if (group.Count > 0 && (group.Count >= MaxWords || used + (w.Text.Length + 1) / 2.0 > target)) { yield return group; group = []; used = 0; }
            group.Add(w);
            used += w.Text.Length + 1;
        }
        if (group.Count > 0) yield return group;
    }

    /// <summary>Without the commas and full stops of a sentence; ! and ? and the apostrophes inside a word stay.</summary>
    static string Clean(string text)
    {
        string t = text.Trim(',', '.', ';', ':', '"', '\u0964', '\u3001', '\u3002', '\u060C', '\u201C', '\u201D', '\u2026', '(', ')', '[', ']', '\u2014', '-');
        return (t.Length == 0 ? text : t).ToUpperInvariant();
    }

    static bool IsSmall(string text) => Small.Contains(text.Trim(',', '.', ';', ':', '!', '?', '"', '(', ')').Replace('\u2019', '\'').ToLowerInvariant());

    static List<Piece> Compose(List<TimedWord> words)
    {
        var weights = words.Select(w => IsSmall(w.Text) ? 0.5 : 1.0).ToArray();
        // The longest important word leads. When all of them are small, one of those has to.
        int lead = Enumerable.Range(0, words.Count).MaxBy(i => (weights[i], Math.Min(9, Clean(words[i].Text).Length), i));
        weights[lead] = weights[lead] < 1 ? 1 : words.Count > 1 ? 1.25 : 1;
        var wide = words.Select((w, i) => (Clean(w.Text).Length + 0.8 + (w.Icon is null ? 0 : 1.8)) * weights[i]).ToArray();

        // Two or three rows that come out alike in width, and together about twice as wide as high
        int n = words.Count;
        int[] cuts = []; double best = double.PositiveInfinity;
        void Try(params int[] at)
        {
            double most = 0, least = double.PositiveInfinity; int from = 0;
            foreach (int to in at.Append(n)) { double sum = wide[from..to].Sum(); most = Math.Max(most, sum); least = Math.Min(least, sum); from = to; }
            double uneven = Math.Log(most / least), shape = Math.Abs(Math.Log(most * 0.62 / ((at.Length + 1) * 0.95) / 2));
            if (uneven + 0.8 * shape < best) (best, cuts) = (uneven + 0.8 * shape, at);
        }
        for (int a = 1; a < n; a++)
        {
            Try(a);
            for (int b = a + 1; b < n; b++) Try(a, b);
        }
        return [.. words.Select((w, i) => new Piece(Clean(w.Text), w.Start, w.End, w.Icon, weights[i], cuts.Count(c => c <= i)))];
    }
}
