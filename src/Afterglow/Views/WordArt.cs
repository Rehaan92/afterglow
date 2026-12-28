using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Afterglow.Core;

namespace Afterglow.Views;

/// <summary>How a word looks while it is sung.</summary>
public enum WordLight { Box, Bright, None }

/// <summary>The shape of one word or line: where its letters, its highlight and its picture go, and how to draw them once into an image.</summary>
sealed class WordArt
{
    static readonly Typeface Icons = new(WordIcons.FontFamily);
    /// <summary>Everything is measured from the baseline, which is the same for every font.</summary>
    const double Baseline = 1.079, Tall = 1.43;

    readonly Geometry _glyphs;
    readonly Geometry? _note;
    readonly TextFace _face;
    readonly WordLight _light;

    public double Size { get; }
    public double Width { get; }
    public double Height { get; }
    /// <summary>The highlight. Its padding is part of the word, so neighbouring boxes never touch the letters.</summary>
    public Rect Box { get; }
    /// <summary>Where the emoji or icon goes; empty without one.</summary>
    public Rect PictureBox { get; } = Rect.Empty;
    /// <summary>Middle of the letters, from the top.</summary>
    public double Middle { get; }

    /// <param name="note">A symbol from Windows' icon font.</param>
    /// <param name="maxWidth">When given, the text is centred in this width, on up to two lines.</param>
    public WordArt(string text, double size, TextFace face, bool picture = false, string? note = null, double maxWidth = 0, WordLight light = WordLight.Box)
    {
        (Size, _face, _light) = (size, face, light);
        double pad = size * 0.17, em = size * face.Fit;
        bool rtl = text.Any(IsRtl);
        FormattedText Format(string s) => new(s, CultureInfo.CurrentUICulture, rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight, face.Typeface, em, Brushes.White, 1.0);
        var ft = Format(text);
        // The outline makes letters fatter, so give them room. Scripts whose letters join are left alone.
        bool spaced = face.Space > 0 && Spaced(text);
        double extra = spaced ? size * face.Space * Math.Max(0, text.Length - 1) : 0;
        double natural = ft.WidthIncludingTrailingWhitespace + extra, width = maxWidth > 0 ? maxWidth : natural;
        double top = size * Baseline - ft.Baseline;
        Height = size * Tall;
        if (spaced && natural <= width + 0.01)
        {
            var group = new GeometryGroup { FillRule = FillRule.Nonzero };
            double left = pad + (width - natural) / 2;
            for (int i = 0; i < text.Length; i++)
            {
                // Measuring the text so far, rather than adding letter widths, keeps the font's kerning.
                double x = Format(text[..(i + 1)]).WidthIncludingTrailingWhitespace - Format(text[i].ToString()).WidthIncludingTrailingWhitespace;
                group.Children.Add(Format(text[i].ToString()).BuildGeometry(new Point(left + x + i * size * face.Space, top)));
            }
            _glyphs = group;
        }
        else
        {
            if (maxWidth > 0)
            {
                ft.MaxTextWidth = maxWidth; ft.TextAlignment = TextAlignment.Center; ft.Trimming = TextTrimming.WordEllipsis; ft.MaxLineCount = 2;
                Height = Math.Max(Height, ft.Height + size * 0.1);
            }
            _glyphs = ft.BuildGeometry(new Point(pad + (rtl && maxWidth <= 0 ? width : 0), Math.Max(0, top)));
        }
        _glyphs.Freeze();
        // From just above the capitals to just below the tails of g and p.
        Box = new Rect(0, size * 0.19, width + pad * 2, Height - size * 0.22);
        Middle = Box.Y + Box.Height / 2;
        Width = Box.Width;
        // Some fonts, such as a handwritten one, have longer tails. Their words get a deeper box.
        double tails = _glyphs.IsEmpty() ? 0 : _glyphs.Bounds.Bottom + size * (face.Outline / 2 + 0.05);
        if (tails > Box.Bottom) Box = new Rect(Box.X, Box.Y, Box.Width, Math.Min(tails, Height + Edge) - Box.Y);
        if (note is not null)
        {
            var it = new FormattedText(note, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Icons, size * 0.72, Brushes.White, 1.0);
            _note = it.BuildGeometry(new Point(Box.Right + size * 0.10, (Height - it.Height) / 2 + size * 0.04));
            _note.Freeze();
            Width += size * 0.10 + it.Width;
        }
        if (picture)
        {
            double side = size * 0.94;
            PictureBox = new Rect(Box.Right + size * 0.08, Middle - side / 2, side, side);
            Width += size * 0.10 + side;
        }
    }

