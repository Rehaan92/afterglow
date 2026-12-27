using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Effects;
using Afterglow.Core;

namespace Afterglow.Views;

/// <summary>One word (or line) on screen, with its entrance, highlight and picture.</summary>
sealed class WordVisual : FrameworkElement
{
    readonly WordArt _art;
    readonly ScaleTransform _scale = new();
    readonly TranslateTransform _move = new();
    /// <summary>The coloured word, and the highlighted version above it. Both are kept as images, which are quick to fade and move.</summary>
    readonly DrawingVisual _face = new(), _lit = new(), _picture = new();
    readonly ScaleTransform _pop = new(0, 0);
    readonly string? _icon;
    readonly bool _shadow;
    readonly double _dpi;
    bool _litDrawn, _pictureDrawn;
    /// <summary>The dark rim. It takes far longer to draw than the letters and has no colour, so it is kept while the colour fades.</summary>
    BitmapSource? _rim;
    BlurEffect? _blur;
    Color _color;

    /// <param name="icon">An emoji, or the name of a matching icon.</param>
    public WordVisual(string text, double size, TextFace face, string? icon = null, string? note = null, double maxWidth = 0, WordLight light = WordLight.Box, bool shadow = true)
    {
        _art = new WordArt(text, size, face, icon is not null, note, maxWidth, light);
        (_icon, _shadow) = (icon, shadow);
        (Width, Height) = (_art.Width, _art.Height);
        if (icon is not null)
        {
            var box = _art.PictureBox;
            (_pop.CenterX, _pop.CenterY) = (box.X + box.Width / 2, box.Y + box.Height * 0.6);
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

    /// <summary>Middle of the letters, from the top.</summary>
    public double Middle => _art.Middle;

    /// <summary>Highlight is 0 (coloured text) to 1 (solid box with black text, or a brighter word).</summary>
    public void Paint(Color color, double highlight)
    {
        if (color != _color)
        {
            _color = color;
            _litDrawn = _pictureDrawn = false;
            if (_shadow) _rim ??= _art.Image(_dpi, _art.Shadow);
            Show(_face, dc => _art.DrawFace(dc, color, false), _rim);
        }
        if (highlight > 0 && !_litDrawn)
        {
            _litDrawn = true;
            Show(_lit, dc => _art.DrawLit(dc, color));
        }
        if (_lit.Opacity != highlight) _lit.Opacity = highlight;
    }

    void Show(DrawingVisual layer, Action<DrawingContext> draw, BitmapSource? under = null)
    {
        double e = _art.Edge;
        var image = _art.Image(_dpi, draw);
        using var dc = layer.RenderOpen();
        var place = new Rect(-e, -e, image.Width, image.Height);
        if (under is not null) dc.DrawImage(under, place);
        dc.DrawImage(image, place);
    }

    /// <summary>Slide-in progress, 0 (just starting) to 1 (settled).</summary>
    public void Enter(double p)
    {
        if (p <= 0) { Opacity = 0; return; }
        p = Math.Min(p, 1);
        double ease = 1 - Math.Pow(1 - p, 3), size = _art.Size;
        double back = 1 + 2.4 * Math.Pow(p - 1, 3) + 1.4 * Math.Pow(p - 1, 2);     // overshoots slightly, then settles
        Opacity = Math.Min(1, p * 2.4);
        _scale.ScaleX = 1 + 0.26 * (1 - back);
        _scale.ScaleY = 1 - 0.20 * (1 - ease);
        _move.X = (1 - back) * size * 0.35;
        _move.Y = (1 - ease) * size * 0.45;
        SetBlur((1 - ease) * size * 0.30);
    }

    /// <summary>The picture springs up when its word is sung. Age is in seconds since then.</summary>
    public void Pop(double age)
    {
        if (_icon is null) return;
        if (!_pictureDrawn && IconArt.Get(_icon, _color) is { } picture)
        {
            _pictureDrawn = true;
            using var dc = _picture.RenderOpen();
            dc.DrawImage(picture, _art.PictureBox);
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
    public double Zoom { set => _scale.ScaleX = _scale.ScaleY = value; }

    protected override int VisualChildrenCount => 3;
    protected override Visual GetVisualChild(int index) => index switch { 0 => _face, 1 => _lit, _ => _picture };
}
