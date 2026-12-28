using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Image = System.Windows.Controls.Image;

namespace Afterglow.Glow;

/// <summary>
/// The edge light inside a full-screen view. Transparent windows on top of a moving picture make Windows put the screen together
/// from several parts, which costs it a third of its frames. Where Afterglow covers the whole display anyway, the light is a part
/// of that picture instead.
/// </summary>
sealed class GlowLayer : Canvas
{
    sealed class Edge { public required GlowStrip Strip; public required WriteableBitmap Picture; public int Seen; }

    readonly List<Edge> _edges = [];
    int _waiting;

    public GlowLayer() => IsHitTestVisible = false;

    internal int Uploads { get; private set; }

    /// <summary>Call on the UI thread.</summary>
    public void Set(IEnumerable<GlowStrip> strips)
    {
        Children.Clear();
        _edges.Clear();
        foreach (var s in strips)
        {
            double k = s.Display.Scale;
            var picture = new WriteableBitmap(s.Width, s.Height, 96 * k, 96 * k, PixelFormats.Pbgra32, null);
            var image = new Image { Source = picture, Width = s.Width / k, Height = s.Height / k, Stretch = Stretch.Fill };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.Linear);
            SetLeft(image, s.X / k);
            SetTop(image, s.Y / k);
            Children.Add(image);
            _edges.Add(new Edge { Strip = s, Picture = picture });
        }
    }

    /// <summary>A strip has new pixels. From any thread.</summary>
    public void Arrived()
    {
        if (Interlocked.Exchange(ref _waiting, 1) == 0) Dispatcher.BeginInvoke(DispatcherPriority.Render, Show);
    }

    void Show()
    {
        Volatile.Write(ref _waiting, 0);
        bool late = false;
        foreach (var e in _edges) if (e.Strip.Take(e.Picture, ref e.Seen)) Uploads++; else late |= e.Strip.Waits(e.Seen);
        // The last picture must arrive in the end, or a light that goes out would stay on.
        if (late) Again();
    }

    async void Again() { await Task.Delay(8); Arrived(); }
}
