using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Afterglow.Core;

namespace Afterglow.Views;

/// <summary>A made-up little map with a pin on it. Everything is drawn here from the name of the place; nothing is looked up.</summary>
sealed class MapCard : FrameworkElement
{
    readonly Places.Mention _place;
    readonly double _u, _dpi;
    readonly TextFace _face;
    readonly DrawingVisual _map = new(), _shadow = new(), _pin = new();
    readonly MatrixTransform _drop = new(), _under = new();
    readonly Point _tip;

    public MapCard(Places.Mention place, double width, double height, double unit, TextFace face, double dpi)
    {
        (_place, _u, _face, _dpi, Width, Height) = (place, unit, face, dpi, width, height);
        _tip = new Point(width * 0.5, height * 0.70);
        _pin.Transform = _drop;
        _shadow.Transform = _under;
        AddVisualChild(_map);
        AddVisualChild(_shadow);
        AddVisualChild(_pin);
    }

    protected override int VisualChildrenCount => 3;
    protected override Visual GetVisualChild(int index) => index switch { 0 => _map, 1 => _shadow, _ => _pin };

    /// <summary>The pin falls onto the map and bounces once.</summary>
    public void Update(double age)
    {
        double fall = Math.Clamp((age - 0.12) / 0.30, 0, 1), after = Math.Max(0, age - 0.42);
        double up = (1 - fall * fall) * 150 * _u + Math.Exp(-7 * after) * Math.Abs(Math.Sin(after * 11)) * 16 * _u * (after > 0 ? 1 : 0);
        double squash = after is > 0 and < 0.16 ? 0.10 * Math.Sin(after / 0.16 * Math.PI) : 0;
        _drop.Matrix = new Matrix(1 + squash, 0, 0, 1 - squash, _tip.X, _tip.Y - up);
        _pin.Opacity = Math.Clamp((age - 0.10) / 0.08, 0, 1);
        double near = 1 - Math.Clamp(up / (150 * _u), 0, 1);
        _under.Matrix = new Matrix(0.5 + 0.5 * near, 0, 0, 0.5 + 0.5 * near, _tip.X, _tip.Y);
        _shadow.Opacity = near;
    }

    public void Paint(Color accent, Color tint, Color ink)
    {
        var picture = new DrawingVisual();
        using (var dc = picture.RenderOpen()) Draw(dc, accent, tint);
        var b = new RenderTargetBitmap((int)Math.Ceiling(Width * _dpi), (int)Math.Ceiling(Height * _dpi), 96 * _dpi, 96 * _dpi, PixelFormats.Pbgra32);
        b.Render(picture);
        b.Freeze();
        using (var dc = _map.RenderOpen()) dc.DrawImage(b, new Rect(0, 0, Width, Height));
        using (var dc = _shadow.RenderOpen()) dc.DrawEllipse(new RadialGradientBrush(Color.FromArgb(150, 0, 0, 0), Color.FromArgb(0, 0, 0, 0)), null, default, 24 * _u, 9 * _u);
        using (var dc = _pin.RenderOpen())
        {
            // The tip is at 0,0 and the head above it.
            double k = 4.6 * _u;
            var body = Geometry.Parse("F1 M0 0 C-3 -5 -9 -9 -9 -15.6 A9 9 0 0 1 9 -15.6 C9 -9 3 -5 0 0 Z").Clone();
            body.Transform = new ScaleTransform(k, k);
            dc.DrawGeometry(Solid(accent), new Pen(Solid(Palette.Lerp(accent, Colors.White, 0.75)), 3 * _u) { LineJoin = PenLineJoin.Round }, body);
            var icon = IconShapes.Get(_place.Icon).Clone();
            double side = 11.4 * k / 24;
            icon.Transform = new MatrixTransform(side, 0, 0, side, -12 * side, -15.6 * k - 12 * side);
            dc.DrawGeometry(Solid(ink), null, icon);
        }
    }

    static SolidColorBrush Solid(Color c, double alpha = 1) { var b = new SolidColorBrush(Color.FromArgb((byte)(alpha * 255), c.R, c.G, c.B)); b.Freeze(); return b; }

    /// <summary>Water stays bluish and parks greenish, with a hint of the album.</summary>
    static double Towards(double hue, double to) => (to + ((hue - to + 540) % 360 - 180) * 0.12 + 360) % 360;