    static bool Spaced(string text) => !text.Any(c => c > '\u024F' && c is not (>= '\u0370' and <= '\u04FF' or >= '\u2010' and <= '\u2026' or >= '\u3040' and <= '\u9FFF' or >= '\uAC00' and <= '\uD7A3'));
    public static bool IsRtl(char c) => c is >= '\u0590' and <= '\u08FF' or >= '\uFB1D' and <= '\uFEFC';

    /// <summary>How far the letters of a word reach above and below their line, in letter sizes. Capitals are all alike; other alphabets have signs above and below.</summary>
    public static (double Above, double Below) Reach(TextFace face, string text)
    {
        if (!text.Any(c => c >= '\u0400' && c is not (>= '\u2010' and <= '\u2026'))) return (0.70, 0);
        var ink = new WordArt(text, 100, face, light: WordLight.None)._glyphs.Bounds;
        if (ink.IsEmpty) return (0.70, 0);
        double line = face.Outline / 2;
        return (Math.Max(0.70, Baseline - ink.Top / 100 + line), Math.Max(0, ink.Bottom / 100 - Baseline + line));
    }

    /// <summary>Width of a word in letter sizes, without building it.</summary>
    public static double Measure(TextFace face, string text, bool picture = false) =>
        new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face.Typeface, 100 * face.Fit, Brushes.White, 1.0).WidthIncludingTrailingWhitespace / 100
        + 0.34 + (face.Space > 0 && Spaced(text) ? face.Space * Math.Max(0, text.Length - 1) : 0) + (picture ? 1.04 : 0);

    public void DrawFace(DrawingContext dc, Color color, bool shadow = true)
    {
        if (shadow) Shadow(dc);
        Draw(dc, _glyphs, color, Math.Max(_face.Outline, 0.001));
        if (_note is not null) Draw(dc, _note, color, 0.012);
    }

    public void DrawLit(DrawingContext dc, Color color)
    {
        if (_light == WordLight.Bright) { Draw(dc, _glyphs, Palette.Lerp(color, Colors.White, 0.6), _face.Outline); return; }
        var box = new SolidColorBrush(color);
        box.Freeze();
        dc.DrawRoundedRectangle(box, null, Box, Size * 0.2, Size * 0.2);
        Draw(dc, _glyphs, Colors.Black, _face.Outline);
    }

    /// <summary>Room around the word for the shadow, outlines and tails that reach past it.</summary>
    public double Edge => Size * 0.2;

    /// <summary>Draws into an image with Edge added on every side. Showing an image is much cheaper than tracing big letters again for every frame.</summary>
    public BitmapSource Image(double dpi, Action<DrawingContext> draw)
    {
        var source = new DrawingVisual { Transform = new TranslateTransform(Edge, Edge) };
        RenderOptions.SetBitmapScalingMode(source, BitmapScalingMode.HighQuality);
        using (var dc = source.RenderOpen()) draw(dc);
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling((Width + Edge * 2) * dpi), (int)Math.Ceiling((Height + Edge * 2) * dpi), 96 * dpi, 96 * dpi, PixelFormats.Pbgra32);
        bitmap.Render(source);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>A soft dark rim, invisible on black, that lifts the letters off a bright picture.</summary>
    public void Shadow(DrawingContext dc)
    {
        var dark = new SolidColorBrush(Color.FromArgb(26, 0, 0, 0));
        dark.Freeze();
        foreach (double reach in new[] { 0.34, 0.27, 0.20, 0.14 })
        {
            var pen = new Pen(dark, Size * reach) { LineJoin = PenLineJoin.Round };
            pen.Freeze();
            dc.DrawGeometry(null, pen, _glyphs);
            if (_note is not null) dc.DrawGeometry(null, pen, _note);
        }
    }

    void Draw(DrawingContext dc, Geometry g, Color color, double weight)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        var pen = new Pen(brush, Size * weight) { LineJoin = PenLineJoin.Round };
        pen.Freeze();
        dc.DrawGeometry(brush, pen, g);
    }
}
