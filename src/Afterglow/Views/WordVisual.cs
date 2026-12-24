using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using Afterglow.Core;

namespace Afterglow.Views;

/// <summary>
/// One word (or line) of big rounded text. Windows has no heavy rounded font, so the letters
/// are Segoe UI Bold outlined with a round-jointed pen of the same colour, which both thickens them and rounds every corner.
/// </summary>
sealed class WordVisual : FrameworkElement
{
    static readonly Typeface Heavy = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    static readonly Typeface Icons = new(WordIcons.FontFamily);

    readonly Geometry _glyphs;
    readonly Geometry? _icon;
    readonly double _size;
    /// <summary>The highlight is a brighter word instead of a box.</summary>
    readonly bool _bright;
    readonly Rect _box;
    readonly ScaleTransform _scale = new();
    readonly TranslateTransform _move = new();
    /// <summary>
    /// The coloured word, and the highlighted version above it. Both are kept as images: tracing
    /// big outlined letters again for every frame is slow, while fading and moving an image is not.
    /// </summary>
    readonly DrawingVisual _face = new(), _lit = new(), _picture = new();
    readonly ScaleTransform _pop = new(0, 0);
    readonly string? _emoji;
    readonly Rect _emojiBox;
    bool _emojiDrawn;
    readonly double _dpi;
    bool _litDrawn;
    BlurEffect? _blur;
    Color _color;

    public WordVisual(string text, double size, string? icon = null, double maxWidth = 0, string? emoji = null, bool bright = false)
    {
        _size = size;
        _bright = bright;
        // Highlight padding is part of the element, so neighbouring boxes never touch the letters.
        double pad = size * 0.17;
        bool rtl = RightToLeft(text);
        FormattedText Format(string s) => new(s, CultureInfo.CurrentUICulture, rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight, Heavy, size, Brushes.White, 1.0);
        var ft = Format(text);
        // The outline makes letters fatter, so give them room. Scripts whose letters join are left alone.
        bool spaced = Spaced(text);
        double extra = spaced ? size * 0.04 * Math.Max(0, text.Length - 1) : 0;
        double natural = ft.WidthIncludingTrailingWhitespace + extra, width = maxWidth > 0 ? maxWidth : natural;
        if (spaced && (maxWidth <= 0 || natural <= maxWidth))
        {
            var group = new GeometryGroup { FillRule = FillRule.Nonzero };
            double left = pad + (width - natural) / 2;
            for (int i = 0; i < text.Length; i++)
            {
                // Measuring the text so far, rather than adding letter widths, keeps the font's kerning.
                double x = Format(text[..(i + 1)]).WidthIncludingTrailingWhitespace - Format(text[i].ToString()).WidthIncludingTrailingWhitespace;
                group.Children.Add(Format(text[i].ToString()).BuildGeometry(new Point(left + x + i * size * 0.04, 0)));
            }
            _glyphs = group;
        }
        else
        {
            if (maxWidth > 0) { ft.MaxTextWidth = maxWidth; ft.TextAlignment = TextAlignment.Center; ft.Trimming = TextTrimming.WordEllipsis; ft.MaxLineCount = 2; }
            _glyphs = ft.BuildGeometry(new Point(pad + (rtl && maxWidth <= 0 ? width : 0), 0));
        }
        _glyphs.Freeze();
        // From just above the capitals to just below the tails of g and p.
        _box = new Rect(0, size * 0.19, width + pad * 2, Math.Max(ft.Height - size * 0.12, size));
        Width = _box.Width;
        Height = ft.Height + size * 0.1;
        if (icon is not null)
        {
            var it = new FormattedText(icon, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Icons, size * 0.72, Brushes.White, 1.0);
            _icon = it.BuildGeometry(new Point(_box.Right + size * 0.10, (Height - it.Height) / 2 + size * 0.04));
            _icon.Freeze();
            Width += size * 0.10 + it.Width;
        }
        if (emoji is not null)
        {
            _emoji = emoji;
            double side = size * 0.82;
            _emojiBox = new Rect(_box.Right + size * 0.10, _box.Y + (_box.Height - side) / 2, side, side);
            Width += size * 0.14 + side;
            (_pop.CenterX, _pop.CenterY) = (_emojiBox.X + side / 2, _emojiBox.Y + side * 0.6);
            _picture.Transform = _pop;
        }
        _dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        AddVisualChild(_face);
        AddVisualChild(_lit);
        AddVisualChild(_picture);
        _lit.Opacity = 0;
        RenderTransformOrigin = new Point(0.5, 0.5);
        RenderTransform = new TransformGroup { Children = { _scale, _move } };
    }

    static bool Spaced(string text) => !text.Any(c => c > '\u024F' && c is not (>= '\u0370' and <= '\u04FF' or >= '\u2010' and <= '\u2026' or >= '\u3040' and <= '\u9FFF' or >= '\uAC00' and <= '\uD7A3'));

