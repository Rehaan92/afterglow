using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

/// <summary>
/// Turns the downloaded planet maps into the files in src/Afterglow/Assets/sky. Only needed to make those again; see Assets/sky/CREDITS.txt for where the maps come from.
/// </summary>
static class SkyMaker
{
    sealed record Pix(byte[] Data, int W, int H);

    static Pix Load(string file, int width, int height)
    {
        var b = new BitmapImage();
        b.BeginInit();
        (b.CacheOption, b.CreateOptions, b.DecodePixelWidth, b.DecodePixelHeight, b.UriSource) = (BitmapCacheOption.OnLoad, BitmapCreateOptions.IgnoreColorProfile, width, height, new Uri(Path.GetFullPath(file)));
        b.EndInit();
        var c = new FormatConvertedBitmap(b, PixelFormats.Bgra32, null, 0);
        var d = new byte[width * height * 4];
        c.CopyPixels(d, width * 4, 0);
        return new Pix(d, width, height);
    }

    static void Save(Pix p, string file, int quality)
    {
        BitmapEncoder e = file.EndsWith(".png") ? new PngBitmapEncoder() : new JpegBitmapEncoder { QualityLevel = quality };
        e.Frames.Add(BitmapFrame.Create(BitmapSource.Create(p.W, p.H, 96, 96, PixelFormats.Bgra32, null, p.Data, p.W * 4)));
        using var f = File.Create(file);
        e.Save(f);
        Console.WriteLine($"{Path.GetFileName(file)} {p.W}x{p.H} {f.Length / 1024} KB");
    }

    /// <summary>Many pictures on one sheet, to look at them together.</summary>
    public static void Sheet(string to, int columns, int width, string[] files)
    {
        var all = files.Select(f => { var b = new BitmapImage(); b.BeginInit(); (b.CacheOption, b.UriSource) = (BitmapCacheOption.OnLoad, new Uri(Path.GetFullPath(f))); b.EndInit(); return b; }).ToList();
        double height = all.Max(b => (double)b.PixelHeight * width / b.PixelWidth);
        var v = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.HighQuality);
        using (var d = v.RenderOpen())
            for (int i = 0; i < all.Count; i++) d.DrawImage(all[i], new Rect(i % columns * width, i / columns * height, width, (double)all[i].PixelHeight * width / all[i].PixelWidth));
        var r = new RenderTargetBitmap(columns * width, (int)(height * ((all.Count + columns - 1) / columns)), 96, 96, PixelFormats.Pbgra32);
        r.Render(v);
        var e = new PngBitmapEncoder();
        e.Frames.Add(BitmapFrame.Create(r));
        using var f = File.Create(to);
        e.Save(f);
    }

    public static void Run(string raw, string to, string only)
    {
        Directory.CreateDirectory(to);
        string R(string n) => Path.Combine(raw, n);
        string O(string n) => Path.Combine(to, n);
        void Plain(string name, string from, int w, int q = 80) { if (only is "" || only.Split(',').Contains(name)) { Save(Load(R(from), w, w / 2), O(name + ".jpg"), q); GC.Collect(); } }
        bool Want(string name) => only is "" || only.Split(',').Contains(name);

        if (Want("earth"))
        {
            var day = Load(R("8k_earth_daymap.jpg"), 6144, 3072);
            var cloud = Load(R("8k_earth_clouds.jpg"), 6144, 3072);
            Parallel.For(0, day.H, y =>
            {
                for (int i = y * day.W * 4, end = i + day.W * 4; i < end; i += 4)
                {
                    double a = Math.Pow(cloud.Data[i] / 255.0, 0.9) * 0.92;
                    for (int c = 0; c < 3; c++) day.Data[i + c] = (byte)(day.Data[i + c] * (1 - a) + 250 * a);
                }
            });
            Save(day, O("earth.jpg"), 80);
            GC.Collect();
        }
        Plain("earth-night", "8k_earth_nightmap.jpg", 3072, 78);
        Plain("moon", "8k_moon.jpg", 6144, 76);
        Plain("mars", "8k_mars.jpg", 6144, 78);
        Plain("mercury", "8k_mercury.jpg", 5120, 74);
        Plain("jupiter", "8k_jupiter.jpg", 6144, 82);
        Plain("saturn", "8k_saturn.jpg", 4096, 82);
        Plain("sun", "8k_sun.jpg", 4096, 80);
        Plain("venus", "4k_venus_atmosphere.jpg", 4096, 80);
        Plain("uranus", "2k_uranus.jpg", 2048, 85);
        Plain("neptune", "2k_neptune.jpg", 2048, 85);
        if (Want("milkyway"))
        {
            // The middle of the panorama, in the shape of a screen
            var p = Load(R("eso.jpg"), 6000, 3000);
            const int w = 3840, h = 2160;
            var cut = new byte[w * h * 4];
            for (int y = 0; y < h; y++) Buffer.BlockCopy(p.Data, ((y + (3000 - h) / 2) * 6000 + (6000 - w) / 2) * 4, cut, y * w * 4, w * 4);
            Save(new Pix(cut, w, h), O("milkyway.jpg"), 80);
        }
        if (Want("nebula")) Save(Load(R("nebula.jpg"), 3840, 2224), O("nebula.jpg"), 82);
        if (Want("ring"))
        {
            var p = Load(R("ring.png"), 2048, 125);
            // One row is enough: the rings are the same all the way round.
            var row = new byte[2048 * 4 * 4];
            for (int y = 0; y < 4; y++) Buffer.BlockCopy(p.Data, 60 * 2048 * 4, row, y * 2048 * 4, 2048 * 4);
            Save(new Pix(row, 2048, 4), O("ring.png"), 0);
        }
        if (Want("pluto"))
        {
            // New Horizons never saw the far south, which is black in the map. It is filled with the colours above it, blurred more and more.
            const int w = 4096, h = 2048;
            var p = Load(R("PIA11707.jpg"), w, h);
            var mean = new double[3]; long n = 0;
            for (int y = h / 3; y < h / 2; y += 4) for (int x = 0; x < w; x += 4) { for (int c = 0; c < 3; c++) mean[c] += p.Data[(y * w + x) * 4 + c]; n++; }
            for (int c = 0; c < 3; c++) mean[c] = mean[c] / n * 0.85;
            var edge = new int[w];
            for (int x = 0; x < w; x++) { int y = h - 1; while (y > h / 2 && p.Data[(y * w + x) * 4] + p.Data[(y * w + x) * 4 + 1] + p.Data[(y * w + x) * 4 + 2] < 60) y--; edge[x] = Math.Min(y - 26, h * 68 / 100); }
            var low = (int[])edge.Clone();
            for (int x = 0; x < w; x++) for (int k = -20; k <= 20; k++) edge[x] = Math.Min(edge[x], low[(x + k + w) % w]);
            for (int x = 0; x < w; x++)
                for (int y = edge[x]; y < h; y++)
                {
                    int down = y - edge[x], from = Math.Max(0, edge[x] - 1 - down * 3 / 4);
                    double t = Math.Clamp(down / (h * 0.16), 0, 1); t = t * t * (3 - 2 * t);
                    for (int c = 0; c < 3; c++) p.Data[(y * w + x) * 4 + c] = (byte)(p.Data[(from * w + x) * 4 + c] * (1 - t) + mean[c] * t);
                }
            Save(p, O("pluto.jpg"), 80);
        }
    }
}
