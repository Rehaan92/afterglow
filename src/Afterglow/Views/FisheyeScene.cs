using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using Afterglow.Core;

namespace Afterglow.Views;

/// <summary>
/// The Fisheye style: three words stacked as if on a curved lens. Each word is one image stretched over a small
/// mesh whose points are bent anew for every frame, so the graphics card does the drawing.
/// </summary>
sealed class FisheyeScene : LyricScene
{
    const int Columns = 24, Rows = 5, Samples = 4;
    /// <summary>How long the camera shutter seems to be open, which gives the motion blur.</summary>
    const double Shutter = 0.026;
    const double Stay = 0.9, ClearTime = 0.5;
    const double Bulge = 0.32, Middle = 0.18;

    static readonly PointCollection Texture = Frozen(new PointCollection(Points().Select(p => new Point(p.U, p.V))));
    static readonly Point3DCollection Nothing = Frozen(new Point3DCollection());
    static readonly Int32Collection Triangles = Frozen(new Int32Collection(Corners()));

    readonly WheelPlan _plan;
    readonly StageLayout _l;
    readonly int _from, _to;
    readonly double _size;
    readonly Dictionary<int, Node> _nodes = [];
    readonly Model3DGroup _world = new() { Children = { new AmbientLight(Colors.White) } };
    readonly double _dpi;
    Color _color;

    /// <summary>One image on its own bent mesh.</summary>
    sealed class Sheet
    {
        public readonly MeshGeometry3D Mesh = new() { TextureCoordinates = Texture, TriangleIndices = Triangles };
        public readonly ImageBrush Brush = new() { Stretch = Stretch.Fill };
        public readonly GeometryModel3D Model;
        public bool Shown;
        public void Hide() { if (Shown) (Shown, Mesh.Positions) = (false, Nothing); }
        public Sheet() => Model = new GeometryModel3D(Mesh, new DiffuseMaterial(Brush));
    }

    sealed class Node
    {
        public required WordArt Art;
        public required string? Icon;
        public required double Side;                 // scale above and below the middle
        public required double Tilt;
        public Color Color;
        public bool HasPicture, FaceDone, LitDone;
        public ImageSource? Picture;
        public readonly Sheet[] Face = [.. Enumerable.Range(0, Samples).Select(_ => new Sheet())], Lit = [.. Enumerable.Range(0, Samples).Select(_ => new Sheet())];
        /// <summary>Back to front, because see-through things must be drawn in that order.</summary>
        public readonly Model3DGroup Models = new();
        public Rect Where;
        public double Opacity;
    }

    /// <summary>Where one word is on the wheel, before the lens bends it.</summary>
    readonly record struct Pose(double Y, double Scale, double Alpha, double Lit, double Tilt);

    public FisheyeScene(WheelPlan plan, int index, StageLayout layout)
    {
        (_plan, _l) = (plan, layout);
        (_from, _to) = plan.SectionOf(index);
        _size = Math.Min(270 * layout.Unit * layout.TextSize, layout.Free.Height * 0.31);
        _dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var view = new Viewport3D
        {
            Width = layout.Width, Height = layout.Height, IsHitTestVisible = false, ClipToBounds = false,
            Camera = new OrthographicCamera(new Point3D(0, 0, 100), new Vector3D(0, 0, -1), new Vector3D(0, 1, 0), layout.Width) { NearPlaneDistance = 1, FarPlaneDistance = 200 },
            Children = { new ModelVisual3D { Content = _world } },
        };
        // The images have soft edges of their own.
        RenderOptions.SetEdgeMode(view, EdgeMode.Aliased);
        Children.Add(view);
    }

    public static double EndOf(WheelPlan plan, int index) => plan[plan.SectionOf(index).To - 1].End + Stay + ClearTime;

    internal override IEnumerable<(int Index, Rect Where, double Opacity)> Shown => _nodes.Where(n => n.Value.Opacity > 0.02 && !n.Value.Where.IsEmpty).Select(n => (n.Key, n.Value.Where, n.Value.Opacity));