    void Draw(DrawingContext dc, Color accent, Color tint)
    {
        int seed = 17;
        foreach (char c in _place.Label) seed = unchecked(seed * 31 + c);
        var random = new Random(seed);
        double w = Width, h = Height, u = _u;
        var (hue, sat, _) = Palette.ToHsv(tint.R, tint.G, tint.B);
        Color land = Palette.FromHsv(hue, sat * 0.75, 0.17), street = Palette.FromHsv(hue, sat * 0.5, 0.30), main = Palette.FromHsv(hue, sat * 0.35, 0.44),
            water = Palette.FromHsv(Towards(hue, 205), 0.55, 0.36), park = Palette.FromHsv(Towards(hue, 140), 0.42, 0.27);
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h), 24 * u, 24 * u));
        dc.DrawRectangle(Solid(land), null, new Rect(0, 0, w, h));

        // Streets at an angle, with a gap here and there
        double turn = (random.NextDouble() - 0.5) * 50, big = Math.Sqrt(w * w + h * h);
        dc.PushTransform(new RotateTransform(turn, w / 2, h / 2));
        for (int k = 0; k < 3; k++)
        {
            double pw = (70 + random.NextDouble() * 90) * u, ph = (50 + random.NextDouble() * 60) * u;
            dc.DrawRoundedRectangle(Solid(park), null, new Rect(random.NextDouble() * w, random.NextDouble() * h, pw, ph), 12 * u, 12 * u);
        }
        var thin = new Pen(Solid(street), 3 * u);
        var wide = new Pen(Solid(main), 7 * u);
        for (double x = w / 2 - big / 2; x < w / 2 + big / 2; x += (34 + random.NextDouble() * 26) * u) dc.DrawLine(random.NextDouble() < 0.2 ? wide : thin, new Point(x, h / 2 - big / 2), new Point(x, h / 2 + big / 2));
        for (double y = h / 2 - big / 2; y < h / 2 + big / 2; y += (30 + random.NextDouble() * 24) * u) dc.DrawLine(random.NextDouble() < 0.2 ? wide : thin, new Point(w / 2 - big / 2, y), new Point(w / 2 + big / 2, y));
        dc.Pop();

        // The sea on one side, or a river through the middle
        bool coast = _place.Icon is "wave" or "sun" or "boat" or "bridge" || random.NextDouble() < 0.3;
        double at = coast ? w * (0.74 + 0.08 * random.NextDouble()) : w * (0.18 + 0.12 * random.NextDouble()), sway = 34 * u;
        var shore = new StreamGeometry();
        using (var g = shore.Open())
        {
            g.BeginFigure(new Point(at + sway, -10), coast, coast);
            g.BezierTo(new Point(at - sway * 2, h * 0.3), new Point(at + sway * 2.4, h * 0.6), new Point(at - sway, h + 10), true, true);
            if (coast) { g.LineTo(new Point(w + 10, h + 10), false, false); g.LineTo(new Point(w + 10, -10), false, false); }
        }
        if (coast) dc.DrawGeometry(Solid(water), new Pen(Solid(Palette.Lerp(water, Colors.White, 0.22)), 3 * u), shore);
        else
        {
            dc.DrawGeometry(null, new Pen(Solid(water), 30 * u), shore);
            dc.DrawLine(new Pen(Solid(main), 7 * u), new Point(0, h * 0.62), new Point(at + 60 * u, h * 0.54));
        }

        // The way there
        var route = new StreamGeometry();
        using (var g = route.Open())
        {
            g.BeginFigure(new Point(-6, h * (0.2 + 0.3 * random.NextDouble())), false, false);
            g.BezierTo(new Point(w * 0.18, h * 0.05), new Point(w * 0.26, h * 1.02), _tip, true, true);
        }
        dc.DrawGeometry(null, new Pen(Solid(accent, 0.9), 5 * u) { DashStyle = new DashStyle([1.4, 1.6], 0), DashCap = PenLineCap.Round, StartLineCap = PenLineCap.Round }, route);

        var label = new FormattedText(_place.Label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 25 * u, Solid(Colors.White), 1.0) { MaxTextWidth = w * 0.7, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
        double lh = 40 * u, lw = label.WidthIncludingTrailingWhitespace + 30 * u;
        dc.DrawRoundedRectangle(Solid(Color.FromRgb(8, 7, 12), 0.78), null, new Rect((w - lw) / 2, h - lh - 9 * u, lw, lh), lh / 2, lh / 2);
        dc.DrawText(label, new Point((w - lw) / 2 + 15 * u, h - lh - 9 * u + (lh - label.Height) / 2));
        dc.Pop();
    }
}
