using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Afterglow.Core;

namespace Afterglow.Services;

public static class ArtworkLoader
{
    /// <summary>Decodes art and derives its colours and blurred copy. Safe on any thread.</summary>
    public static Artwork? Load(byte[] bytes, bool spotify)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            image.StreamSource = new MemoryStream(bytes);
            image.EndInit();
            image.Freeze();
            return FromBitmap(spotify ? TrimSpotifyFrame(image) : image);
        }
        catch (Exception ex)
        {
            Log.Write("Album art", ex);
            return null;
        }
    }

    public static Artwork FromBitmap(BitmapSource image)
    {
        if (image.CanFreeze) image.Freeze();              // the background picture is made on another thread
        var small = Pixels(image, 64, 64);
        var colors = Palette.Extract(small);
        // Blurring a tiny copy and letting the GPU stretch it costs nothing per frame.
        for (int i = 0; i < 3; i++) small = BoxBlur(small, 64, 64, 4);
        for (int i = 3; i < small.Length; i += 4) small[i] = 255;
        var blurred = BitmapSource.Create(64, 64, 96, 96, PixelFormats.Bgra32, null, small, 64 * 4);
        blurred.Freeze();
        return new Artwork(image, blurred, colors);
    }

    static byte[] Pixels(BitmapSource source, int w, int h)
    {
        var scaled = new TransformedBitmap(source, new ScaleTransform((double)w / source.PixelWidth, (double)h / source.PixelHeight));
        var bgra = new FormatConvertedBitmap(scaled, PixelFormats.Bgra32, null, 0);
        // Scaling can round to one pixel fewer than asked for.
        int rw = Math.Min(w, bgra.PixelWidth), rh = Math.Min(h, bgra.PixelHeight);
        var data = new byte[w * h * 4];
        bgra.CopyPixels(new Int32Rect(0, 0, rw, rh), data, w * 4, 0);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if (x >= rw || y >= rh)
                    Buffer.BlockCopy(data, (Math.Min(y, rh - 1) * w + Math.Min(x, rw - 1)) * 4, data, (y * w + x) * 4, 4);
        return data;
    }

    static byte[] BoxBlur(byte[] src, int w, int h, int r)
    {
        byte[] Pass(byte[] s, bool horizontal)
        {
            var d = new byte[s.Length];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    for (int c = 0; c < 4; c++)
                    {
                        int sum = 0;
                        for (int k = -r; k <= r; k++)
                        {
                            int xx = horizontal ? Math.Clamp(x + k, 0, w - 1) : x;
                            int yy = horizontal ? y : Math.Clamp(y + k, 0, h - 1);
                            sum += s[(yy * w + xx) * 4 + c];
                        }
                        d[(y * w + x) * 4 + c] = (byte)(sum / (2 * r + 1));
                    }
            return d;
        }
        return Pass(Pass(src, true), false);
    }

    /// <summary>
    /// Some Spotify versions send a 300x300 picture with the cover inset at 233x233 above a
    /// branding strip. Crop to the cover, but only when the margins really are plain.
    /// </summary>
    static BitmapSource TrimSpotifyFrame(BitmapSource image)
    {
        if (image.PixelWidth != 300 || image.PixelHeight != 300) return image;
        var bgra = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        var px = new byte[300 * 300 * 4];
        bgra.CopyPixels(px, 300 * 4, 0);
        for (int y = 5; y < 295; y += 5)
            foreach (int x in new[] { 3, 15, 28, 272, 285, 296 })
                for (int c = 0; c < 4; c++)
                    if (Math.Abs(px[(y * 300 + x) * 4 + c] - px[(5 * 300 + 3) * 4 + c]) > 6) return image;
        // A cover that is simply plain at the sides also passes the check above, so require the strip too.
        bool strip = false;
        for (int y = 245; y < 292 && !strip; y++)
            for (int x = 40; x < 260 && !strip; x += 2)
                strip = Math.Abs(px[(y * 300 + x) * 4 + 1] - px[(5 * 300 + 3) * 4 + 1]) > 40;
        if (!strip) return image;
        var crop = new CroppedBitmap(image, new Int32Rect(34, 1, 232, 232));
        crop.Freeze();
        return crop;
    }
}