    public override void Update(in Moment m)
    {
        double t = m.T;
        _color = m.Color;
        int index = Math.Clamp(_plan.IndexAt(t), _from, _to - 1);
        bool spare = true;
        int first = Math.Max(_from, index - 2), last = Math.Min(_to - 1, index + 2);
        foreach (int i in _nodes.Keys.Where(i => i < first || i > last).ToList()) Remove(i);
        for (int i = first; i <= last; i++)
        {
            if (!_nodes.ContainsKey(i)) (_nodes[i], spare) = (Build(i), false);
            // The word after the next can't be seen yet, so its two images are made in frames of their own.
            if (i <= index + 1 || !m.Drawing) while (Paint(_nodes[i])) { }
            else if (spare) spare = !Paint(_nodes[i]);
        }

        double age = t - _plan[index].Start;
        // The next turn waits for this one, so very quick turns run faster.
        double quick = index + 1 < _to ? Math.Max(1, WheelPlan.ShortestTurn / Math.Max(0.03, _plan[index + 1].Start - _plan[index].Start)) : 1;
        double fade = 1 - Smooth((t - _plan[_to - 1].End - Stay) / ClearTime);
        // While the wheel turns, each word is drawn a few times along its way, like a photo of something moving.
        double speed = Math.Abs(Roll((age + 0.004) * quick) - Roll((age - Shutter) * quick));
        int samples = speed > 0.02 ? Samples : 1;
        for (int i = first; i <= last; i++)
        {
            var node = _nodes[i];
            node.Where = Rect.Empty;
            node.Opacity = 0;
            for (int k = Samples - 1; k >= 0; k--)
            {
                bool used = k < samples;
                var pose = default(Pose);
                double p = 0, stretch = 0;
                if (used)
                {
                    double a = Math.Max(0, age - Shutter * k / Samples) * quick;
                    p = Roll(a);
                    pose = Between(Place(i, index - 1), Place(i, index), p);
                    stretch = Math.Sin(Math.PI * Math.Clamp(a / 0.17, 0, 1));
                }
                // The furthest back is solid and each one above it counts for less, which adds up to an even mix.
                double share = 1.0 / (samples - k), alpha = pose.Alpha * fade;
                Show(node.Face[k], node, used && pose.Lit < 0.995 ? alpha * share : 0, pose, p, index, stretch, 0.2 * i - 0.002 * k);
                Show(node.Lit[k], node, used ? alpha * pose.Lit * share : 0, pose, p, index, stretch, 0.2 * i - 0.002 * k + 0.001);
                if (k == 0) node.Opacity = alpha;
            }
        }
    }

    /// <summary>A turn of the wheel: quick, a little too far, and back.</summary>
    static double Roll(double a) => a <= 0 ? 0 : a > 0.7 ? 1 : 1 - Math.Exp(-13 * a) * (Math.Cos(15 * a) + 13.0 / 15 * Math.Sin(15 * a));

    double Half(int i) => (i >= _from && i < _to && _nodes.TryGetValue(i, out var n) ? n.Art.Box.Height : _size * 1.2) / 2;

    /// <summary>Where word i belongs while word "current" is in the middle.</summary>
    Pose Place(int i, int current)
    {
        int step = i - current;
        if (step == 0) return new(0, 1, 1, 1, 0);
        var n = _nodes[i];
        double small = Half(i) * n.Side, away = Half(current) * (1 + Bulge * 0.7) + small * 1.05 + 12 * _l.Unit;
        // The lens pushes outwards and the wheel swings a little too far, and neither may reach the clock.
        away = Math.Min(away, (_l.Free.Height * 0.5 - 6 * _l.Unit) / 1.26 - small * 1.15);
        int way = Math.Sign(step);
        if (Math.Abs(step) == 1) return new(way * away, n.Side, way < 0 ? 0.72 : 0.5, 0, n.Tilt * way);
        return new(way * (away + small * 0.5), n.Side * 0.7, 0, 0, n.Tilt * way * 2);
    }

    static Pose Between(Pose a, Pose b, double p)
    {
        double q = Math.Clamp(p, 0, 1);
        return new(Mix(a.Y, b.Y, p), Mix(a.Scale, b.Scale, p), Mix(a.Alpha, b.Alpha, b.Alpha == 0 ? Math.Min(1, q * 1.8) : q), Mix(a.Lit, b.Lit, q), Mix(a.Tilt, b.Tilt, p));
    }

    /// <summary>Half the width over which the lens curves: that of the middle word, so that even "I" bulges.</summary>
    double Lens(int current)
    {
        double w = current >= _from && _nodes.TryGetValue(current, out var n) ? n.Art.Width : _size * 2.4;
        return StageLayout.Within(w * 0.56, _size * 0.75, _l.Width * 0.5);
    }

