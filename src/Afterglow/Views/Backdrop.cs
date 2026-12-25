using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Afterglow.Core;
using Afterglow.Services;

namespace Afterglow.Views;

/// <summary>
/// The picture behind the lyrics: the cover, sharp in the middle and melting into a blurred copy that reaches the
/// screen edges. It is put together once per song, in the background, so that showing it is just one image.
/// </summary>
public static class Backdrop
{
    /// <summary>Side of the sharp cover in the middle.</summary>
    public static double CoverSide(double width, double height) => Math.Min(width, height);

    /// <summary>How dark the layer over the picture must be for light words to stay readable on it.</summary>
    public static double Shade(BitmapSource blurred)
    {
        var px = new byte[blurred.PixelWidth * blurred.PixelHeight * 4];
        new FormatConvertedBitmap(blurred, PixelFormats.Bgra32, null, 0).CopyPixels(px, blurred.PixelWidth * 4, 0);
        var light = new List<double>();
        for (int i = 0; i < px.Length; i += 4) light.Add(Palette.Luminance(Color.FromRgb(px[i + 2], px[i + 1], px[i])));
        light.Sort();
        double bright = light[(int)(light.Count * 0.95)];
        return Math.Clamp(1 - Math.Pow(0.075 / Math.Max(bright, 0.001), 1 / 2.2), 0.30, 0.72);
    }

    /// <param name="alone">No words will be on it, so it can be brighter.</param>
    public static BitmapSource Compose(Artwork art, LyricsBackground mode, double w, double h, double scale, bool alone = false)
    {
        scale = Math.Min(scale, 2560 / Math.Max(w, h));
        var all = new Rect(0, 0, w, h);
        double shade = alone ? 0.06 : Shade(art.Blurred), side = CoverSide(w, h);
        static SolidColorBrush Black(double a) => new(Color.FromArgb((byte)(a * 255), 0, 0, 0));
        var v = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.HighQuality);
        using (var dc = v.RenderOpen())
        {
            dc.DrawRectangle(new ImageBrush(art.Blurred) { Stretch = Stretch.UniformToFill }, null, all);
            if (mode == LyricsBackground.AlbumArt)
            {
                dc.DrawRectangle(Black(0.38), null, all);
                bool wide = w >= h;
                double feather = Math.Min(0.16, Math.Abs(w - h) / Math.Max(1, side) * 0.8);
                if (feather > 0.005)
                {
                    // Soft steps, because a straight ramp still shows where it begins and ends
                    var stops = new GradientStopCollection();
                    for (int i = 0; i <= 8; i++)
                    {
                        double t = i / 8.0, a = t * t * (3 - 2 * t);
                        stops.Add(new GradientStop(Color.FromArgb((byte)(a * 255), 0, 0, 0), t * feather));
                        stops.Add(new GradientStop(Color.FromArgb((byte)(a * 255), 0, 0, 0), 1 - t * feather));
                    }
                    dc.PushOpacityMask(new LinearGradientBrush(stops, new Point(0, 0), wide ? new Point(1, 0) : new Point(0, 1)));
                }
                dc.DrawRectangle(new ImageBrush(art.Image) { Stretch = Stretch.UniformToFill }, null, new Rect((w - side) / 2, (h - side) / 2, side, side));
                if (feather > 0.005) dc.Pop();
            }
            dc.DrawRectangle(Black(shade), null, all);
            // A little darker behind the clock and towards the corners
            if (!alone) dc.DrawRectangle(new LinearGradientBrush(Color.FromArgb(105, 0, 0, 0), Color.FromArgb(0, 0, 0, 0), new Point(0, 0), new Point(0, 0.42)), null, all);
            if (!alone) dc.DrawRectangle(new RadialGradientBrush([new(Color.FromArgb(0, 0, 0, 0), 0.55), new(Color.FromArgb(90, 0, 0, 0), 1)]) { RadiusX = 0.75, RadiusY = 0.75 }, null, all);
        }
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(w * scale), (int)Math.Ceiling(h * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(v);
        bitmap.Freeze();
        return bitmap;
    }
}
