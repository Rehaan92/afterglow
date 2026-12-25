namespace Afterglow.Core;

/// <summary>
/// The turns of the Fisheye wheel: one word each, or a short phrase where the words come too quickly to follow one by one.
/// </summary>
public sealed class WheelPlan
{
    /// <summary>A turn lasts at least this long, if the words stay short enough together.</summary>
    public const double ShortestTurn = 0.28;
    const int MaxChars = 15;
    /// <summary>A pause this long clears the screen.</summary>
    public const double SectionGap = 4;

    public sealed record Turn(string Text, double Start, double End, string? Icon);

    readonly List<Turn> _turns = [];
    readonly List<(int From, int To)> _sections = [];

    public WheelPlan(LyricsTimeline lyrics)
    {
        foreach (var line in lyrics.Lines)
        {
            Turn? open = null;
            foreach (var w in line.Words)
            {
                string gap = w.SpaceBefore ? " " : "";
                if (open is not null && w.Start - open.Start < ShortestTurn && open.Text.Length + gap.Length + w.Text.Length <= MaxChars)
                    open = open with { Text = open.Text + gap + w.Text, End = w.End, Icon = w.Icon ?? open.Icon };
                else
                {
                    if (open is not null) _turns.Add(open);
                    open = new Turn(w.Text, w.Start, w.End, w.Icon);
                }
            }
            if (open is null) continue;
            // A quick last word joins the turn before it rather than flashing by when the next line starts.
            if (_turns.Count > 0 && line.End - open.Start < ShortestTurn && open.Start - _turns[^1].Start < 1 && open.Start > line.Words[0].Start && _turns[^1].Text.Length + 1 + open.Text.Length <= MaxChars)
                _turns[^1] = _turns[^1] with { Text = _turns[^1].Text + " " + open.Text, End = open.End, Icon = open.Icon ?? _turns[^1].Icon };
            else _turns.Add(open);
        }
        int from = 0;
        for (int i = 1; i <= _turns.Count; i++)
            if (i == _turns.Count || _turns[i].Start - _turns[i - 1].End > SectionGap) { _sections.Add((from, i)); from = i; }
    }

    public int Count => _turns.Count;
    public Turn this[int i] => _turns[i];
    public (int From, int To) SectionOf(int index) => _sections.Find(s => index < s.To);

    /// <summary>The last turn that has started, or -1.</summary>
    public int IndexAt(double t)
    {
        int lo = 0, hi = _turns.Count - 1, found = -1;
        while (lo <= hi) { int mid = (lo + hi) / 2; if (_turns[mid].Start <= t) { found = mid; lo = mid + 1; } else hi = mid - 1; }
        return found;
    }
}
