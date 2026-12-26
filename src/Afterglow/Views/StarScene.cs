using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Afterglow.Services;
using Rectangle = System.Windows.Shapes.Rectangle;

namespace Afterglow.Views;

/// <summary>A clear night: stars that turn slowly and twinkle, with or without shooting stars. All of it is drawn, there is no picture.</summary>
sealed class StarScene : SpaceScene
{
    /// <summary>Seconds a shooting star can be seen.</summary>
    const double Flight = 0.95;
    static readonly double[] Every = [5.3, 8.9, 13.7];

    readonly RotateTransform _turn = new();
    readonly Image[] _bright = new Image[2];
    readonly Rectangle[] _trails = [];
    readonly double _w, _h;

    public static async Task<StarScene> Make(bool shooting, double w, double h, double scale)
    {
        // Square and as wide as the screen is from corner to corner, so that it can turn all the way round.
        double side = Math.Ceiling(Math.Sqrt(w * w + h * h));
        int px = (int)Math.Min(2800, side * scale);
        double dot = px / side;
        var layers = await Task.WhenAll(Task.Run(() => Dots(px, dot, 11, 6200, 0.55, 1.1, true)), Task.Run(() => Dots(px, dot, 23, 620, 1.0, 2.5, false)), Task.Run(() => Dots(px, dot, 37, 480, 1.0, 2.9, false)));
        return new StarScene(shooting, w, h, side, layers);
    }

    StarScene(bool shooting, double w, double h, double side, BitmapSource[] layers)
    {
        (_w, _h, Width, Height, ClipToBounds, Light) = (w, h, w, h, true, 0.16);
        var sky = new Canvas { Width = side, Height = side, RenderTransform = _turn, RenderTransformOrigin = new Point(0.5, 0.5) };
        SetLeft(sky, (w - side) / 2);
        SetTop(sky, (h - side) / 2);
        for (int i = 0; i < 3; i++)
        {
            var image = new Image { Source = layers[i], Width = side, Height = side };
            sky.Children.Add(image);
            if (i > 0) _bright[i - 1] = image;
        }
        Children.Add(sky);
        if (!shooting) return;
        _trails = new Rectangle[Every.Length];
        for (int i = 0; i < _trails.Length; i++)
        {
            var fill = new LinearGradientBrush([new(Color.FromArgb(0, 170, 200, 255), 0), new(Color.FromArgb(120, 190, 215, 255), 0.7), new(Colors.White, 1)], new Point(0, 0.5), new Point(1, 0.5));
            fill.Freeze();
            double thick = Math.Max(1.4, h * 0.0026);
            var t = new Rectangle { Width = w * 0.17, Height = thick, RadiusX = thick / 2, RadiusY = thick / 2, Fill = fill, Opacity = 0, RenderTransformOrigin = new Point(1, 0.5), RenderTransform = new RotateTransform() };
            Children.Add(t);
            _trails[i] = t;
        }
    }

    /// <summary>For the checks: how many shooting stars can be seen now.</summary>
    internal int Trails => _trails.Count(t => t.Opacity > 0.05);
    internal double Angle => _turn.Angle;

    public override void Update(in SpaceMoment m, Settings s)
    {
        double time = m.Turn + m.Drift * 0.75;
        _turn.Angle = time * 0.2 % 360;
        for (int i = 0; i < 2; i++) _bright[i].Opacity = Math.Min(1, 0.72 + 0.22 * Math.Sin(time * (0.9 + 0.35 * i) + i * 2) + 0.3 * m.Beat);
        for (int i = 0; i < _trails.Length; i++)
        {
            // The first one is on its way when the picture appears.
            double at = time + (i == 0 ? 0.5 * Flight : Every[i] * 0.45), share = at % Every[i] / Flight;
            var trail = _trails[i];
            if (share >= 1) { trail.Opacity = 0; continue; }
            var r = new Random(i * 7919 + (int)(at / Every[i]));
            bool left = r.NextDouble() < 0.5;
            double slope = 18 + 22 * r.NextDouble(), angle = left ? 180 - slope : slope, rad = angle * Math.PI / 180;
            double x = _w * (left ? 0.45 + 0.5 * r.NextDouble() : 0.05 + 0.5 * r.NextDouble()), y = _h * (0.04 + 0.36 * r.NextDouble()), way = _w * 0.42 * share;
            ((RotateTransform)trail.RenderTransform).Angle = angle;
            SetLeft(trail, x + way * Math.Cos(rad) - trail.Width);
            SetTop(trail, y + way * Math.Sin(rad) - trail.Height / 2);
            trail.Opacity = Math.Sin(Math.PI * Math.Pow(share, 0.7));
        }
    }

    /// <summary>One layer of stars, always the same ones.</summary>
    /// <param name="dot">Pixels for one unit of the screen.</param>
    /// <param name="sky">With the dark blue of the night behind them; the other layers are transparent.</param>
    static BitmapSource Dots(int n, double dot, int seed, int count, double small, double large, bool sky)
    {
        var px = new byte[n * n * 4];
        if (sky)
            Parallel.For(0, n, y =>
            {
                var r = new Random(y);
                for (int x = 0; x < n; x++)
                {
                    // Two faint clouds of light. The noise keeps such dark colours from showing as steps.
                    double u = (double)x / n - 0.5, v = (double)y / n - 0.5, band = u * 0.5 + v * 0.86 + 0.05 * Math.Sin(u * 9), cloud = Math.Exp(-band * band * 26), spot = Math.Exp(-((u - 0.12) * (u - 0.12) + (v + 0.1) * (v + 0.1)) * 14);
                    int i = (y * n + x) * 4;
                    double noise = r.NextDouble();
                    px[i] = (byte)(20 + 46 * cloud + 26 * spot + noise);
                    px[i + 1] = (byte)(10 + 21 * cloud + 7 * spot + noise);
                    px[i + 2] = (byte)(7 + 17 * cloud + 23 * spot + noise);
                    px[i + 3] = 255;
                }
            });
        var random = new Random(seed);
        double times = n / dot / 2264;                 // more on a large screen, but no fewer than a small picture needs
        for (int k = 0; k < count * times; k++)
        {
            double cx = random.NextDouble() * n, cy = random.NextDouble() * n, rare = Math.Pow(random.NextDouble(), 5), radius = Math.Max(0.55, (small + (large - small) * rare) * dot), power = sky ? 0.30 + 0.6 * random.NextDouble() : 0.7 + 0.3 * random.NextDouble(), warm = random.NextDouble();
            int reach = (int)Math.Ceiling(radius * 5);
            for (int y = Math.Max(0, (int)cy - reach); y < Math.Min(n, cy + reach); y++)
                for (int x = Math.Max(0, (int)cx - reach); x < Math.Min(n, cx + reach); x++)
                {
                    double d = Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)) / radius, a = power * (Math.Exp(-d * d) + (sky ? 0 : 0.26 * Math.Exp(-d * 1.1)));
                    if (a < 0.004) continue;
                    int i = (y * n + x) * 4;
                    px[i] = (byte)Math.Min(255, px[i] + 255 * a * (1 - 0.35 * warm));
                    px[i + 1] = (byte)Math.Min(255, px[i + 1] + 255 * a * 0.88);
                    px[i + 2] = (byte)Math.Min(255, px[i + 2] + 255 * a * (0.72 + 0.28 * warm));
                    if (!sky) px[i + 3] = (byte)Math.Min(255, px[i + 3] + 255 * a);
                }
        }
        var b = BitmapSource.Create(n, n, 96, 96, PixelFormats.Pbgra32, null, px, n * 4);
        b.Freeze();
        return b;
    }
}
