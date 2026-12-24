using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Afterglow.Core;

namespace Afterglow.Views;

/// <summary>Hue around, strength outwards. Brightness has its own slider.</summary>
public sealed class ColorWheel : FrameworkElement
{
    const int Pixels = 256;
    static readonly Lazy<BitmapSource> Disc = new(Draw);
    double _hue, _strength;

    /// <summary>The user chose something, with the mouse or the arrow keys.</summary>
    public event Action? Picked;
    public double Hue => _hue;
    public double Strength => _strength;

    public ColorWheel() => (Focusable, Cursor) = (true, Cursors.Cross);

    public void Show(double hue, double strength)
    {
        (_hue, _strength) = (hue, strength);
        InvalidateVisual();
    }

    static BitmapSource Draw()
    {
        var px = new byte[Pixels * Pixels * 4];
        double m = Pixels / 2.0;
        for (int y = 0; y < Pixels; y++)
            for (int x = 0; x < Pixels; x++)
            {
                double dx = x + 0.5 - m, dy = y + 0.5 - m, r = Math.Sqrt(dx * dx + dy * dy);
                double edge = Math.Clamp(m - r, 0, 1);              // a soft rim
                if (edge <= 0) continue;
                var c = Palette.FromHsv((Math.Atan2(dy, dx) * 180 / Math.PI + 360) % 360, Math.Min(1, r / (m - 1)), 1);
                int i = (y * Pixels + x) * 4;
                (px[i], px[i + 1], px[i + 2], px[i + 3]) = ((byte)(c.B * edge), (byte)(c.G * edge), (byte)(c.R * edge), (byte)(255 * edge));
            }
        var b = BitmapSource.Create(Pixels, Pixels, 96, 96, PixelFormats.Pbgra32, null, px, Pixels * 4);
        b.Freeze();
        return b;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double side = Math.Min(ActualWidth, ActualHeight), r = side / 2, a = _hue * Math.PI / 180;
        var m = new Point(ActualWidth / 2, ActualHeight / 2);
        dc.DrawImage(Disc.Value, new Rect(m.X - r, m.Y - r, side, side));
        var at = m + new Vector(Math.Cos(a), Math.Sin(a)) * _strength * (r - 1);
        dc.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), 4), at, 7, 7);
        dc.DrawEllipse(new SolidColorBrush(Palette.FromHsv(_hue, _strength, 1)), new Pen(Brushes.White, 2), at, 7, 7);
        if (IsKeyboardFocused) dc.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb(200, 255, 255, 255)), 1.5), m, r + 2.5, r + 2.5);
    }

    void Pick(Point p)
    {
        double dx = p.X - ActualWidth / 2, dy = p.Y - ActualHeight / 2, r = Math.Min(ActualWidth, ActualHeight) / 2;
        Show((Math.Atan2(dy, dx) * 180 / Math.PI + 360) % 360, Math.Min(1, Math.Sqrt(dx * dx + dy * dy) / (r - 1)));
        Picked?.Invoke();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { Focus(); CaptureMouse(); Pick(e.GetPosition(this)); e.Handled = true; }
    protected override void OnMouseMove(MouseEventArgs e) { if (IsMouseCaptured) Pick(e.GetPosition(this)); }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => ReleaseMouseCapture();
    protected override void OnIsKeyboardFocusedChanged(DependencyPropertyChangedEventArgs e) => InvalidateVisual();

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var (h, s) = e.Key switch { Key.Left => (-4.0, 0.0), Key.Right => (4, 0), Key.Up => (0, 0.04), Key.Down => (0, -0.04), _ => (0, 0) };
        if ((h, s) == (0, 0)) { base.OnKeyDown(e); return; }
        Show((_hue + h + 360) % 360, Math.Clamp(_strength + s, 0, 1));
        Picked?.Invoke();
        e.Handled = true;
    }
}
