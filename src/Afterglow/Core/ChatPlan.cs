using System.Text.RegularExpressions;

namespace Afterglow.Core;

public enum BubbleKind { Title, Artist, Line, Map, Typing }

/// <summary>Turns a song into a conversation: which bubbles there are, when each arrives and on which side.</summary>
public sealed partial class ChatPlan
{
    /// <summary>Lines from one map card to the next.</summary>
    public const int MapEvery = 6;
    /// <summary>A gap this long shows the typing dots, from a moment after the last word.</summary>
    public const double TypingGap = 4.5, TypingDelay = 1.2;

    /// <param name="End">When the bubble goes away by itself, or infinity. Only the typing dots do.</param>
    public sealed record Bubble(BubbleKind Kind, bool Right, double Start, double End, IReadOnlyList<TimedWord> Words, Places.Mention? Place = null);

    public IReadOnlyList<Bubble> Bubbles { get; }

    [GeneratedRegex(@"\s*[\(\[](?:feat\.?|ft\.?|featuring|with)\s+([^)\]]+)[\)\]]", RegexOptions.IgnoreCase)] private static partial Regex Guest();

    public ChatPlan(LyricsTimeline lyrics, string title, string artist)
    {
        var all = new List<Bubble>();
        var lines = lyrics.Lines;
        // Both must be up before the singing starts; "0" is before the first frame of a song.
        double first = lines[0].Start, second = Math.Min(1.1, Math.Max(-0.5, first - 0.9));
        if (Guest().Match(title) is { Success: true } guest)
        {
            title = Guest().Replace(title, "").Trim();
            if (!artist.Contains(guest.Groups[1].Value, StringComparison.OrdinalIgnoreCase)) artist = (artist.Length > 0 ? artist + " " : "") + "feat. " + guest.Groups[1].Value;
        }
        static TimedWord[] Whole(string text, double at) => [new(text, at, at)];
        if (title.Length > 0) all.Add(new(BubbleKind.Title, false, second - 0.8, double.PositiveInfinity, Whole(title, second - 0.8)));
        if (artist.Length > 0) all.Add(new(BubbleKind.Artist, true, second, double.PositiveInfinity, Whole(artist, second)));

        bool right = false;
        int since = MapEvery - 2;          // not in the very first line
        int seed = title.Sum(c => c);
        double quiet = second + 0.6;
        for (int i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (line.Start - quiet > TypingGap) all.Add(new(BubbleKind.Typing, right, quiet + TypingDelay, line.Start, []));
            since++;
            var place = since >= MapEvery ? Places.In(line.Words, seed + i) : null;
            if (place is not null) since = 0;
            all.Add(new(place is null ? BubbleKind.Line : BubbleKind.Map, right, line.Start, double.PositiveInfinity, line.Words, place));
            right = !right;
            quiet = line.Words[^1].End;
        }
        Bubbles = all;
    }

    /// <summary>The last bubble that has arrived, or -1.</summary>
    public int IndexAt(double t)
    {
        int found = -1;
        for (int i = 0; i < Bubbles.Count && Bubbles[i].Start <= t; i++) found = i;
        return found;
    }
}
