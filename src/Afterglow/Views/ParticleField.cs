using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using Afterglow.Core;
using Afterglow.Services;

namespace Afterglow.Views;

/// <summary>
/// Specks of light that drift over the picture behind the lyrics, near ones large, soft and quick, far ones small and slow.
/// Each depth is one mesh of little squares, so the graphics card draws them all in three steps.
/// </summary>
sealed class ParticleField : Viewport3D
{
    sealed class Layer
    {
        public required double Size, Speed, Sway, Alpha;
        public required (double X, double Y, double Phase, double Scale)[] Specks;
        public readonly MeshGeometry3D Mesh = new();
        public readonly ImageBrush Brush = new() { Stretch = Stretch.Fill };
    }

    readonly Model3DGroup _world = new() { Children = { new AmbientLight(Colors.White) } };
    readonly List<Layer> _layers = [];
    (double, double, ParticleLevel) _made;
    double _flow, _time;
    Color _color;

    public ParticleField()
    {
        IsHitTestVisible = false;
        ClipToBounds = false;
        RenderOptions.SetEdgeMode(this, EdgeMode.Aliased);       // the specks have soft edges of their own
        Children.Add(new ModelVisual3D { Content = _world });
    }

    internal int Count => _layers.Sum(l => l.Specks.Length);

    /// <param name="bass">0 to 1. The specks swell a little and hurry a little with it.</param>
    public void Update(double width, double height, ParticleLevel level, Color color, double dt, double bass)
    {
        if (_made != (width, height, level)) Make(width, height, level);
        if (_layers.Count == 0) return;
        if (color != _color)
        {
            _color = color;
            var dot = Dot(Palette.Lerp(color, Colors.White, 0.55));
            foreach (var l in _layers) l.Brush.ImageSource = dot;
        }
        _time += dt;
        _flow += dt * (1 + 1.6 * bass);
        double u = Math.Max(0.4, Math.Min(height / 1080, width / 1700));
        foreach (var l in _layers)
        {
            double alpha = l.Alpha * (0.72 + 0.28 * bass), margin = l.Size * u * 2, tall = height + margin * 2, wide = width + margin * 2;
            if (Math.Abs(l.Brush.Opacity - alpha) > 0.01) l.Brush.Opacity = alpha;
            var points = new Point3DCollection(l.Specks.Length * 4);
            foreach (var s in l.Specks)
            {
                // Down and slightly sideways, with a sway of its own; whatever leaves at the bottom comes back at the top.
                double x = Wrap(s.X * wide + _flow * l.Speed * u * 0.32 * Math.Sin(s.Phase * 1.7) + l.Sway * u * Math.Sin(_time * 0.5 + s.Phase), wide) - margin - width / 2;
                double y = height / 2 + margin - Wrap(s.Y * tall + _flow * l.Speed * u * (0.7 + 0.6 * s.Scale), tall);
                double twinkle = 0.82 + 0.18 * Math.Sin(_time * (1.1 + s.Scale) + s.Phase * 3), r = l.Size * u * (0.6 + 0.8 * s.Scale) * twinkle * (1 + 0.40 * bass) / 2;
                points.Add(new Point3D(x - r, y + r, 0));
                points.Add(new Point3D(x + r, y + r, 0));
                points.Add(new Point3D(x - r, y - r, 0));
                points.Add(new Point3D(x + r, y - r, 0));
            }
            points.Freeze();
            l.Mesh.Positions = points;
        }
    }

    static double Wrap(double v, double size) { v %= size; return v < 0 ? v + size : v; }

    void Make(double width, double height, ParticleLevel level)
    {
        _made = (width, height, level);
        (Width, Height) = (width, height);
        Camera = new OrthographicCamera(new Point3D(0, 0, 100), new Vector3D(0, 0, -1), new Vector3D(0, 1, 0), width) { NearPlaneDistance = 1, FarPlaneDistance = 200 };
        while (_world.Children.Count > 1) _world.Children.RemoveAt(1);
        _layers.Clear();
        _color = default;
        if (level == ParticleLevel.Off) return;
        double many = (level == ParticleLevel.Heavy ? 3.0 : 1) * Math.Clamp(width / Math.Max(1, height) / 1.6, 0.6, 2.2);
        var random = new Random(41);
        foreach (var (size, speed, sway, alpha, count) in new[] { (6.5, 9.0, 10.0, 0.70, 28), (13.0, 20.0, 22.0, 0.72, 18), (36.0, 42.0, 40.0, 0.28, 8) })
        {
            var specks = Enumerable.Range(0, (int)Math.Round(count * many)).Select(_ => (random.NextDouble(), random.NextDouble(), random.NextDouble() * Math.PI * 2, random.NextDouble())).ToArray();
            var layer = new Layer { Size = size, Speed = speed, Sway = sway, Alpha = alpha, Specks = specks };
            var texture = new PointCollection();
            var corners = new Int32Collection();
            for (int i = 0; i < specks.Length; i++)
            {
                foreach (var p in new[] { new Point(0, 0), new Point(1, 0), new Point(0, 1), new Point(1, 1) }) texture.Add(p);
                foreach (int k in new[] { 0, 2, 1, 1, 2, 3 }) corners.Add(i * 4 + k);
            }
            texture.Freeze();
            corners.Freeze();
            (layer.Mesh.TextureCoordinates, layer.Mesh.TriangleIndices) = (texture, corners);
            _layers.Add(layer);
            _world.Children.Add(new GeometryModel3D(layer.Mesh, new DiffuseMaterial(layer.Brush)));
        }
    }

    static BitmapSource Dot(Color c)
    {
        Color A(byte a) => Color.FromArgb(a, c.R, c.G, c.B);
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen())
            dc.DrawEllipse(new RadialGradientBrush([new(A(255), 0), new(A(225), 0.22), new(A(110), 0.48), new(A(28), 0.76), new(A(0), 1)]), null, new Point(32, 32), 32, 32);
        var b = new RenderTargetBitmap(64, 64, 96, 96, PixelFormats.Pbgra32);
        b.Render(v);
        b.Freeze();
        return b;
    }
}
