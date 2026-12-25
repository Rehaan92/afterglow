using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Afterglow.Core;

namespace Afterglow.Views;

/// <summary>The picture beside a word: a colour emoji, or a simple solid icon in the colour of the lyrics.</summary>
static class IconArt
{
    const int Pixels = 200;
    static readonly ConcurrentDictionary<(string, Color), ImageSource> Drawn = new();

    /// <summary>Null while an emoji is still being drawn.</summary>
    public static ImageSource? Get(string icon, Color color)
    {
        if (icon[0] != IconShapes.Mark) return EmojiArt.Get(icon);
        if (Drawn.TryGetValue((icon, color), out var done)) return done;
        if (Drawn.Count > 80) Drawn.Clear();
        return Drawn[(icon, color)] = Draw(IconShapes.Get(icon[1..]), color);
    }

    static RenderTargetBitmap Draw(Geometry shape, Color color)
    {
        const double edge = 1.2, scale = Pixels / (24 + edge * 2);
        var v = new DrawingVisual { Transform = new MatrixTransform(scale, 0, 0, scale, edge * scale, edge * scale) };
        using (var dc = v.RenderOpen())
        {
            // The same soft rim as the letters have
            foreach (double reach in new[] { 2.4, 1.8, 1.2 })
                dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(30, 0, 0, 0)), reach) { LineJoin = PenLineJoin.Round }, shape);
            dc.DrawGeometry(new SolidColorBrush(color), null, shape);
        }
        var b = new RenderTargetBitmap(Pixels, Pixels, 96, 96, PixelFormats.Pbgra32);
        b.Render(v);
        b.Freeze();
        return b;
    }
}