    void Show(Sheet sheet, Node node, double alpha, Pose pose, double p, int index, double stretch, double z)
    {
        if (alpha <= 0.004) { sheet.Hide(); return; }
        sheet.Shown = true;
        if (Math.Abs(sheet.Brush.Opacity - alpha) > 0.002) sheet.Brush.Opacity = alpha;

        double tall = _l.Free.Height * 0.5;
        // Further from the middle the lens is narrower, so the small words arch as clearly as the large one bulges.
        double lens = Mix(Lens(index - 1), Lens(index), Math.Clamp(p, 0, 1)) * (1 - 0.5 * Math.Min(1, Math.Abs(pose.Y) / tall));
        double w = (node.Art.Width + node.Art.Edge * 2) * pose.Scale * (1 - 0.10 * stretch), h = (node.Art.Height + node.Art.Edge * 2) * pose.Scale * (1 + 0.30 * stretch);
        // The box is not quite in the middle of its image.
        double lift = ((node.Art.Height + node.Art.Edge * 2) / 2 - node.Art.Edge - node.Art.Middle) * pose.Scale;
        double cos = Math.Cos(pose.Tilt), sin = Math.Sin(pose.Tilt), midX = _l.Free.X + _l.Free.Width / 2 - _l.Width / 2, midY = _l.Height / 2 - (_l.Free.Y + tall);
        var points = new Point3DCollection((Columns + 1) * (Rows + 1));
        double left = double.MaxValue, right = double.MinValue, top = double.MaxValue, bottom = double.MinValue;
        foreach (var (u, v) in Grid_)
        {
            double fx = (u - 0.5) * w, fy = (v - 0.5) * h + lift;
            double x = fx * cos - fy * sin, y = fx * sin + fy * cos + pose.Y;
            double nx = x / lens, ny = y / tall, curve = (1 - nx * nx) / (1 + 0.6 * nx * nx);
            // Sideways the middle of the lens magnifies; towards the top and bottom everything gets narrower and flatter.
            double bx = x * (1 + Middle * curve) * (1 - 0.20 * ny * ny), by = y * (1 + Bulge * curve) * (1 - 0.10 * ny * ny);
            points.Add(new Point3D(bx + midX, midY - by, z));
            // What the eye sees ends at the box, not at the soft edge around it
            double inner = node.Art.Edge * pose.Scale;
            if (Math.Abs(fx) > w / 2 - inner || Math.Abs(fy - lift) > h / 2 - inner) continue;
            left = Math.Min(left, bx); right = Math.Max(right, bx); top = Math.Min(top, by); bottom = Math.Max(bottom, by);
        }
        points.Freeze();
        sheet.Mesh.Positions = points;
        if (left < right) node.Where = Rect.Union(node.Where, new Rect(left + midX + _l.Width / 2, top + _l.Free.Y + tall, right - left, bottom - top));
    }

    Node Build(int i)
    {
        var turn = _plan[i];
        // A trial word tells how much a long one has to shrink. The lens widens the middle a little too.
        double em = WordArt.Measure(_l.Face, turn.Text, turn.Icon is not null), room = Math.Min(_l.Free.Width, _l.Width * 0.9);
        double size = Math.Min(_size, room / (em * 1.10)), small = _size * 0.40;
        var node = new Node
        {
            Art = new WordArt(turn.Text, size, _l.Face, turn.Icon is not null),
            Icon = turn.Icon,
            Side = Math.Min(small, room * 0.72 / em) / size,
            Tilt = (i % 2 == 0 ? 1 : -1) * 0.055,
        };
        for (int k = Samples - 1; k >= 0; k--) { node.Models.Children.Add(node.Face[k].Model); node.Models.Children.Add(node.Lit[k].Model); }
        _world.Children.Insert(1 + _nodes.Keys.Count(k => k < i), node.Models);
        return node;
    }

    /// <summary>Draws one image that is missing or out of date; false if there was nothing to do.</summary>
    bool Paint(Node n)
    {
        var picture = n.Icon is null || n.HasPicture && n.Color == _color ? null : IconArt.Get(n.Icon, _color);
        if (n.Color != _color || picture is not null) (n.Color, n.HasPicture, n.Picture, n.FaceDone, n.LitDone) = (_color, picture is not null, picture, false, false);
        if (n.FaceDone && n.LitDone) return false;
        bool lit = n.FaceDone;
        var image = n.Art.Image(_dpi, dc =>
        {
            if (lit) n.Art.DrawLit(dc, _color); else n.Art.DrawFace(dc, _color);
            if (n.Picture is not null) dc.DrawImage(n.Picture, n.Art.PictureBox);
        });
        foreach (var s in lit ? n.Lit : n.Face) s.Brush.ImageSource = image;
        if (lit) n.LitDone = true; else n.FaceDone = true;
        return true;
    }

    void Remove(int i)
    {
        _world.Children.Remove(_nodes[i].Models);
        _nodes.Remove(i);
    }

    static readonly (double U, double V)[] Grid_ = [.. Points()];

    static IEnumerable<(double U, double V)> Points()
    {
        for (int r = 0; r <= Rows; r++) for (int c = 0; c <= Columns; c++) yield return ((double)c / Columns, (double)r / Rows);
    }

    static IEnumerable<int> Corners()
    {
        for (int r = 0; r < Rows; r++)
            for (int c = 0; c < Columns; c++)
            {
                int a = r * (Columns + 1) + c, b = a + 1, d = a + Columns + 1, e = d + 1;
                foreach (int k in new[] { a, d, b, b, d, e }) yield return k;
            }
    }

    static T Frozen<T>(T x) where T : Freezable { x.Freeze(); return x; }
}
