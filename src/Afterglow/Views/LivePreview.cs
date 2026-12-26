using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Afterglow.Views;

/// <summary>Something that can be dragged around in the preview. Places are shares of the screen.</summary>
sealed record Grip(string Name, Func<Rect?> Where, Action<double, double> Move, Action Home);

/// <summary>
/// A small live copy of the lyrics screen. It is painted from the very same picture, so it always shows what the screen shows.
/// </summary>
sealed class LivePreview : Grid
{
    /// <summary>Things snap to the middle of the screen when they come this close.</summary>
    const double Snap = 0.018;

    readonly Func<LyricsWindow?> _find;
    readonly IReadOnlyList<Grip> _grips;
    readonly Border _picture = new() { CornerRadius = new CornerRadius(10) };
    readonly Canvas _marks = new() { IsHitTestVisible = false, ClipToBounds = true };
    readonly TextBlock _empty = new() { Text = "The lyrics screen is not open.", TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20) };
    LyricsWindow? _of;
    Grip? _held, _over;
    Vector _offset;
    bool _moved;
    /// <summary>A click on the picture itself, as shares of the screen; true when something happened.</summary>
    public Func<Point, bool>? Clicked { get; init; }

    public LivePreview(Func<LyricsWindow?> find, IReadOnlyList<Grip> grips)
    {
        (_find, _grips) = (find, grips);
        (Background, SnapsToDevicePixels) = (Brushes.Transparent, true);
        Children.Add(new Border { CornerRadius = new CornerRadius(10), Background = Brushes.Black });
        Children.Add(_empty);
        Children.Add(_picture);
        Children.Add(new Border { CornerRadius = new CornerRadius(10), BorderBrush = new SolidColorBrush(Color.FromArgb(0x3A, 255, 255, 255)), BorderThickness = new Thickness(1), IsHitTestVisible = false });
        Children.Add(_marks);
        System.Windows.Automation.AutomationProperties.SetName(this, "Live preview of the lyrics screen");
        Attach();
    }

    /// <summary>The window that shows the lyrics can change, for example when the screens are swapped or unplugged.</summary>
    public void Attach()
    {
        var now = _find();
        if (now != _of)
        {
            _of = now;
            _picture.Background = now is null ? null : new VisualBrush(now.Live) { Stretch = Stretch.Uniform };
            _empty.Visibility = now is null ? Visibility.Visible : Visibility.Hidden;
        }
        InvalidateMeasure();
    }

    public void Detach() { _of = null; _picture.Background = null; }

    protected override Size MeasureOverride(Size room)
    {
        double shape = _of is { ActualWidth: > 0, ActualHeight: > 0 } w ? w.ActualHeight / w.ActualWidth : 9.0 / 16;
        double width = double.IsInfinity(room.Width) ? 340 : room.Width, height = Math.Min(width * shape, 250);
        var size = new Size(height / shape, height);
        base.MeasureOverride(size);
        return size;
    }

    Point Share(MouseEventArgs e) { var p = e.GetPosition(this); return new Point(p.X / Math.Max(1, ActualWidth), p.Y / Math.Max(1, ActualHeight)); }

    /// <summary>What is under the mouse; the smaller one when two lie on top of each other.</summary>
    Grip? At(Point p) => _grips.Where(g => g.Where() is { } r && r.Contains(p)).OrderBy(g => { var r = g.Where()!.Value; return r.Width * r.Height; }).FirstOrDefault();

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (_of is null) return;
        if (e.ClickCount == 2 && At(Share(e)) is { } home) { home.Home(); Mark(); return; }
        Press(Share(e));
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_of is null) return;
        var p = Share(e);
        if (IsMouseCaptured) { Drag(p); return; }
        _over = At(p);
        Cursor = _over is null ? Cursors.Arrow : Cursors.SizeAll;
        Mark();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!IsMouseCaptured) return;
        ReleaseMouseCapture();
        Release(Share(e));
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (IsMouseCaptured) return;
        _over = null;
        Mark();
    }

    Point _from;

    internal void Press(Point p)
    {
        (_held, _moved, _from) = (At(p), false, p);
        if (_held?.Where() is { } r) _offset = new Point(r.X + r.Width / 2, r.Y + r.Height / 2) - p;
        Mark();
    }

    internal void Drag(Point p)
    {
        if (_held is null) return;
        // A click is not a drag, even with an unsteady hand.
        if (!_moved && (p - _from).Length < 0.012) return;
        _moved = true;
        var to = p + _offset;
        double x = Math.Abs(to.X - 0.5) < Snap ? 0.5 : to.X, y = Math.Abs(to.Y - 0.5) < Snap ? 0.5 : to.Y;
        _held.Move(Math.Round(Math.Clamp(x, 0.1, 0.9), 4), Math.Round(Math.Clamp(y, 0.1, 0.9), 4));
        Mark();
    }

    internal void Release(Point p)
    {
        bool click = !_moved;
        _held = null;
        if (click) Clicked?.Invoke(p);
        Mark();
    }

    /// <summary>A frame around what is held or under the mouse, and lines when it is in the middle.</summary>
    void Mark()
    {
        _marks.Children.Clear();
        if ((_held ?? _over) is not { } g || g.Where() is not { } r) return;
        double w = ActualWidth, h = ActualHeight;
        var line = new SolidColorBrush(Color.FromArgb(_held is null ? (byte)130 : (byte)230, 255, 255, 255));
        var frame = new System.Windows.Shapes.Rectangle { Width = r.Width * w, Height = r.Height * h, RadiusX = 6, RadiusY = 6, Stroke = line, StrokeThickness = 1.2, StrokeDashArray = [4, 3] };
        Canvas.SetLeft(frame, r.X * w);
        Canvas.SetTop(frame, r.Y * h);
        _marks.Children.Add(frame);
        var name = new Border { Background = new SolidColorBrush(Color.FromArgb(200, 18, 17, 24)), CornerRadius = new CornerRadius(5), Padding = new Thickness(6, 1, 6, 2), Child = new TextBlock { Text = g.Name, FontSize = 11, Foreground = Brushes.White } };
        name.Measure(new Size(200, 40));
        Canvas.SetLeft(name, Math.Clamp(r.X * w + 5, 0, Math.Max(0, w - name.DesiredSize.Width)));
        Canvas.SetTop(name, Math.Clamp(r.Y * h + 5, 0, Math.Max(0, h - name.DesiredSize.Height)));
        _marks.Children.Add(name);
        if (_held is null) return;
        if (Math.Abs(r.X + r.Width / 2 - 0.5) < 0.001) _marks.Children.Add(new System.Windows.Shapes.Line { X1 = w / 2, X2 = w / 2, Y2 = h, Stroke = line, StrokeThickness = 1 });
        if (Math.Abs(r.Y + r.Height / 2 - 0.5) < 0.001) _marks.Children.Add(new System.Windows.Shapes.Line { Y1 = h / 2, Y2 = h / 2, X2 = w, Stroke = line, StrokeThickness = 1 });
    }
}
