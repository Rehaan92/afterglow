using System.Windows;
using System.Windows.Media;
using Afterglow.Core;

namespace Afterglow.Views;

/// <summary>The Focus style: the few words that are being sung, large and centred.</summary>
sealed class FocusScene : LyricScene
{
    const double EnterTime = 0.42;
    readonly Phrase _phrase;
    readonly List<WordVisual> _words = [];
    readonly List<(int Index, Rect Where)> _places;
    internal override IEnumerable<(int Index, Rect Where, double Opacity)> Shown => _places.Select(p => (p.Index, p.Where, _words[p.Index].Opacity));

    public FocusScene(StageLayout l, Phrase phrase)
    {
        _phrase = phrase;
        double max = Math.Min(l.Width * 0.84, l.Free.Width), size = 150 * l.Unit * l.TextSize;
        void Measure()
        {
            _words.Clear();
            foreach (var w in phrase.Words) _words.Add(new WordVisual(w.Text, size, l.Face, w.Icon));
        }
        Measure();
        // Shrink a little to stay on one row, or as far as needed for one very long word.
        double all = _words.Sum(w => w.Width) + size * 0.04 * _words.Count, fit = max / all, longest = max / _words.Max(w => w.Width);
        double shrink = fit >= 0.68 ? fit : longest;
        if (shrink < 1) { size *= shrink * 0.99; Measure(); }

        // Fill rows left to right, then centre each one. Too many rows for the screen means smaller letters.
        var rows = Rows();
        for (int i = 0; i < 8 && Top(rows.Count) < l.Free.Y; i++) { size *= 0.88; Measure(); rows = Rows(); }

        List<(List<int> Items, double Width)> Rows()
        {
            var rows = new List<(List<int> Items, double Width)>();
            for (int i = 0; i < _words.Count; i++)
            {
                double w = _words[i].Width + (rows.Count > 0 && rows[^1].Items.Count > 0 && phrase.Words[i].SpaceBefore ? size * 0.04 : 0);
                if (rows.Count == 0 || rows[^1].Width + w > max) rows.Add(([i], _words[i].Width));
                else { rows[^1].Items.Add(i); rows[^1] = (rows[^1].Items, rows[^1].Width + w); }
            }
            return rows;
        }
        double Top(int count) => l.MiddleY - count * size * 1.42 / 2;

        _places = [];
        bool rtl = phrase.Words.Any(w => w.Text.Any(WordArt.IsRtl));
        double y = Top(rows.Count);
        foreach (var (items, width) in rows)
        {
            double x = l.Free.X + (l.Free.Width - width) / 2;
            if (rtl) items.Reverse();
            for (int k = 0; k < items.Count; k++)
            {
                var v = _words[items[k]];
                if (k > 0 && phrase.Words[items[k]].SpaceBefore) x += size * 0.04;
                SetLeft(v, x);
                SetTop(v, y);
                _places.Add((items[k], new Rect(x, y, v.Width, v.Height)));
                x += v.Width;
                v.Opacity = 0;
                Children.Add(v);
            }
            y += size * 1.42;
        }
    }

    public override void Update(in Moment m)
    {
        for (int i = 0; i < _words.Count; i++)
        {
            var w = _phrase.Words[i];
            double age = m.T - w.Start;
            _words[i].Enter(age / EnterTime);
            if (age <= 0) continue;                  // not drawn until needed, which spreads the work out
            double on = Math.Clamp(age / 0.09, 0, 1), off = Math.Clamp((m.T - w.End) / 0.14, 0, 1);
            _words[i].Paint(m.Color, Math.Min(on, 1 - off));
            _words[i].Pop(age - LyricsStage.Lead);
        }
    }
}

/// <summary>The title and artist, or a resting note in a long instrumental part.</summary>
sealed class CardScene : LyricScene
{
    readonly List<(WordVisual Visual, double Strength)> _card = [];
    readonly double _unit;
    double _start = double.NaN;

    /// <param name="settled">It was on screen already, so it does not fade in again.</param>
    public CardScene(StageLayout l, string? title, string artist, bool settled = false)
    {
        _unit = l.Unit;
        if (settled) _start = double.NegativeInfinity;
        double u = l.Unit, width = Math.Min(l.Width * 0.8, l.Moved ? l.Free.Width : double.PositiveInfinity), middle = l.Moved ? l.Free.X + l.Free.Width / 2 : l.Width / 2;
        if (title is null)
        {
            var note = new WordVisual("\u200B", 110 * u, l.Face, note: WordIcons.MusicNote);
            Add(note, l.MiddleY - note.Height / 2, 0.7);
            return;
        }
        double size = (title.Length > 28 ? 84 : title.Length > 14 ? 112 : 150) * u * Math.Min(1, l.TextSize);
        var head = new WordVisual(title, size, l.Face, maxWidth: width);
        var sub = artist.Length > 0 ? new WordVisual(artist, 50 * u, l.Face, maxWidth: width) : null;
        double total = head.Height + (sub is null ? 0 : sub.Height + 8 * u);
        Add(head, l.MiddleY - total / 2, 1);
        if (sub is not null) Add(sub, l.MiddleY + total / 2 - sub.Height, 0.55);

        void Add(WordVisual v, double y, double strength)
        {
            SetLeft(v, middle - v.Width / 2);
            SetTop(v, y);
            _card.Add((v, strength));
            Children.Add(v);
        }
    }

    /// <summary>A slow float and breath, faded in when the card appears.</summary>
    public override void Update(in Moment m)
    {
        if (double.IsNaN(_start)) _start = m.Now;
        double appear = m.Drawing ? Smooth((m.Now - _start) / 0.8) : 1;
        for (int i = 0; i < _card.Count; i++)
        {
            var (v, strength) = _card[i];
            double wave = Math.Sin(m.Now * 1.1 - i * 0.7);
            v.Opacity = appear * strength * (0.86 + 0.14 * wave);
            v.OffsetY = (wave * 7 + (1 - appear) * 30) * _unit;
            v.SetBlur((1 - appear) * 24 * _unit);
            v.Paint(m.Color, 0);
        }
    }
}