    /// <summary>Width of a word in letter sizes, without building it.</summary>
    public static double Measure(string text) =>
        new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Heavy, 100, Brushes.White, 1.0).WidthIncludingTrailingWhitespace / 100 + 0.34 + (Spaced(text) ? 0.04 * Math.Max(0, text.Length - 1) : 0);

    /// <summary>Middle of the letters, from the top.</summary>
    public double Middle => _box.Y + _box.Height / 2;

    static bool RightToLeft(string s) => s.Any(IsRtl);
    public static bool IsRtl(char c) => c is >= '\u0590' and <= '\u08FF' or >= '\uFB1D' and <= '\uFEFC';

    /// <summary>Highlight is 0 (coloured text) to 1 (solid box with black text, or a brighter word).</summary>
    public void Paint(Color color, double highlight)
    {
        if (color != _color)
        {
            _color = color;
            _litDrawn = false;
            Picture(_face, dc =>
            {
                Shadow(dc);
                Draw(dc, _glyphs, new SolidColorBrush(color), 0.062);
                if (_icon is not null) Draw(dc, _icon, new SolidColorBrush(color), 0.012);
            });
        }
        if (highlight > 0 && !_litDrawn)
        {
            _litDrawn = true;
            var box = new SolidColorBrush(color);
            box.Freeze();
            Picture(_lit, dc =>
            {
                if (_bright) { Draw(dc, _glyphs, new SolidColorBrush(Palette.Lerp(color, Colors.White, 0.6)), 0.062); return; }
                dc.DrawRoundedRectangle(box, null, _box, _size * 0.2, _size * 0.2);
                Draw(dc, _glyphs, new SolidColorBrush(Colors.Black), 0.062);
            });
        }
        if (_lit.Opacity != highlight) _lit.Opacity = highlight;
    }

    /// <summary>Slide-in progress, 0 (just starting) to 1 (settled).</summary>
    public void Enter(double p)
    {
        if (p <= 0) { Opacity = 0; return; }
        p = Math.Min(p, 1);
        double ease = 1 - Math.Pow(1 - p, 3);
        double back = 1 + 2.4 * Math.Pow(p - 1, 3) + 1.4 * Math.Pow(p - 1, 2);     // overshoots slightly, then settles
        Opacity = Math.Min(1, p * 2.4);
        _scale.ScaleX = 1 + 0.26 * (1 - back);
        _scale.ScaleY = 1 - 0.20 * (1 - ease);
        _move.X = (1 - back) * _size * 0.35;
        _move.Y = (1 - ease) * _size * 0.45;
        SetBlur((1 - ease) * _size * 0.30);
    }

    /// <summary>The emoji springs up when its word is sung. Age is in seconds since then.</summary>
    public void Pop(double age)
    {
        if (_emoji is null) return;
        if (!_emojiDrawn && EmojiArt.Get(_emoji) is { } picture)
        {
            _emojiDrawn = true;
            using var dc = _picture.RenderOpen();
            dc.DrawImage(picture, _emojiBox);
        }
        double scale = Spring(age);
        if (_pop.ScaleX != scale) _pop.ScaleX = _pop.ScaleY = scale;
    }

    /// <summary>0 to 1 in about half a second, with one small bounce past the end.</summary>
    public static double Spring(double age) =>
        age <= 0 ? 0 : age > 0.9 ? 1 : 1 - Math.Exp(-9 * age) * Math.Cos(13 * age);

    public void SetBlur(double radius)
    {
        if (radius < 0.4) { if (Effect is not null) { Effect = null; _blur = null; } return; }
        if (_blur is null) Effect = _blur = new BlurEffect { KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Performance };
        _blur.Radius = radius;
    }

    public double OffsetY { set => _move.Y = value; }

    /// <summary>Draws once into a bitmap at screen resolution and shows that.</summary>
    void Picture(DrawingVisual layer, Action<DrawingContext> draw)
    {
        double edge = _size * 0.2;                 // shadow, outlines and tails may reach past the element
        var source = new DrawingVisual { Transform = new TranslateTransform(edge, edge) };
        using (var dc = source.RenderOpen()) draw(dc);
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling((Width + edge * 2) * _dpi), (int)Math.Ceiling((Height + edge * 2) * _dpi), 96 * _dpi, 96 * _dpi, PixelFormats.Pbgra32);
        bitmap.Render(source);
        bitmap.Freeze();
        using var show = layer.RenderOpen();
        show.DrawImage(bitmap, new Rect(-edge, -edge, bitmap.Width, bitmap.Height));
    }

    protected override int VisualChildrenCount => 3;
    protected override Visual GetVisualChild(int index) => index switch { 0 => _face, 1 => _lit, _ => _picture };

    /// <summary>A soft dark rim, invisible on black, that lifts the letters off a bright picture.</summary>
    void Shadow(DrawingContext dc)
    {
        var dark = new SolidColorBrush(Color.FromArgb(26, 0, 0, 0));
        dark.Freeze();
        foreach (double reach in new[] { 0.34, 0.27, 0.20, 0.14 })
        {
            var pen = new Pen(dark, _size * reach) { LineJoin = PenLineJoin.Round };
            pen.Freeze();
            dc.DrawGeometry(null, pen, _glyphs);
            if (_icon is not null) dc.DrawGeometry(null, pen, _icon);
        }
    }

    void Draw(DrawingContext dc, Geometry g, SolidColorBrush brush, double weight)
    {
        brush.Freeze();
        var pen = new Pen(brush, _size * weight) { LineJoin = PenLineJoin.Round };
        pen.Freeze();
        dc.DrawGeometry(brush, pen, g);
    }
}
