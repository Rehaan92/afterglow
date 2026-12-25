using System.Windows;

namespace Afterglow.Core;

/// <summary>
/// Where each word of the Constellation style goes. A word sits to the right of its star and later shrinks towards it,
/// so a small word always stays inside the place it had when it was big.
/// </summary>
public sealed class StarPlan
{
    /// <summary>Words that stay on the map, and how small they get.</summary>
    public const int Keep = 10;
    public const double Small = 0.25;
    /// <summary>A pause this long clears the map, and so does a new line once this many words are on it.</summary>
    public const double SectionGap = 2.6;
    public const int SectionWords = 24;
    /// <summary>Words that may still be shrinking when a new one arrives.</summary>
    public const int StillBig = 1;

    public sealed record Star(TimedWord Word, int Index, int Section, Point At, double Size, Rect Big, bool First)
    {
        /// <summary>Index of the word whose arrival makes this one fade.</summary>
        public int FadesAt { get; set; } = Index + Keep;
        public Rect Little => new(At.X + (Big.X - At.X) * Small, At.Y + (Big.Y - At.Y) * Small, Big.Width * Small, Big.Height * Small);
    }

    readonly List<TimedWord> _words;
    readonly List<(int From, int To)> _sections = [];
    readonly Dictionary<int, Star[]> _done = [];
    readonly Rect _area;
    readonly IReadOnlyList<Rect> _taken;
    readonly double _size, _margin;
    readonly Func<string, double> _width;

    /// <param name="area">The part of the screen that may be used.</param>
    /// <param name="taken">The clock and the controls.</param>
    /// <param name="size">Letter size of a new word.</param>
    /// <param name="width">Width of a word in letter sizes, including its padding.</param>
    public StarPlan(LyricsTimeline lyrics, Rect area, IReadOnlyList<Rect> taken, double size, Func<string, double> width)
    {
        _words = lyrics.Phrases.SelectMany(p => p.Words).ToList();
        (_area, _taken, _size, _width, _margin) = (area, taken, size, width, size * 0.10);
        int from = 0;
        var lines = lyrics.Lines.Select(l => l.Words[0].Start).ToHashSet();
        for (int i = 1; i <= _words.Count; i++)
            if (i == _words.Count || _words[i].Start - _words[i - 1].End > SectionGap || i - from >= SectionWords && lines.Contains(_words[i].Start)) { _sections.Add((from, i)); from = i; }
    }

    public int Count => _words.Count;
    public TimedWord this[int i] => _words[i];

    /// <summary>The last word that has started, or -1.</summary>
    public int IndexAt(double t)
    {
        int lo = 0, hi = _words.Count - 1, found = -1;
        while (lo <= hi) { int mid = (lo + hi) / 2; if (_words[mid].Start <= t) { found = mid; lo = mid + 1; } else hi = mid - 1; }
        return found;
    }

    public (int From, int To) SectionOf(int index) => _sections[SectionIndex(index)];
    int SectionIndex(int index) => _sections.FindIndex(s => index < s.To);

    public Star At(int index)
    {
        int s = SectionIndex(index);
        if (!_done.TryGetValue(s, out var stars)) _done[s] = stars = Arrange(s);
        return stars[index - _sections[s].From];
    }

    Star[] Arrange(int section)
    {
        var (from, to) = _sections[section];
        var stars = new Star[to - from];
        // The same song always gives the same sky.
        var random = new Random(HashCode(_words[from].Text) + from * 7919);
        double heading = random.NextDouble() * Math.PI * 2;
        for (int k = 0; k < stars.Length; k++)
        {
            var word = _words[from + k];
            double em = _width(word.Text), size = Math.Min(_size, _area.Width * 0.62 / (em + 1));
            Star? best = null;
            // First choice: near the last star and clear of everything. Then a little smaller, then further away.
            for (int attempt = 0; attempt < 5 && best is null; attempt++)
            {
                double s = size * (attempt switch { 0 => 1, 1 => 0.86, 2 => 0.74, 3 => 0.62, _ => 0.5 });
                best = Search(stars, k, word, from + k, section, s, em, attempt, random, ref heading, evict: false);
            }
            // A crowded sky: the words in the way fade early.
            best ??= Search(stars, k, word, from + k, section, size * 0.62, em, 9, random, ref heading, evict: true)!;
            stars[k] = best;
        }
        return stars;
    }

