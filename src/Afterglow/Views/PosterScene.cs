using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Afterglow.Core;

namespace Afterglow.Views;

/// <summary>The Poster style: a line builds up word by word into a tilted block of large and small capitals.</summary>
sealed class PosterScene : LyricScene
{
    const double Tilt = -5.5;
    readonly PosterPlan.Block _block;
    readonly List<PosterWord> _words = [];
    readonly RotateTransform _tilt = new(Tilt);

    internal override double ExitTime => 0.10;
    internal override bool Lifts => false;
    internal override IEnumerable<(int Index, Rect Where, double Opacity)> Shown => _words.Select((w, i) => (i, _tilt.TransformBounds(w.Ink), w.Opacity));

    /// <summary>For the checks: where the letters are before the block is tilted.</summary>
    internal IEnumerable<Rect> Inks => _words.Select(w => w.Ink);

    public PosterScene(PosterPlan.Block block, StageLayout l)
    {
        _block = block;
        var pieces = block.Pieces;
        // Everything is planned in letter sizes first: rows of about the same width, one below the other.
        const double Gap = 0.20, Between = 0.13;
        double Wide(PosterPlan.Piece p) => WordArt.Measure(l.Face, p.Text) - 0.34 + (p.Icon is null ? 0 : 0.98);
        var rows = pieces.Select((p, i) => (Piece: p, Index: i)).GroupBy(x => x.Piece.Row).Select(g => g.ToList()).ToList();
        double Row(List<(PosterPlan.Piece Piece, int Index)> r) => r.Sum(x => Wide(x.Piece) * x.Piece.Weight) + Gap * (r.Count - 1) * r.Average(x => x.Piece.Weight);
        double wanted = rows.Max(Row);
        var scales = rows.Select(r => Math.Clamp(wanted / Row(r), 1, 1.7)).ToList();
        double width = rows.Zip(scales, (r, s) => Row(r) * s).Max();
        var reach = pieces.Select(p => WordArt.Reach(l.Face, p.Text)).ToList();
        var tall = rows.Zip(scales, (r, s) => r.Max(x => x.Piece.Weight * reach[x.Index].Above) * s).ToList();
        var deep = rows.Zip(scales, (r, s) => r.Max(x => x.Piece.Weight * reach[x.Index].Below) * s).ToList();
        double height = tall.Sum() + deep.Sum() + Between * (rows.Count - 1);

        // The tilted block has to fit into its place, and one short word should not fill the screen.
        double cos = Math.Cos(Tilt * Math.PI / 180), sin = Math.Abs(Math.Sin(Tilt * Math.PI / 180));
        var free = l.Free;
        double most = 0.96 * Math.Min(free.Width / (width * cos + height * sin), free.Height / (width * sin + height * cos));
        double largest = 300 * l.Unit * l.TextSize / rows.Zip(scales, (r, s) => r.Max(x => x.Piece.Weight) * s).Max();
        double size = Math.Min(Math.Min(1, 0.88 * l.TextSize) * most, largest);
        double middleX = free.X + free.Width / 2, middleY = Math.Clamp(l.MiddleY, free.Y + size * (width * sin + height * cos) / 2, Math.Max(free.Y + size * (width * sin + height * cos) / 2, free.Bottom - size * (width * sin + height * cos) / 2));
        (_tilt.CenterX, _tilt.CenterY) = (middleX, middleY);
        RenderTransform = _tilt;

        bool rtl = pieces.Any(p => p.Text.Any(WordArt.IsRtl));
        double y = middleY - height * size / 2;
        for (int r = 0; r < rows.Count; r++)
        {
            double s = scales[r] * size, x = middleX - width * size / 2, gap = Gap * rows[r].Average(p => p.Piece.Weight) * s;
            y += tall[r] * size;
            var line = rtl ? Enumerable.Reverse(rows[r]).ToList() : rows[r];
            foreach (var (piece, index) in line)
            {
                double letters = piece.Weight * s;
                // Small words sit at the top of their row, like the exponent of a number, when a large one is beside them.
                double lift = piece.Weight < 1 && index % 2 == 1 && rows[r].Count > 1 ? tall[r] * size - letters * reach[index].Above : 0;
                var word = new PosterWord(piece.Text, letters, l.Face, piece.Icon, index + (int)(block.Start * 10)) { Strong = piece.Weight >= 1 };
                word.PutAt(x, y - lift, reach[index]);
                _words.Add(word);
                Children.Insert(_words.Count - 1, word.Shade);          // below all the letters, so no word darkens another
                Children.Add(word);
                x += Wide(piece) * letters + gap;
            }
            y += (deep[r] + Between) * size;
        }
        // In the order they are sung
        if (rtl) { var order = rows.SelectMany(r => Enumerable.Reverse(r)).Select(x => x.Index).ToList(); var sorted = _words.Zip(order).OrderBy(z => z.Second).Select(z => z.First).ToList(); _words.Clear(); _words.AddRange(sorted); }
    }

    public override void Update(in Moment m)
    {
        // Only a little ahead: a glitch reads as the beat itself.
        for (int i = 0; i < _words.Count; i++) _words[i].Show(m.T - _block.Pieces[i].Start - 0.04, m.Color, m.Drawing);
    }
}

/// <summary>One word of the poster. It comes in as torn, colour-shifted slices that snap into place.</summary>
sealed class PosterWord : FrameworkElement
{
    const double Glitch = 0.24, Step = 0.034;
    readonly WordArt _art;
    readonly DrawingVisual _body = new(), _picture = new();
    readonly ScaleTransform _pop = new(0, 0), _kick = new(1, 1);
    readonly string? _icon;
    readonly int _seed;
    readonly double _dpi;
    BitmapSource? _face, _red, _blue;
    Color _color;
    int _shown = int.MinValue;
    bool _pictureDrawn;

