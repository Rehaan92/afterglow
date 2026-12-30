using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Windows.Shapes;
using Afterglow.Core;
using Afterglow.Services;

namespace Afterglow.Views;

/// <summary>
/// A round disc, such as the moon or the album cover, with bars all the way around it that jump to the frequencies of the music.
/// All bars are one mesh, so the graphics card draws them in one step.
/// </summary>
sealed class SoundRing : Canvas
{
    /// <summary>Colours around the ring, and pixels for each in the picture of a bar.</summary>
    const int Hues = 24, Cell = 24, Tall = 64;

    readonly Image _halo = new() { Stretch = Stretch.Fill, IsHitTestVisible = false };
    readonly Viewport3D _bars = new() { IsHitTestVisible = false, ClipToBounds = false }, _ball = new() { IsHitTestVisible = false, ClipToBounds = false };
    readonly Ellipse _cover = new(), _dark = new() { Fill = Brushes.Black }, _edge = new() { StrokeThickness = 2.4 };
    readonly RotateTransform _turn = new();
    readonly ImageBrush _ink = new() { Stretch = Stretch.Fill, ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, 1, 1) };
    readonly MeshGeometry3D _mesh = new();
    readonly Model3DGroup _world = new() { Children = { new AmbientLight(Color.FromRgb(30, 30, 34)), new DirectionalLight(Colors.White, new Vector3D(0.45, -0.38, -0.85)), new DirectionalLight(Color.FromRgb(70, 70, 70), new Vector3D(0.1, -0.1, -1)) } };
    Globe? _globe;
    SpaceBody? _ballOf;
    (double Side, int Bars) _made;
    (Color, Color, double) _painted, _wanted;
    bool _painting;
    BitmapSource? _coverOf;
    double _angle, _pulse;

    /// <summary>A map has been loaded, so a frame is needed even while the music is paused.</summary>
    public event Action? Ready;
    /// <summary>The place of the disc and the bars.</summary>
    public Rect Place { get; private set; }
    internal IReadOnlyList<double> Levels { get; private set; } = [];
    internal double Angle => _angle;

    public SoundRing()
    {
        IsHitTestVisible = false;
        RenderOptions.SetEdgeMode(_bars, EdgeMode.Aliased);                 // the bars have soft edges of their own
        _bars.Children.Add(new ModelVisual3D { Content = new Model3DGroup { Children = { new AmbientLight(Colors.White), new GeometryModel3D(_mesh, new DiffuseMaterial(_ink)) } } });
        _ball.Children.Add(new ModelVisual3D { Content = _world });
        // Smooth edges are by far the most expensive part of a small ball. The thin line around the disc lies over its edge instead.
        RenderOptions.SetEdgeMode(_ball, EdgeMode.Aliased);
        _cover.RenderTransform = _turn;
        _cover.RenderTransformOrigin = new Point(0.5, 0.5);
        RenderOptions.SetBitmapScalingMode(_cover, BitmapScalingMode.HighQuality);
        foreach (UIElement e in new UIElement[] { _halo, _bars, _ball, _cover, _dark, _edge }) Children.Add(e);
    }

    static double Unit(double w, double h) => Math.Min(h, w * 0.7);
    static double Radius(Settings s, double w, double h) => Unit(w, h) * 0.17 * s.RingSize;
    static double Reach(Settings s, double r) => r * (1.13 + 0.62 * s.RingLength);

    /// <summary>Where it is, also while it is not shown. It never leaves the screen.</summary>
    public static Rect Where(Settings s, double w, double h, Point home)
    {
        double r = Math.Min(Reach(s, Radius(s, w, h)), Math.Min(w, h) / 2);
        double x = StageLayout.Within(w * (s.RingX ?? home.X), r, w - r), y = StageLayout.Within(h * (s.RingY ?? home.Y), r, h - r);
        return new Rect(x - r, y - r, r * 2, r * 2);
    }

    /// <param name="levels">0 to 1 for each band, lowest first; one for every two bars.</param>
    /// <param name="words">Where the lyrics are: the disc is darker when they lie on it.</param>
    public void Update(Settings s, double w, double h, Point home, ColorPair colors, BitmapSource? cover, IReadOnlyList<double> levels, double bass, double dt, Rect words)
    {
        Levels = levels;
        Place = Where(s, w, h, home);
        double r = Radius(s, w, h), reach = Reach(s, r), x = Place.X + Place.Width / 2, y = Place.Y + Place.Height / 2, side = reach * 2.12;
        _pulse += (bass - _pulse) * (1 - Math.Exp(-dt / 0.05));
        double disc = r * (1 + 0.025 * _pulse);
        if (s.RingSpin) _angle += dt * 7;

        // Colours. A new picture of a bar is only painted when they have moved a little.
        var own = s.RingOwn is { } o && ColorConverter.ConvertFromString(o) is Color c ? c : Colors.White;
        var (a, b) = s.RingColor switch { RingColor.White => (Color.FromRgb(240, 243, 255), Color.FromRgb(240, 243, 255)), RingColor.MyColour => (own, own), _ => (Palette.ForText(colors.A), Palette.ForText(colors.B)) };
        _wanted = (a, b, s.RingGlow);
        if (_wanted != _painted) Paint();
        Put(_halo, x, y, r * 2.35 * (1 + 0.06 * _pulse));
        _halo.Opacity = Math.Min(1, s.RingGlow * (0.34 + 0.5 * _pulse));

        int count = s.RingBars / 2 * 2;
        if (_made != (side, count)) Make(side, count);
        SetLeft(_bars, x - side / 2);
        SetTop(_bars, y - side / 2);
        Draw(levels, count, r * 1.09 * (1 + 0.025 * _pulse), r, s.RingLength);

        // The disc
        bool art = s.RingDisc is null;
        _cover.Visibility = art ? Visibility.Visible : Visibility.Hidden;
        _ball.Visibility = art ? Visibility.Hidden : Visibility.Visible;
        if (art)
        {
            if (cover != _coverOf || _cover.Fill is null) { _coverOf = cover; _cover.Fill = cover is null ? new SolidColorBrush(Color.FromRgb(30, 29, 38)) : new ImageBrush(cover) { Stretch = Stretch.UniformToFill }; }
            Put(_cover, x, y, disc);
            _turn.Angle = _angle % 360;
        }
        else
        {
            if (_ballOf != s.RingDisc) Load(s.RingDisc!.Value);
            Put(_ball, x, y, r * 1.1);
            if (_ball.Camera is not OrthographicCamera cam) _ball.Camera = cam = new OrthographicCamera(new Point3D(0, 0, 4), new Vector3D(0, 0, -1), new Vector3D(0, 1, 0), 2.2) { NearPlaneDistance = 0.5, FarPlaneDistance = 8 };
            cam.Width = 2.2 / (1 + 0.025 * _pulse);
            if (_globe is not null) _globe.Spin = _angle;
        }
        // The words in front of a bright moon would be hard to read.
        var middle = new Rect(words.X + words.Width * 0.12, words.Y + words.Height * 0.2, Math.Max(1, words.Width * 0.76), Math.Max(1, words.Height * 0.6));
        double nx = Math.Clamp(x, middle.X, middle.Right) - x, ny = Math.Clamp(y, middle.Y, middle.Bottom) - y, away = Math.Sqrt(nx * nx + ny * ny) / disc;
        Put(_dark, x, y, disc * 1.004);
        _dark.Opacity = 0.52 * Math.Clamp((1.15 - away) / 0.5, 0, 1);
        Put(_edge, x, y, disc + 1.2);
    }

    /// <summary>The pictures take a while to work out, so all but the first are made in the background, one after the other, until the newest colours are there.</summary>
    async void Paint()
    {
        if (_painting) return;
        _painting = true;
        try
        {
            while (_wanted != _painted)
            {
                var (a, b, glow) = _wanted;
                var (ink, halo) = _halo.Source is null ? (Ink(a, b, glow), Halo(a, b)) : await Task.Run(() => (Ink(a, b, glow), Halo(a, b)));
                (_ink.ImageSource, _halo.Source, _painted) = (ink, halo, (a, b, glow));
                _edge.Stroke = new SolidColorBrush(Color.FromArgb(120, a.R, a.G, a.B));
                if (_wanted != _painted) await Task.Delay(60);
            }
        }
        catch (Exception ex) { Log.Write("Visualizer", ex); }
        finally { _painting = false; }
    }

    static void Put(FrameworkElement e, double x, double y, double r)
    {
        e.Width = e.Height = r * 2;
        SetLeft(e, x - r);
        SetTop(e, y - r);
    }

    async void Load(SpaceBody body)
    {
        _ballOf = body;
        try
        {
            var map = await Sky.Load(Sky.Bodies[body].Map, 2048);
            if (_ballOf != body) return;
            if (_globe is not null) _world.Children.Remove(_globe.Model);
            _globe = new Globe(map, 1, new Quaternion(new Vector3D(0, 0, 1), -12), body == SpaceBody.Sun) { Spin = _angle };
            _world.Children.Add(_globe.Model);
            Ready?.Invoke();
        }
        catch (Exception ex) { Log.Write("Visualizer", ex); }
    }

    /// <summary>Everything about the mesh that stays: which part of the picture each corner shows. A bar is a round end, a middle that stretches, and a round end.</summary>
    void Make(double side, int count)
    {
        _made = (side, count);
        (_bars.Width, _bars.Height) = (side, side);
        _bars.Camera = new OrthographicCamera(new Point3D(0, 0, 10), new Vector3D(0, 0, -1), new Vector3D(0, 1, 0), side) { NearPlaneDistance = 1, FarPlaneDistance = 20 };
        var texture = new PointCollection(count * 8);
        var corners = new Int32Collection(count * 18);
        for (int i = 0; i < count; i++)
        {
            // Both halves of the ring are alike, so the colours meet where they started.
            double half = Math.Abs((i + 0.5) / count * 2 - 1);
            int hue = Math.Min(Hues - 1, (int)(half * Hues));
            foreach (double v in new[] { 0, 0.5, 0.5, 1 }) { texture.Add(new Point((double)hue / Hues, v)); texture.Add(new Point((hue + 1.0) / Hues, v)); }
            int k = i * 8;
            foreach (int p in new[] { 0, 2, 4 }) foreach (int q in new[] { 0, 2, 1, 1, 2, 3 }) corners.Add(k + p + q);
        }
        texture.Freeze();
        corners.Freeze();
        (_mesh.Positions, _mesh.TextureCoordinates, _mesh.TriangleIndices) = (null, texture, corners);
    }

    void Draw(IReadOnlyList<double> levels, int count, double from, double r, double length)
    {
        // A bar is a third as wide as its square; the rest is glow.
        double step = 2 * Math.PI * from / count, thin = Math.Min(step * 0.52, r * 0.035), wide = thin * 1.5, soft = wide;
        var points = new Point3DCollection(count * 8);
        int half = count / 2;
        for (int i = 0; i < count; i++)
        {
            // Deep notes at the bottom, high ones at the top, the same on both sides.
            int band = i < half ? i : count - 1 - i;
            double level = band < levels.Count ? levels[band] : 0, long_ = r * 0.62 * length * level, angle = -Math.PI / 2 - (i + 0.5) / count * 2 * Math.PI;
            double c = Math.Cos(angle), s = Math.Sin(angle);
            // Outwards in four steps: start of the glow, start of the bar, end of the bar, end of the glow
            foreach (double d in new[] { from + thin / 2 - soft, from + thin / 2, from + thin / 2 + long_ + 0.01, from + thin / 2 + long_ + soft })
            {
                points.Add(new Point3D(c * d + s * wide, s * d - c * wide, 0));
                points.Add(new Point3D(c * d - s * wide, s * d + c * wide, 0));
            }
        }
        points.Freeze();
        _mesh.Positions = points;
    }

    /// <summary>A round dot with its glow, once in every colour. Its upper and lower half are the ends of a bar.</summary>
    static BitmapSource Ink(Color a, Color b, double glow)
    {
        int w = Hues * Cell;
        var px = new byte[w * Tall * 4];
        for (int hue = 0; hue < Hues; hue++)
        {
            var c = Palette.Lerp(a, b, (double)hue / (Hues - 1));
            var bright = Palette.Lerp(c, Colors.White, 0.35);
            for (int y = 0; y < Tall; y++)
                for (int x = 0; x < Cell; x++)
                {
                    double dx = (x + 0.5) / Cell * 2 - 1, dy = (y + 0.5) / Tall * 2 - 1, d = Math.Sqrt(dx * dx + dy * dy);      // the bar itself reaches to 1/3
                    double bar = Math.Clamp((0.36 - d) / 0.09, 0, 1), halo = 0.42 * glow * Math.Pow(Math.Clamp(1 - d / 0.97, 0, 1), 2.2);
                    double alpha = Math.Clamp(bar + halo * (1 - bar), 0, 1);
                    var ink = Palette.Lerp(c, bright, bar);
                    int i = (y * w + hue * Cell + x) * 4;
                    (px[i], px[i + 1], px[i + 2], px[i + 3]) = ((byte)(ink.B * alpha), (byte)(ink.G * alpha), (byte)(ink.R * alpha), (byte)(255 * alpha));
                }
        }
        var m = BitmapSource.Create(w, Tall, 96, 96, PixelFormats.Pbgra32, null, px, w * 4);
        m.Freeze();
        return m;
    }

    static BitmapSource Halo(Color a, Color b)
    {
        const int n = 192;
        var px = new byte[n * n * 4];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                double dx = (x + 0.5) / n * 2 - 1, dy = (y + 0.5) / n * 2 - 1, d = Math.Sqrt(dx * dx + dy * dy);
                double t = Math.Clamp((d - 0.36) / 0.64, 0, 1), alpha = Math.Pow(1 - t, 2.6) * 0.8;
                var c = Palette.Lerp(a, b, Math.Clamp(0.5 - dy / 2, 0, 1));
                int i = (y * n + x) * 4;
                (px[i], px[i + 1], px[i + 2], px[i + 3]) = ((byte)(c.B * alpha), (byte)(c.G * alpha), (byte)(c.R * alpha), (byte)(255 * alpha));
            }
        var m = BitmapSource.Create(n, n, 96, 96, PixelFormats.Pbgra32, null, px, n * 4);
        m.Freeze();
        return m;
    }
}