    Star? Search(Star[] stars, int k, TimedWord word, int index, int section, double size, double em, int attempt, Random random, ref double heading, bool evict)
    {
        double w = (em + 1) * size, h = size * 1.24;
        var last = k > 0 ? stars[k - 1] : null;
        Star? best = null;
        double bestScore = double.MaxValue, bestHeading = heading;
        for (int n = 0; n < (evict ? 400 : 90); n++)
        {
            Point at;
            double angle = heading;
            // Every map begins in the middle; the first try is exactly there.
            if (last is null) at = new(_area.X + (_area.Width - w) / 2 + size * 0.5 + (random.NextDouble() - 0.5) * n * 0.01 * _area.Width, _area.Y + _area.Height * (0.56 + (random.NextDouble() - 0.5) * n * 0.008));
            else if (attempt >= 3) at = new(_area.X + _area.Width * random.NextDouble(), _area.Y + _area.Height * random.NextDouble());
            else
            {
                angle = heading + (random.NextDouble() - 0.5) * Math.PI * 2;
                double reach = _size * (1.1 + (1.9 + attempt * 1.4) * random.NextDouble());
                at = last.At + new Vector(Math.Cos(angle) * reach * 1.5, Math.Sin(angle) * reach);
            }
            // The star is half a letter in from the left edge of its box.
            var box = new Rect(at.X - size * 0.5, at.Y - h / 2, w, h);
            if (!_area.Contains(box) || _taken.Any(t => t.IntersectsWith(box))) continue;
            var room = Rect.Inflate(box, _margin, _margin);
            int blocked = 0;
            double crossing = 0;
            for (int j = Math.Max(0, k - Keep); j < k; j++)
            {
                var other = stars[j];
                if (other.FadesAt <= index - 1) continue;
                // The word that fades as this one arrives is still there for a moment.
                if (room.IntersectsWith(k - j <= StillBig ? other.Big : other.Little)) blocked++;
                else if (last is not null && j < k - 1 && Crosses(last.At, at, other.Little)) crossing++;
                // Lines drawn earlier should not run behind the new word either.
                if (j > 0 && j < k && !other.First && Crosses(stars[j - 1].At, other.At, box)) crossing++;
            }
            if (blocked > 0 && !evict) continue;
            double score = blocked * 1000 + crossing * 1.2 + (last is null ? n * 0.01 : 0);
            if (last is not null)
            {
                double far = (at - last.At).Length / (_size * 2.4);
                score += Math.Abs(far - 1) + (attempt >= 3 ? far : 0);
                // Gentle turns, and a slight pull to the middle so that the map doesn't get stuck in a corner
                score += 0.35 * (1 - Math.Cos(angle - heading));
                score += 0.9 * Math.Abs((at.X + w * 0.4 - _area.X) / _area.Width - 0.5) + 0.7 * Math.Abs((at.Y - _area.Y) / _area.Height - 0.5);
            }
            if (score < bestScore) (bestScore, bestHeading, best) = (score, angle, new Star(word, index, section, at, size, box, k == 0));
        }
        if (best is not null)
        {
            heading = bestHeading;
            if (evict)
                for (int j = Math.Max(0, k - Keep); j < k; j++)
                    if (Rect.Inflate(best.Big, _margin, _margin).IntersectsWith(k - j <= StillBig ? stars[j].Big : stars[j].Little)) stars[j].FadesAt = Math.Min(stars[j].FadesAt, index);
        }
        else if (evict)
        {
            // Nothing fits even so (a tiny window): the middle, alone.
            var at = new Point(Math.Max(_area.X + size * 0.5, _area.X + (_area.Width - w) / 2 + size * 0.5), _area.Y + _area.Height / 2);
            best = new Star(word, index, section, at, size, new Rect(at.X - size * 0.5, at.Y - h / 2, w, h), k == 0);
            for (int j = Math.Max(0, k - Keep); j < k; j++) stars[j].FadesAt = Math.Min(stars[j].FadesAt, index);
        }
        return best;
    }

    static int HashCode(string s) { int h = 17; foreach (char c in s) h = unchecked(h * 31 + c); return h & 0xFFFFFF; }

    /// <summary>Whether a line passes through a box.</summary>
    static bool Crosses(Point a, Point b, Rect r)
    {
        double t0 = 0, t1 = 1, dx = b.X - a.X, dy = b.Y - a.Y;
        foreach (var (p, q) in new[] { (-dx, a.X - r.Left), (dx, r.Right - a.X), (-dy, a.Y - r.Top), (dy, r.Bottom - a.Y) })
        {
            if (p == 0) { if (q < 0) return false; continue; }
            double t = q / p;
            if (p < 0) t0 = Math.Max(t0, t); else t1 = Math.Min(t1, t);
            if (t0 > t1) return false;
        }
        return true;
    }
}