    /// <summary>The soft dark rim around the letters.</summary>
    public Image Shade { get; } = new() { Opacity = 0, IsHitTestVisible = false };
    /// <summary>Large words have the colour of the song, small ones are lighter.</summary>
    public bool Strong { get; init; }
    public Rect Ink { get; private set; }

    public PosterWord(string text, double size, TextFace face, string? icon, int seed)
    {
        _art = new WordArt(text, size, face, icon is not null, light: WordLight.None);
        (_icon, _seed, Opacity) = (icon, seed, 0);
        (Width, Height) = (_art.Width, _art.Height);
        _dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        if (icon is not null) { var b = _art.PictureBox; (_pop.CenterX, _pop.CenterY) = (b.X + b.Width / 2, b.Y + b.Height * 0.6); _picture.Transform = _pop; }
        (_kick.CenterX, _kick.CenterY) = (_art.Box.Width / 2, _art.Middle);
        RenderTransform = _kick;
        AddVisualChild(_body);
        AddVisualChild(_picture);
    }

    /// <param name="x">Left side of the first letter.</param>
    /// <param name="baseline">The line the letters stand on.</param>
    /// <param name="reach">How far the letters reach above and below that line, in letter sizes.</param>
    public void PutAt(double x, double baseline, (double Above, double Below) reach)
    {
        double pad = _art.Size * 0.17, top = baseline - _art.Size * 1.079;
        Canvas.SetLeft(this, x - pad);
        Canvas.SetTop(this, top);
        Canvas.SetLeft(Shade, x - pad - _art.Edge);
        Canvas.SetTop(Shade, top - _art.Edge);
        Ink = new Rect(x, baseline - _art.Size * (reach.Above + 0.02), Math.Max(1, _art.Width - pad * 2), _art.Size * (reach.Above + reach.Below + 0.04));
    }

    /// <param name="age">Seconds since the word came.</param>
    public void Show(double age, Color color, bool moving)
    {
        if (age <= 0) { if (Opacity != 0) Opacity = Shade.Opacity = 0; return; }
        if (Opacity != 1) Opacity = 1;
        Shade.Source ??= _art.Image(_dpi * 0.5, _art.Shadow);
        double dark = moving ? Math.Min(1, age / 0.15) : 1;
        if (Shade.Opacity != dark) Shade.Opacity = dark;
        if (color != _color || _face is null)
        {
            _color = color;
            var ink = Strong ? color : Palette.Lerp(color, Colors.White, 0.72);
            _face = _art.Image(_dpi, dc => _art.DrawFace(dc, ink, false));
            (_red, _blue, _shown, _pictureDrawn) = (null, null, int.MinValue, false);
        }
        int step = moving && age < Glitch ? (int)(age / Step) : -1;
        if (step != _shown) { _shown = step; Draw(step); }
        double kick = moving ? 1 + 0.10 * Math.Pow(Math.Clamp(1 - age / 0.14, 0, 1), 2) : 1;
        if (_kick.ScaleX != kick) _kick.ScaleX = _kick.ScaleY = kick;
        if (_icon is null) return;
        if (!_pictureDrawn && IconArt.Get(_icon, _color) is { } picture) { _pictureDrawn = true; using var dc = _picture.RenderOpen(); dc.DrawImage(picture, _art.PictureBox); }
        double pop = WordVisual.Spring(age - 0.05);
        if (_pop.ScaleX != pop) _pop.ScaleX = _pop.ScaleY = pop;
    }

    /// <param name="step">Which moment of the glitch, or -1 for the finished word.</param>
    void Draw(int step)
    {
        double e = _art.Edge, w = _face!.Width, h = _face.Height, size = _art.Size;
        using var dc = _body.RenderOpen();
        if (step < 0) { dc.DrawImage(_face, new Rect(-e, -e, w, h)); return; }
        // The two shifted copies are soft and short-lived, so half the detail is enough.
        _red ??= _art.Image(_dpi * 0.5, d => _art.DrawFace(d, Color.FromArgb(215, 255, 45, 95), false));
        _blue ??= _art.Image(_dpi * 0.5, d => _art.DrawFace(d, Color.FromArgb(215, 40, 225, 255), false));
        double left = 1 - step * Step / Glitch, shift = size * 0.11 * left;
        // Always the same for the same moment of the song, on every screen
        double Dice(int k) { unchecked { uint x = (uint)(_seed * 7919 + step * 104729 + k * 1299721); x ^= x << 13; x ^= x >> 17; x ^= x << 5; x *= 2654435761; return (x >> 8 & 0xFFFF) / 65535.0 * 2 - 1; } }
        const int Slices = 7;
        double y = 0;
        for (int i = 0; i < Slices; i++)
        {
            double tall = i == Slices - 1 ? h - y : h / Slices * (1 + 0.45 * Dice(i + 20)), torn = Math.Abs(Dice(i)) > 0.45 ? Dice(i + 40) * size * 0.34 * left : 0;
            if (tall <= 0) break;
            dc.PushClip(new RectangleGeometry(new Rect(-e - size, -e + y, w + size * 2, tall)));
            dc.DrawImage(_red, new Rect(-e + torn - shift * (1 + 0.5 * Dice(60)), -e, w, h));
            dc.DrawImage(_blue, new Rect(-e + torn + shift * (1 + 0.5 * Dice(61)), -e + shift * 0.25, w, h));
            // A few slices are still missing at first.
            if (step > 1 || Dice(i + 80) > -0.35) dc.DrawImage(_face, new Rect(-e + torn, -e, w, h));
            dc.Pop();
            y += tall;
        }
    }

    protected override int VisualChildrenCount => 2;
    protected override Visual GetVisualChild(int index) => index == 0 ? _body : _picture;
}
