using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Afterglow.Services;

namespace Afterglow.Views;

/// <summary>"Up next", small and in a corner, shortly before the DJ changes the song.</summary>
sealed class NextCard : Border
{
    /// <summary>Its size on a 1080-high screen.</summary>
    public const double Wide = 330, High = 84;
    /// <summary>Seconds before the change.</summary>
    const double Early = 12;
    readonly Border _cover = new() { CornerRadius = new CornerRadius(8) };
    readonly TextBlock _head = Line(FontWeights.SemiBold, 0xB0), _title = Line(FontWeights.SemiBold, 0xFF), _artist = Line(FontWeights.Normal, 0xC0);
    readonly TranslateTransform _move = new();
    (string, string, ImageSource?) _shown;
    double _on, _unit;

    public NextCard()
    {
        (IsHitTestVisible, Opacity, CornerRadius, RenderTransform, VerticalAlignment, Visibility) = (false, 0, new CornerRadius(16), _move, VerticalAlignment.Top, Visibility.Collapsed);
        Background = new SolidColorBrush(Color.FromArgb(0x8C, 0x10, 0x0F, 0x16));
        BorderBrush = new SolidColorBrush(Color.FromArgb(0x24, 255, 255, 255));
        BorderThickness = new Thickness(1);
        _head.Text = "UP NEXT";
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _head, _title, _artist } };
        var row = new DockPanel { Children = { _cover, words } };
        DockPanel.SetDock(_cover, Dock.Left);
        Child = row;
        RenderOptions.SetBitmapScalingMode(_cover, BitmapScalingMode.HighQuality);
    }

    static TextBlock Line(FontWeight weight, byte strength) => new() { FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI"), FontWeight = weight, Foreground = new SolidColorBrush(Color.FromArgb(strength, 255, 255, 255)), TextTrimming = TextTrimming.CharacterEllipsis };

    internal bool Shows => _on > 0;
    internal string Text => _title.Text;

    /// <param name="left">The clock is on the right, so the card goes to the other side.</param>
    public void Update(UpNext? next, double unit, bool left, double dt)
    {
        bool on = next is { In: <= Early };
        _on = on ? Math.Min(1, _on + dt / 0.5) : Math.Max(0, _on - dt / 0.4);
        if (_on == 0) { if (Visibility != Visibility.Collapsed) (Visibility, Opacity, _shown) = (Visibility.Collapsed, 0, default); return; }
        Visibility = Visibility.Visible;
        if (on && _shown != (next!.Title, next.Artist, next.Cover))
        {
            _shown = (next.Title, next.Artist, next.Cover);
            (_title.Text, _artist.Text) = (next.Title, next.Artist);
            _artist.Visibility = next.Artist.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            _cover.Background = next.Cover is null ? new SolidColorBrush(Color.FromRgb(46, 44, 56)) : new ImageBrush(next.Cover) { Stretch = Stretch.UniformToFill };
        }
        if (_unit != unit)
        {
            _unit = unit;
            (Width, Height, Padding) = (Wide * unit, High * unit, new Thickness(10 * unit));
            _cover.Width = _cover.Height = (High - 22) * unit;
            _cover.Margin = new Thickness(0, 0, 12 * unit, 0);
            (_head.FontSize, _title.FontSize, _artist.FontSize) = (Math.Max(8, 11 * unit), Math.Max(10, 18 * unit), Math.Max(9, 14.5 * unit));
        }
        HorizontalAlignment = left ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        Margin = new Thickness(44 * unit, 30 * unit, 44 * unit, 0);
        double e = 1 - Math.Pow(1 - _on, 3);
        Opacity = e;
        _move.X = (left ? -1 : 1) * (1 - e) * 60 * unit;
    }
}

/// <summary>Stars that rush by while one planet turns into the next.</summary>
sealed class Streaks : FrameworkElement
{
    const int Many = 130;
    readonly (double Angle, double At, double Pace, double Wide)[] _stars;
    readonly Pen[] _pens = new Pen[6];
    double _speed, _time;

    public Streaks()
    {
        IsHitTestVisible = false;
        var r = new Random(4);
        _stars = [.. Enumerable.Range(0, Many).Select(_ => (r.NextDouble() * 2 * Math.PI, r.NextDouble(), 0.6 + r.NextDouble(), r.NextDouble()))];
        for (int i = 0; i < _pens.Length; i++) { _pens[i] = new Pen(new SolidColorBrush(Color.FromArgb((byte)(40 + i * 34), 226, 234, 255)), 1 + i * 0.32) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }; _pens[i].Freeze(); }
    }

    /// <param name="speed">0 is at rest, and nothing is drawn; 1 is as fast as it gets.</param>
    public void Update(double speed, double dt)
    {
        if (speed <= 0.001 && _speed <= 0.001) return;
        _speed = speed;
        _time += dt * (0.15 + 0.75 * speed);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_speed <= 0.001 || ActualWidth <= 0) return;
        double w = ActualWidth, h = ActualHeight, far = Math.Sqrt(w * w + h * h) / 2;
        var middle = new Point(w / 2, h * 0.52);
        foreach (var (angle, at, pace, wide) in _stars)
        {
            // Slowly in the distance, quickly nearby
            double z = (at + _time * pace) % 1, near = z * z, length = near * _speed * 0.28 + 0.002;
            double shine = _speed * Math.Min(1, z * 2.4) * Math.Min(1, (1 - z) * 5);
            int pen = (int)(shine * wide * 6);
            if (shine < 0.08) continue;
            var way = new Vector(Math.Cos(angle), Math.Sin(angle));
            dc.DrawLine(_pens[Math.Clamp(pen, 0, _pens.Length - 1)], middle + way * far * (0.06 + 0.98 * near), middle + way * far * (0.06 + 0.98 * near + length));
        }
    }
}
