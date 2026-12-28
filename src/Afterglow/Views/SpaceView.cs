using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using Afterglow.Core;
using Afterglow.Services;

namespace Afterglow.Views;

/// <summary>One moment for the pictures of space.</summary>
/// <param name="Turn">Seconds of slow turning so far. Stands still when the motion is Still.</param>
/// <param name="Drift">The same for the slow drift.</param>
/// <param name="Beat">0 to 1: how strongly the light at the edge follows the bass now.</param>
readonly record struct SpaceMoment(double Turn, double Drift, double Beat, double Dt);

/// <summary>
/// The planets, the solar system, the pictures of space and the user's photos behind the lyrics. A new one is put together elsewhere
/// and then fades in over the old one.
/// </summary>
sealed class SpaceView : Grid
{
    const double FadeTime = 0.7;

    /// <summary>What to show; anything else can change without starting again.</summary>
    readonly record struct Want(SpaceBody Body, SpaceAngle Angle, string? Photo, double Width, double Height);

    readonly Grid _soft = new(), _graded = new(), _layers = new();
    readonly System.Windows.Shapes.Rectangle _shade = new();
    readonly GradeEffect _grade = new();
    readonly BlurEffect _blur = new() { KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Performance };
    readonly ScaleTransform _larger = new(1, 1);
    SpaceScene? _now, _old;
    Want _want;
    double _fade = 1, _turn, _drift, _turning, _drifting, _beating;
    bool _loading, _driven, _flies;
    readonly Streaks _streaks = new();
    /// <summary>The filter of the old picture, until the new one is half there.</summary>
    (SpaceFilter Filter, double Strength, double Brightness) _look, _lookBefore;
    (Rect, double, double, bool) _shaded;
    /// <summary>How far the flight from one planet to the next is, for the checks.</summary>
    internal double Flight => _flies && _fade < 1 ? _fade : -1;

    /// <summary>Something has been loaded, so a frame is needed even while the music is paused.</summary>
    public event Action? Ready;
    /// <summary>Something is still changing.</summary>
    public bool Busy => _loading || _fade < 1;
    internal SpaceScene? Scene => _now;

    public SpaceView()
    {
        IsHitTestVisible = false;
        _graded.Children.Add(_layers);
        _soft.Children.Add(_graded);
        _graded.RenderTransform = _larger;
        _graded.RenderTransformOrigin = new Point(0.5, 0.5);
        Children.Add(_soft);
        Children.Add(_streaks);
        Children.Add(_shade);
    }

    /// <summary>Lets go of the large maps when something else is the background.</summary>
    public void Clear()
    {
        if (_now is null && _old is null && _want == default) return;
        _layers.Children.Clear();
        (_now, _old, _want, _fade, _loading) = (null, null, default, 1, false);
        Visibility = Visibility.Collapsed;
    }

    /// <param name="bass">0 to 1.</param>
    /// <param name="lyrics">Where the words are; it is a little darker there.</param>
    /// <param name="calm">Nothing moves, because a game needs the graphics card.</param>
    /// <param name="blend">0 to 1 while the DJ goes from one song to the next: the change of the picture is then a flight that follows it.</param>
    public void Update(Settings s, double width, double height, double scale, ColorPair colors, double dt, double bass, Rect lyrics, bool calm, double? blend = null)
    {
        Visibility = Visibility.Visible;
        bool photo = s.Background == LyricsBackground.Photo;
        var want = new Want(photo ? default : s.Space, photo || !s.Space.IsPlanet() ? default : s.SpaceView, photo ? s.Photo ?? "" : null, width, height);
        if (want != _want)
        {
            (_want, _driven, _flies) = (want, blend is not null, blend is not null && !calm && !photo && s.SpaceMotion != SpaceMotion.Still);
            _lookBefore = _look;
            Build(want, scale);
        }
        // Without a new picture the filter changes at once.
        if (!_loading && _fade >= 1) _look = (s.SpaceFilter, s.FilterStrength, s.SpaceBrightness);
        else if (!_driven) _lookBefore = _look = (s.SpaceFilter, s.FilterStrength, s.SpaceBrightness);
        else _look = (s.SpaceFilter, s.FilterStrength, s.SpaceBrightness);

        double Towards(double now, bool on) => now + ((on ? 1 : 0) - now) * (1 - Math.Exp(-dt / 0.8));
        _turning = Towards(_turning, !calm && s.SpaceMotion is SpaceMotion.SlowSpin or SpaceMotion.BeatPulse);
        _drifting = Towards(_drifting, !calm && s.SpaceMotion == SpaceMotion.SlowDrift);
        _beating = Towards(_beating, !calm && s.SpaceMotion == SpaceMotion.BeatPulse);
        _turn += dt * (_turning + 0.25 * _drifting);
        _drift += dt * _drifting;
        var moment = new SpaceMoment(_turn, _drift, bass * _beating, dt);
        if (_fade < 1 && !_loading)
        {
            // Never quicker than it would go by itself, so that it stays smooth.
            _fade = _driven ? Math.Min(1, _fade + Math.Clamp((blend ?? 1) - _fade, 0, dt / FadeTime)) : Math.Min(1, _fade + dt / FadeTime);
            double seen = _flies ? (_fade - 0.30) / 0.40 : _fade;
            seen = Math.Clamp(seen, 0, 1);
            if (_now is not null) _now.Opacity = seen * seen * (3 - 2 * seen);
            if (_flies)
            {
                _old?.Leave(Math.Clamp(_fade / 0.70, 0, 1));
                _now?.Arrive(Math.Clamp((_fade - 0.30) / 0.70, 0, 1));
            }
            if (_fade >= 1 && _old is not null) { _layers.Children.Remove(_old); _old = null; }
        }
        _streaks.Update(_flies && _fade < 1 && !_loading ? Math.Pow(Math.Sin(Math.PI * Math.Clamp(_fade, 0, 1)), 1.4) * 0.85 : 0, dt);
        foreach (var scene in new[] { _old, _now })
            scene?.Update(moment with { Turn = moment.Turn - scene.Born.Turn, Drift = moment.Drift - scene.Born.Drift }, s);

        // No filter and no blur costs nothing.
        var (filter, strength, bright) = _look;
        if (_driven && (_loading || _fade < 1))
        {
            // One filter goes before the other comes.
            double part = _loading ? 0 : _fade;
            bright = _lookBefore.Brightness + (_look.Brightness - _lookBefore.Brightness) * part;
            if (_lookBefore.Filter == filter) strength = _lookBefore.Strength + (strength - _lookBefore.Strength) * part;
            else (filter, strength) = part < 0.5 ? (_lookBefore.Filter, _lookBefore.Strength * (1 - 2 * part)) : (filter, strength * (2 * part - 1));
        }
        bool grade = bright != 1 || filter != SpaceFilter.Natural && strength > 0;
        if (grade) _grade.Set(filter, strength, bright, colors);
        if (_graded.Effect is not null != grade) _graded.Effect = grade ? _grade : null;
        double radius = s.SpaceBlur * s.SpaceBlur * 90 * Math.Min(width / 1700, height / 1080);
        if (radius < 0.5) { if (_soft.Effect is not null) { _soft.Effect = null; CacheMode = null; _larger.ScaleX = _larger.ScaleY = 1; } }
        else
        {
            // A blurred picture needs no fine detail, so it is worked out at a smaller size. It is a little larger, because a blur fades at the border.
            if (_soft.Effect is null) { _soft.Effect = _blur; CacheMode = new BitmapCache(0.4); }
            if (_blur.Radius != radius) { _blur.Radius = radius; _larger.ScaleX = _larger.ScaleY = 1 + 2.2 * radius / Math.Min(width, height); }
        }
        Shade(lyrics, s.SpaceBrightness, photo || s.Space is SpaceBody.MilkyWay or SpaceBody.Nebula);
    }

    /// <summary>A little darker behind the words, and behind the clock when the picture reaches up there.</summary>
    void Shade(Rect lyrics, double brightness, bool picture)
    {
        double light = (_now?.Light ?? 0) * Math.Pow(brightness, 2.2);
        var now = (lyrics, light, _want.Width, picture);
        if (now == _shaded) return;
        _shaded = now;
        double dark = Math.Clamp(1 - Math.Pow(0.105 / Math.Max(light, 0.001), 1 / 2.2), 0.20, 0.78);
        var stops = new GradientStopCollection();
        for (int i = 0; i <= 8; i++)
        {
            double t = i / 8.0, a = t < 0.5 ? 1 : 1 - (t - 0.5) * 2;
            stops.Add(new GradientStop(Color.FromArgb((byte)(255 * dark * a * a * (3 - 2 * a)), 0, 0, 0), t));
        }
        var middle = new Point(lyrics.X + lyrics.Width / 2, lyrics.Y + lyrics.Height / 2);
        var words = new RadialGradientBrush(stops) { MappingMode = BrushMappingMode.Absolute, Center = middle, GradientOrigin = middle, RadiusX = lyrics.Width * 0.95, RadiusY = Math.Max(lyrics.Height, _want.Height * 0.3) * 1.05 };
        if (!picture) { words.Freeze(); _shade.Fill = words; return; }
        var all = new Rect(0, 0, _want.Width, _want.Height);
        var both = new DrawingGroup();
        both.Children.Add(new GeometryDrawing(words, null, new RectangleGeometry(all)));
        both.Children.Add(new GeometryDrawing(new LinearGradientBrush(Color.FromArgb((byte)(255 * Math.Min(0.6, dark)), 0, 0, 0), Color.FromArgb(0, 0, 0, 0), new Point(0, 0), new Point(0, 0.4)), null, new RectangleGeometry(all)));
        var brush = new DrawingBrush(both) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = all };
        brush.Freeze();
        _shade.Fill = brush;
    }

    async void Build(Want want, double scale)
    {
        _loading = true;
        Watchdog.Doing = $"a new background, {want.Body}";
        SpaceScene? made = null;
        try
        {
            if (want.Photo is { } photo) made = photo.Length == 0 ? null : await PictureScene.Make(photo, want.Width, want.Height, scale);
            else if (want.Body == SpaceBody.SolarSystem) made = await SolarScene.Make(want.Width, want.Height, scale);
            else if (want.Body.IsPlanet()) made = await PlanetScene.Make(want.Body, want.Angle, want.Width, want.Height, scale);
            else if (want.Body is SpaceBody.Stars or SpaceBody.ShootingStars) made = await StarScene.Make(want.Body == SpaceBody.ShootingStars, want.Width, want.Height, scale);
            else made = await PictureScene.Make(want.Body == SpaceBody.Nebula ? "nebula" : "milkyway", want.Width, want.Height, scale);
        }
        catch (Exception ex) { Log.Write("Space", ex); }
        if (want != _want) return;                    // something else was chosen meanwhile
        _loading = false;
        if (_old is not null) _layers.Children.Remove(_old);
        (_old, _now, _fade) = (_now, made, 0);
        if (made is not null) { (made.Opacity, made.Born) = (0, (_turn, _drift)); _layers.Children.Add(made); }
        else if (_old is not null) { _layers.Children.Remove(_old); _old = null; }
        Ready?.Invoke();
    }

    /// <summary>For a click in the preview: the planet there, as shares of the screen.</summary>
    public SpaceBody? PlanetAt(Point p) => (_now as SolarScene)?.At(p);
}

abstract class SpaceScene : Canvas
{
    /// <summary>How bright the picture gets, 0 to 1.</summary>
    public double Light { get; protected init; } = 0.3;
    /// <summary>How far everything had turned when this picture came, so that each planet starts with its best side.</summary>
    public (double Turn, double Drift) Born { get; set; }
    public abstract void Update(in SpaceMoment m, Settings s);

    /// <summary>The flight to the next one: this one passes by.</summary>
    /// <param name="t">0 to 1.</param>
    public virtual void Leave(double t) => Zoom(1 + 0.9 * t * t);
    /// <summary>The flight comes to rest here.</summary>
    public virtual void Arrive(double t) => Zoom(1 + 0.32 * Math.Pow(1 - t, 3));

    void Zoom(double by)
    {
        if (by == 1) { RenderTransform = Transform.Identity; return; }
        RenderTransformOrigin = new Point(0.5, 0.52);
        if (RenderTransform is ScaleTransform { IsFrozen: false } z) z.ScaleX = z.ScaleY = by; else RenderTransform = new ScaleTransform(by, by);
    }

    protected static double Smooth(double x) { x = Math.Clamp(x, 0, 1); return x * x * (3 - 2 * x); }

    protected Image Put(BitmapSource? source, double x, double y, double w, double h)
    {
        var i = new Image { Source = source, Stretch = Stretch.UniformToFill, Width = w, Height = h };
        SetLeft(i, x);
        SetTop(i, y);
        Children.Add(i);
        return i;
    }

    /// <summary>The luminance that all but the brightest few parts stay below.</summary>
    protected static double Brightness(BitmapSource b, bool planet)
    {
        var small = new FormatConvertedBitmap(new TransformedBitmap(b, new ScaleTransform(64.0 / b.PixelWidth, 32.0 / b.PixelHeight)), PixelFormats.Bgra32, null, 0);
        var px = new byte[small.PixelWidth * small.PixelHeight * 4];
        small.CopyPixels(px, small.PixelWidth * 4, 0);
        var all = new List<double>();
        for (int i = 0; i < px.Length; i += 4) all.Add(Palette.Luminance(Color.FromRgb(px[i + 2], px[i + 1], px[i])));
        // The poles are hardly in sight.
        if (planet) all = all[(all.Count / 5)..(all.Count * 4 / 5)];
        all.Sort();
        return all[(int)(all.Count * 0.92)];
    }

    /// <summary>Stars, always the same ones. They are drawn dot by dot, so there is no picture to load.</summary>
    protected static BitmapSource Stars(int w, int h, double many = 1)
    {
        var px = new byte[w * h * 4];
        for (int i = 3; i < px.Length; i += 4) px[i] = 255;
        var r = new Random(7);
        int count = (int)(w * h / 1500.0 * many);
        for (int k = 0; k < count; k++)
        {
            double x = r.NextDouble() * w, y = r.NextDouble() * h, size = Math.Pow(r.NextDouble(), 9), glow = 0.20 + 0.42 * r.NextDouble() + 0.6 * size, warm = r.NextDouble();
            double radius = 0.55 + 1.15 * size;
            for (int yy = (int)(y - 3); yy <= y + 3; yy++)
                for (int xx = (int)(x - 3); xx <= x + 3; xx++)
                {
                    if (xx < 0 || yy < 0 || xx >= w || yy >= h) continue;
                    double d = Math.Sqrt((xx - x) * (xx - x) + (yy - y) * (yy - y)), a = glow * Math.Exp(-d * d / (radius * radius));
                    int i = (yy * w + xx) * 4;
                    px[i] = (byte)Math.Min(255, px[i] + 255 * a * (0.72 + 0.28 * (1 - warm)));
                    px[i + 1] = (byte)Math.Min(255, px[i + 1] + 255 * a * 0.86);
                    px[i + 2] = (byte)Math.Min(255, px[i + 2] + 255 * a * (0.72 + 0.28 * warm));
                }
        }
        var b = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, px, w * 4);
        b.Freeze();
        return b;
    }
}

/// <summary>A ball with a map around it.</summary>
sealed class Globe
{
    static readonly MeshGeometry3D Ball = MakeBall(160, 80);
    readonly AxisAngleRotation3D _spin = new(new Vector3D(0, 1, 0), 0);
    readonly TranslateTransform3D _place = new();
    readonly ImageBrush _map = new() { Stretch = Stretch.Fill };
    public GeometryModel3D Model { get; }

    /// <param name="lean">How its axis is turned.</param>
    /// <param name="shines">Bright by itself, like the Sun.</param>
    /// <param name="night">A second map that shines by itself, such as the lights of cities.</param>
    public Globe(BitmapSource map, double radius, Quaternion lean, bool shines = false, BitmapSource? night = null)
    {
        _map.ImageSource = map;
        Material skin = shines ? new MaterialGroup { Children = { new DiffuseMaterial(Brushes.Black), new EmissiveMaterial(_map) } } : new DiffuseMaterial(_map);
        if (night is not null) skin = new MaterialGroup { Children = { skin, new EmissiveMaterial(new ImageBrush(night)) } };
        Model = new GeometryModel3D(Ball, skin) { Transform = new Transform3DGroup { Children = { new ScaleTransform3D(radius, radius, radius), new RotateTransform3D(_spin), new RotateTransform3D(new QuaternionRotation3D(lean)), _place } } };
    }

    public BitmapSource Map { set => _map.ImageSource = value; }
    public double Spin { set => _spin.Angle = value % 360; }
    public Point3D Place { get => new(_place.OffsetX, _place.OffsetY, _place.OffsetZ); set => (_place.OffsetX, _place.OffsetY, _place.OffsetZ) = (value.X, value.Y, value.Z); }

    static MeshGeometry3D MakeBall(int around, int down)
    {
        var m = new MeshGeometry3D();
        for (int y = 0; y <= down; y++)
            for (int x = 0; x <= around; x++)
            {
                double lat = Math.PI * (0.5 - (double)y / down), lon = 2 * Math.PI * ((double)x / around - 0.5);
                var p = new Point3D(Math.Cos(lat) * Math.Sin(lon), Math.Sin(lat), Math.Cos(lat) * Math.Cos(lon));
                m.Positions.Add(p);
                m.Normals.Add((Vector3D)p);
                m.TextureCoordinates.Add(new Point((double)x / around, (double)y / down));
                if (y == down || x == around) continue;
                int a = y * (around + 1) + x, b = a + around + 1;
                foreach (int i in new[] { a, b, a + 1, a + 1, b, b + 1 }) m.TriangleIndices.Add(i);
            }
        m.Freeze();
        return m;
    }

    /// <summary>A flat ring. The picture runs from its inner to its outer edge.</summary>
    public static MeshGeometry3D Ring(double inner, double outer, int around, Vector3D normal)
    {
        var m = new MeshGeometry3D();
        for (int i = 0; i <= around; i++)
        {
            double a = 2 * Math.PI * i / around, s = Math.Sin(a), c = Math.Cos(a);
            m.Positions.Add(new Point3D(inner * s, 0, inner * c));
            m.Positions.Add(new Point3D(outer * s, 0, outer * c));
            m.TextureCoordinates.Add(new Point(0, 0.5));
            m.TextureCoordinates.Add(new Point(1, 0.5));
            m.Normals.Add(normal);
            m.Normals.Add(normal);
            if (i == around) break;
            int k = i * 2;
            foreach (int j in new[] { k, k + 1, k + 2, k + 2, k + 1, k + 3 }) m.TriangleIndices.Add(j);
        }
        m.Freeze();
        return m;
    }

    /// <summary>Saturn's rings, seen from both sides.</summary>
    public static GeometryModel3D Rings(BitmapSource picture, double radius, Quaternion lean, double bright, TranslateTransform3D? place = null)
    {
        // A light of their own, because light that comes in along their edge would leave them black.
        static ImageBrush Brush(BitmapSource b, double strong) => new(b) { Stretch = Stretch.Fill, Opacity = strong, ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, 1, 1) };
        // The black layer hides what is behind the rings; the second one gives them their colour.
        var skin = new MaterialGroup { Children = { new DiffuseMaterial(Brush(picture, 1)) { Color = Colors.Black, AmbientColor = Colors.Black }, new EmissiveMaterial(Brush(picture, bright)) } };
        var move = new Transform3DGroup { Children = { new ScaleTransform3D(radius, radius, radius), new RotateTransform3D(new QuaternionRotation3D(lean)) } };
        if (place is not null) move.Children.Add(place);
        return new GeometryModel3D(Ring(1.24, 2.27, 180, new Vector3D(0, 1, 0)), skin) { BackMaterial = skin, Transform = move };
    }
}

/// <summary>One planet, large.</summary>
sealed class PlanetScene : SpaceScene
{
    readonly Globe _globe;
    readonly Image _rim, _beat, _sky;
    readonly Canvas _world = new();
    readonly TransformGroup _move = new() { Children = { new ScaleTransform(), new TranslateTransform() } };
    readonly TranslateTransform _skyMove = new();
    readonly double _w, _h, _speed;

    /// <summary>Where the ball is on the screen, and where its light comes from.</summary>
    readonly record struct Pose(double X, double Y, double R, Vector3D Sun, byte Dark, Quaternion Lean, double Start);

    static Pose Find(SpaceBody body, SpaceAngle angle, double w, double h)
    {
        static Quaternion Q(double x, double y, double z, double a) => new(new Vector3D(x, y, z), a);
        double small = Math.Min(w, h), ring = body == SpaceBody.Saturn ? 0.62 : 1;
        // The side worth seeing first: the Pacific is less interesting than Africa, and Pluto's heart is on one side only.
        double start = body switch { SpaceBody.Earth => -20, SpaceBody.Pluto => 0, SpaceBody.Mars => 70, SpaceBody.Jupiter => 130, _ => 0 };
        var lean = Q(0, 0, 1, body == SpaceBody.Uranus ? 82 : -14) * Q(1, 0, 0, body switch { SpaceBody.Saturn => 21, SpaceBody.Pluto => 26, _ => 12 });
        switch (angle)
        {
            case SpaceAngle.Horizon:
                double big = Math.Max(w * 0.95, h * 0.8);
                // The axis lies across the screen, so the ground comes towards you as if you were flying over it, and the poles are never in sight.
                var across = body switch
                {
                    // High enough above the rings to see them rise behind the planet
                    SpaceBody.Saturn => Q(0, 0, 1, -10) * Q(1, 0, 0, 33),
                    // The bands of the large planets run along the horizon.
                    SpaceBody.Jupiter or SpaceBody.Neptune or SpaceBody.Venus => Q(0, 0, 1, -8) * Q(1, 0, 0, -44),
                    _ => Q(0, 0, 1, 78),
                };
                return new(w / 2, h * 0.555 + big, big, new(0.18, 0.80, -0.22), 14, across, start + 60);
            case SpaceAngle.CloseUp:
                return new(w * 0.72, h * 0.78, Math.Max(h * 0.88, w * 0.5) * (ring < 1 ? 0.7 : 1), new(-0.62, 0.52, 0.58), 6, lean, start);
            case SpaceAngle.NightSide:
                return new(w * 0.5, h * 0.52, small * 0.40 * ring, new(0.86, 0.34, -0.52), 7, lean, start - 60);
            default:
                return new(w * 0.5, h * 0.55, small * 0.385 * ring, new(-0.55, 0.36, 0.76), 9, lean, start);
        }
    }

    public static async Task<PlanetScene> Make(SpaceBody body, SpaceAngle angle, double w, double h, double scale)
    {
        var about = Sky.Bodies[body];
        var pose = Find(body, angle, w, h);
        // One pixel of the map for one of the screen where the ball faces you, as far as the map goes.
        // Few sizes, so that two screens can share one, and no more than 4096: beyond that nobody sees a difference, but the memory doubles.
        double need = 2 * Math.PI * pose.R * scale;
        int width = Most ?? (need <= 1024 ? 1024 : need <= 2048 ? 2048 : 4096);
        var map = Sky.Load(about.Map, width);
        var night = body == SpaceBody.Earth && angle == SpaceAngle.NightSide ? Sky.Load("earth-night", 3072) : null;
        var ring = body == SpaceBody.Saturn ? Sky.Load("ring", 0) : null;
        var rim = Task.Run(() => Rim(about, body == SpaceBody.Sun, pose, w, h, angle));
        var stars = Task.Run(() => (Stars((int)Math.Min(2560, w * scale), (int)(Math.Min(2560, w * scale) * h / w), body == SpaceBody.Sun ? 0.3 : 1)));
        var sheet = await map;
        // Measuring a picture this large takes a moment in which nothing else could happen.
        double light = await Task.Run(() => Brightness(sheet, true));
        return new PlanetScene(body, angle, w, h, scale, pose, sheet, light, night is null ? null : await night, ring is null ? null : await ring, await rim, await stars);
    }

    PlanetScene(SpaceBody body, SpaceAngle angle, double w, double h, double scale, Pose pose, BitmapSource map, double bright, BitmapSource? night, BitmapSource? ring, BitmapSource rim, BitmapSource stars)
    {
        (_w, _h, Width, Height, _angle) = (w, h, w, h, angle);
        bool shines = body == SpaceBody.Sun;
        double strong = angle switch { SpaceAngle.NightSide => 0.45, SpaceAngle.Horizon => 0.9, _ => 1 };
        // The light at the edge is bright too, whatever the planet is like.
        Light = Math.Max(1.3 * bright * (shines ? 1.1 : strong), angle switch { SpaceAngle.Horizon => 0.52, SpaceAngle.NightSide => 0.27, _ => 0.16 });
        _speed = angle == SpaceAngle.Horizon ? 0.55 : 1.5;
        _sky = Put(stars, -w * 0.02, -h * 0.02, w * 1.04, h * 1.04);
        _sky.RenderTransform = _skyMove;
        _world.RenderTransform = _move;
        _world.RenderTransformOrigin = new Point(0.5, 0.5);
        (_world.Width, _world.Height) = (w, h);
        Children.Add(_world);

        // The Sun is lit evenly from everywhere, which shows its map just as it is.
        _globe = new Globe(map, pose.R, pose.Lean, false, night) { Place = new Point3D(pose.X - w / 2, h / 2 - pose.Y, 0) };
        _start = pose.Start;
        byte dark = shines ? (byte)255 : pose.Dark;
        var world = new Model3DGroup { Children = { new AmbientLight(Color.FromRgb(dark, dark, dark)), _globe.Model } };
        if (!shines) world.Children.Insert(1, new DirectionalLight(Colors.White, -pose.Sun));
        if (ring is not null) world.Children.Add(Globe.Rings(ring, pose.R, pose.Lean, angle == SpaceAngle.NightSide ? 0.16 : 0.8, (TranslateTransform3D)((Transform3DGroup)_globe.Model.Transform).Children[3]));
        double far = pose.R * 3 + 100;
        var port = new Viewport3D
        {
            Width = w, Height = h, ClipToBounds = true, IsHitTestVisible = false,
            Camera = new OrthographicCamera(new Point3D(0, 0, far), new Vector3D(0, 0, -1), new Vector3D(0, 1, 0), w) { NearPlaneDistance = 1, FarPlaneDistance = far * 2 },
            Children = { new ModelVisual3D { Content = world } },
        };
        _world.Children.Add(port);
        _port = port;
        _rings = ring is not null;
        _still = new BitmapCache(scale);
        double more = More(shines, angle, w, h);
        Image Glow() { var i = new Image { Source = rim, Width = w + 2 * more, Height = h + 2 * more, Stretch = Stretch.Fill }; SetLeft(i, -more); SetTop(i, -more); _world.Children.Add(i); return i; }
        _rim = Glow();
        _beat = Glow();
        _beat.Opacity = 0;
    }

    /// <summary>For the checks.</summary>
    internal static int? Most;
    readonly double _start;
    readonly Viewport3D _port;
    readonly BitmapCache _still;
    readonly bool _rings;
    double _rested;
    (double, double) _at;
    /// <summary>For the checks: 1 draws a moving planet with smooth edges, however long that takes.</summary>
    internal static int Try;

    public override void Update(in SpaceMoment m, Settings s)
    {
        // Smooth edges for a ball as large as the screen take most of the graphics card's time. The light around it covers its edge,
        // so only Saturn's rings need them. A planet that stands still is drawn once, with smooth edges, and kept.
        _rested = _at == (m.Turn, m.Drift) && m.Beat <= 0.001 ? _rested + m.Dt : 0;
        _at = (m.Turn, m.Drift);
        bool still = _rested > 0.5;
        if (_world.CacheMode is not null != still) _world.CacheMode = still ? _still : null;
        var edges = still || _rings || Try == 1 ? EdgeMode.Unspecified : EdgeMode.Aliased;
        if (RenderOptions.GetEdgeMode(_port) != edges) RenderOptions.SetEdgeMode(_port, edges);
        _globe.Spin = _start + m.Turn * _speed;
        double a = m.Drift * 0.11, on = m.Drift > 0 ? Math.Min(1, m.Drift / 3) : 0;
        var size = (ScaleTransform)_move.Children[0];
        size.ScaleX = size.ScaleY = (1 + on * (0.035 + 0.015 * Math.Sin(a * 0.8))) * _near;
        ((TranslateTransform)_move.Children[1]).X = on * _w * 0.014 * Math.Sin(a) + _w * _aside.X;
        ((TranslateTransform)_move.Children[1]).Y = on * _h * 0.012 * Math.Sin(a * 0.73 + 1) + _h * _aside.Y;
        _skyMove.X = on * _w * 0.005 * Math.Sin(a);
        // The light at the edge is a little weaker between two beats, and twice as strong on them.
        _rim.Opacity = 0.9;
        _beat.Opacity = Math.Min(1, m.Beat);
        if (_beat.Visibility == Visibility.Visible != m.Beat > 0.01) _beat.Visibility = m.Beat > 0.01 ? Visibility.Visible : Visibility.Hidden;
    }

    double _near = 1; Vector _aside;
    /// <summary>A planet that reaches over the border of the screen can't come from far away, so it rises from there instead.</summary>
    bool Large => _angle is SpaceAngle.Horizon or SpaceAngle.CloseUp;
    readonly SpaceAngle _angle;

    public override void Leave(double t)
    {
        double e = t * t;
        // Past us, to the left and below. A ball that is cut by the border only moves out over that border, or the cut would show.
        (_near, _aside) = Large ? (1 + 0.25 * e, _angle == SpaceAngle.CloseUp ? new Vector(0.5 * e, 0) : new Vector(0, 0.62 * e)) : (1 + 2.1 * e, new Vector(-0.55 * e, 0.42 * e));
    }

    public override void Arrive(double t)
    {
        double e = Math.Pow(1 - t, 3);
        (_near, _aside) = Large ? (1, _angle == SpaceAngle.CloseUp ? new Vector(0.72 * e, 0) : new Vector(0, 0.7 * e)) : (1 - 0.94 * e, new Vector(0.16 * e, -0.10 * e));
    }

    /// <summary>How much larger than the screen the light around a ball is that can be seen whole.</summary>
    static double More(bool sun, SpaceAngle angle, double w, double h) => (sun ? 0.38 : angle is SpaceAngle.Horizon or SpaceAngle.CloseUp ? 0 : 0.1) * Math.Min(w, h);

    /// <summary>The light at the edge of the ball: thin air that the sun shines through, or the Sun's own glow. Worked out once at half size, it is soft anyway.</summary>
    static BitmapSource Rim(Sky.Body about, bool sun, Pose p, double w, double h, SpaceAngle angle)
    {
        // Where the border of this picture comes into sight during a flight, the light must have ended before it.
        double more = More(sun, angle, w, h), min = Math.Min(w, h);
        (p, w, h) = (p with { X = p.X + more, Y = p.Y + more }, w + 2 * more, h + 2 * more);
        double reach = angle switch { SpaceAngle.Horizon => p.Y - p.R, SpaceAngle.CloseUp => p.X - p.R, _ => Math.Min(Math.Min(p.X, p.Y), Math.Min(w - p.X, h - p.Y)) - p.R };
        double k = Math.Min(0.6, 1300 / Math.Max(w, h));
        int pw = (int)Math.Ceiling(w * k), ph = (int)Math.Ceiling(h * k);
        double cx = p.X * pw / w, cy = p.Y * ph / h, r = p.R * pw / w, unit = min * pw / w;
        reach *= pw / w;
        var light = new Vector(p.Sun.X, -p.Sun.Y);
        light.Normalize();
        // The sharpest part is only as wide as a hair. Large balls have it a little wider.
        double near = unit * 0.0075 * Math.Sqrt(about.Air), wide = unit * (sun ? 0.13 : 0.05) * about.Air, inside = unit * 0.045 * about.Air;
        var px = new byte[pw * ph * 4];
        Parallel.For(0, ph, y =>
        {
            for (int x = 0; x < pw; x++)
            {
                double dx = x + 0.5 - cx, dy = y + 0.5 - cy, d = Math.Sqrt(dx * dx + dy * dy), out_ = d - r;
                if (out_ < -inside * 6) continue;
                double lit = sun ? 1 : Smooth(((dx * light.X + dy * light.Y) / Math.Max(d, 1) + 0.30) / 1.05);
                double white, glow;
                if (out_ >= 0) { white = Math.Exp(-out_ / near); glow = 0.85 * Math.Exp(-out_ / (near * 2.2)) + 0.30 * Math.Exp(-out_ / wide); }
                else { white = 0.8 * Math.Exp(out_ / (near * 0.8)); glow = 0.62 * Math.Exp(out_ / inside) + 0.35 * Math.Exp(out_ / (near * 2)); }
                // Bright right at the edge, to cover its steps, but the Sun itself stays clear.
                if (sun) { if (out_ < 0) glow = 0.22 * Math.Exp(out_ / inside) + 0.78 * Math.Exp(out_ / (near * 0.7)); white *= 0.5; }
                if (out_ > reach * 0.35) glow *= Smooth((reach - out_) / (reach * 0.65));
                double a = Math.Clamp(glow * lit, 0, 1), t = Math.Clamp(white * lit * 0.85, 0, 1);
                // Slightly uneven, so that the fading does not show as steps
                double grain = ((x * 7 + y * 13 + (x ^ y) * 5 & 15) - 7.5) / 15 / 255;
                a = Math.Clamp(a + (a > 0.004 ? grain : 0), 0, 1);
                int i = (y * pw + x) * 4;
                double B(byte c) => (c + (255 - c) * t) * a;
                (px[i], px[i + 1], px[i + 2], px[i + 3]) = ((byte)B(about.Glow.B), (byte)B(about.Glow.G), (byte)B(about.Glow.R), (byte)(255 * a));
            }
        });
        var b = BitmapSource.Create(pw, ph, 96, 96, PixelFormats.Pbgra32, null, px, pw * 4);
        b.Freeze();
        return b;
    }
}

/// <summary>A picture that fills the screen: the Milky Way, the nebula, or a photo.</summary>
sealed class PictureScene : SpaceScene
{
    readonly TransformGroup _move = new() { Children = { new ScaleTransform(), new RotateTransform(), new TranslateTransform() } };
    readonly double _w, _h;
    readonly System.Windows.Shapes.Rectangle _picture, _pulse;

    public static async Task<PictureScene> Make(string name, double w, double h, double scale)
    {
        // Large enough to fill the screen whichever way it is cut
        int width = (int)Math.Min(4096, Math.Ceiling(Math.Max(w, h * 16 / 9) * scale * 1.05));
        var b = await Sky.Load(name, width);
        double light = await Task.Run(() => Math.Max(0.55, Brightness(b, false) * 3.4));
        return new PictureScene(b, w, h, light);
    }

    PictureScene(BitmapSource b, double w, double h, double light)
    {
        (_w, _h, Width, Height, ClipToBounds, Light) = (w, h, w, h, true, light);
        _picture = new() { Width = w, Height = h, Fill = new ImageBrush(b) { Stretch = Stretch.UniformToFill } };
        Children.Add(_picture);
        _picture.RenderTransform = _move;
        _picture.RenderTransformOrigin = new Point(0.5, 0.5);
        _pulse = new() { Width = w, Height = h, Opacity = 0, Fill = new RadialGradientBrush([new(Color.FromArgb(0, 255, 255, 255), 0.55), new(Color.FromArgb(120, 200, 215, 255), 1)]) { RadiusX = 0.78, RadiusY = 0.78 } };
        Children.Add(_pulse);
    }

    public override void Update(in SpaceMoment m, Settings s)
    {
        double a = m.Drift * 0.09, on = m.Drift > 0 ? Math.Min(1, m.Drift / 3) : 0, sway = 2.6 * Math.Sin(m.Turn * 0.035);
        // Turned a little, a picture must be larger to still reach the corners.
        double rad = Math.Abs(sway) * Math.PI / 180, fill = Math.Cos(rad) + Math.Sin(rad) * Math.Max(_w / _h, _h / _w);
        var size = (ScaleTransform)_move.Children[0];
        size.ScaleX = size.ScaleY = fill * (1 + on * (0.055 + 0.025 * Math.Sin(a)) + 0.008 * m.Beat);
        ((RotateTransform)_move.Children[1]).Angle = sway;
        ((TranslateTransform)_move.Children[2]).X = on * _w * 0.014 * Math.Sin(a * 0.7);
        ((TranslateTransform)_move.Children[2]).Y = on * _h * 0.014 * Math.Sin(a * 0.53 + 1);
        _pulse.Opacity = 0.7 * m.Beat;
    }
}

/// <summary>The Sun with all its planets. The camera can fly to one of them and stay beside it.</summary>
sealed class SolarScene : SpaceScene
{
    const double FlyTime = 2.8, Field = 44;
    sealed record Planet(SpaceBody Name, Globe Globe, double Orbit, double Radius, double Start, double Pace, TranslateTransform3D Place);

    readonly List<Planet> _planets = [];
    readonly Globe _sun, _moon;
    readonly Image _glow;
    readonly PerspectiveCamera _camera = new() { FieldOfView = Field, NearPlaneDistance = 0.05, FarPlaneDistance = 400, UpDirection = new Vector3D(0, 1, 0) };
    readonly double _w, _h;
    Point3D _eye, _look, _fromEye, _fromLook;
    double _fly = 1;
    SpaceBody? _at;
    bool _placed;

    public static async Task<SolarScene> Make(double w, double h, double scale)
    {
        var maps = new Dictionary<SpaceBody, BitmapSource>();
        // The ones that can fill a large part of the screen need more detail.
        foreach (var (name, body) in Sky.Bodies) maps[name] = await Sky.Load(body.Map, name is SpaceBody.Moon or SpaceBody.Mercury ? 1024 : 2048);
        var ring = await Sky.Load("ring", 0);
        var stars = await Task.Run(() => Stars((int)Math.Min(2560, w * scale), (int)(Math.Min(2560, w * scale) * h / w)));
        return new SolarScene(w, h, maps, ring, stars);
    }

    SolarScene(double w, double h, Dictionary<SpaceBody, BitmapSource> maps, BitmapSource ring, BitmapSource stars)
    {
        (_w, _h, Width, Height, ClipToBounds, Light) = (w, h, w, h, true, 0.30);
        Put(stars, 0, 0, w, h);
        _glow = Put(Halo(), 0, 0, 10, 10);
        _glow.Stretch = Stretch.Fill;
        var world = new Model3DGroup { Children = { new AmbientLight(Color.FromRgb(96, 96, 104)), new PointLight(Colors.White, new Point3D()) { ConstantAttenuation = 1, LinearAttenuation = 0, QuadraticAttenuation = 0 } } };
        var line = new EmissiveMaterial(_lines);
        foreach (var (name, body) in Sky.Bodies.Where(b => b.Value.Orbit > 0))
            world.Children.Add(new GeometryModel3D(Globe.Ring(body.Orbit - 0.035, body.Orbit + 0.035, 220, new Vector3D(0, 1, 0)), line) { BackMaterial = line });
        _sun = new Globe(maps[SpaceBody.Sun], Sky.Bodies[SpaceBody.Sun].Size, Quaternion.Identity, true);
        world.Children.Add(_sun.Model);
        // Where they are at first: spread out, and none in front of another. 0 is towards the camera.
        double[] starts = [1.2, -1.0, 0.5, 2.4, -1.9, 1.5, 2.5, -2.4, -1.2];
        foreach (var (name, body) in Sky.Bodies.Where(b => b.Value.Orbit > 0))
        {
            var lean = new Quaternion(new Vector3D(0, 0, 1), name switch { SpaceBody.Uranus => 82, SpaceBody.Venus or SpaceBody.Jupiter => -3, _ => -22 });
            var globe = new Globe(maps[name], body.Size, lean);
            var place = (TranslateTransform3D)((Transform3DGroup)globe.Model.Transform).Children[3];
            // Real planets further out are slower too; these take from one minute to ten.
            _planets.Add(new(name, globe, body.Orbit, body.Size, starts[_planets.Count], 2 * Math.PI / (55 * Math.Pow(body.Orbit / 5.2, 1.5)), place));

            world.Children.Add(globe.Model);
        }
        _moon = new Globe(maps[SpaceBody.Moon], Sky.Bodies[SpaceBody.Moon].Size, Quaternion.Identity);
        world.Children.Add(_moon.Model);
        var saturn = _planets.First(p => p.Name == SpaceBody.Saturn);
        world.Children.Add(Globe.Rings(ring, saturn.Radius, new Quaternion(new Vector3D(0, 0, 1), -22), 0.75, saturn.Place));
        Children.Add(new Viewport3D { Width = w, Height = h, Camera = _camera, IsHitTestVisible = false, Children = { new ModelVisual3D { Content = world } } });
    }

    readonly SolidColorBrush _lines = new(Color.FromArgb(150, 150, 175, 220));

    static BitmapSource Halo()
    {
        const int n = 256;
        var px = new byte[n * n * 4];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                double d = Math.Sqrt((x - 127.5) * (x - 127.5) + (y - 127.5) * (y - 127.5)) / 127.5, edge = Math.Clamp(1 - d, 0, 1);
                double a = Math.Clamp((0.95 * Math.Exp(-Math.Max(0, d - 0.16) * 9) + 0.22 * Math.Exp(-d * 2.4)) * edge * (2 - edge), 0, 1);
                int i = (y * n + x) * 4;
                (px[i], px[i + 1], px[i + 2], px[i + 3]) = ((byte)(70 * a), (byte)(165 * a), (byte)(255 * a), (byte)(255 * a));
            }
        var b = BitmapSource.Create(n, n, 96, 96, PixelFormats.Pbgra32, null, px, n * 4);
        b.Freeze();
        return b;
    }

    static readonly Point3D Home = new(0, 27, 66);

    public override void Update(in SpaceMoment m, Settings s)
    {
        // The planets move with either motion, and stand still when that is chosen.
        double time = m.Turn + m.Drift * 0.75;
        foreach (var p in _planets)
        {
            double a = p.Start + time * p.Pace;
            p.Globe.Place = new Point3D(p.Orbit * Math.Sin(a), 0, p.Orbit * Math.Cos(a));
            p.Globe.Spin = time * 7 + p.Start * 40;
        }
        var earth = _planets.First(p => p.Name == SpaceBody.Earth).Globe.Place;
        double month = time * 0.35;
        _moon.Place = new Point3D(earth.X + 1.25 * Math.Sin(month), 0.12, earth.Z + 1.25 * Math.Cos(month));
        _moon.Spin = month * 180 / Math.PI;
        _sun.Spin = time * 2;

        if (s.SpaceFocus != _at || !_placed)
        {
            (_fromEye, _fromLook, _fly) = (_eye, _look, _placed ? 0 : 1);
            (_at, _placed) = (s.SpaceFocus, true);
        }
        _fly = Math.Min(1, _fly + m.Dt / FlyTime);
        var (eye, look) = Goal();
        double t = Smooth(_fly);
        // From nearby the thin lines of the orbits would be broad stripes.
        double lines = _at is null ? t : 1 - t;
        _lines.Opacity = 0.22 + 0.78 * lines;
        _eye = _fromEye + (eye - _fromEye) * t;
        _look = _fromLook + (look - _fromLook) * t;
        if (_fly < 1)
        {
            // Never through the Sun
            double clear = Math.Sqrt(_eye.X * _eye.X + _eye.Z * _eye.Z);
            if (clear < 6) _eye.Y = Math.Max(_eye.Y, 6 - clear + 1);
        }
        _camera.Position = _eye;
        _camera.LookDirection = _look - _eye;

        var (at, depth) = Project(new Point3D());
        _glow.Visibility = depth > 0.5 ? Visibility.Visible : Visibility.Hidden;
        if (depth <= 0.5) return;
        double r = Sky.Bodies[SpaceBody.Sun].Size / depth * Lens * 6 * (1 + 0.16 * m.Beat);
        (_glow.Width, _glow.Height, _glow.Opacity) = (r * 2, r * 2, 0.8 + 0.2 * m.Beat);
        SetLeft(_glow, at.X - r);
        SetTop(_glow, at.Y - r);
    }

    public bool Flying => _fly < 1;

    /// <summary>Beside the chosen planet, on the side where the Sun lights it, or above everything.</summary>
    (Point3D Eye, Point3D Look) Goal()
    {
        if (_at == SpaceBody.Sun) return (new Point3D(0, 4, 17), new Point3D(0, -0.4, 0));
        Point3D place; double radius;
        if (_at == SpaceBody.Moon) (place, radius) = (_moon.Place, 0.26);
        else if (_planets.FirstOrDefault(p => p.Name == _at) is { } p) (place, radius) = (p.Globe.Place, p.Radius * (p.Name == SpaceBody.Saturn ? 1.7 : 1));
        else return (Home, new Point3D(0, -1.5, 0));
        var sunward = new Vector3D(-place.X, 0, -place.Z);
        sunward.Normalize();
        var side = Vector3D.CrossProduct(sunward, new Vector3D(0, 1, 0));
        return (place + (sunward * 0.62 + side * 0.72 + new Vector3D(0, 0.30, 0)) * radius * 6.2, place + new Vector3D(0, -0.12 * radius, 0));
    }

    double Lens => _w / 2 / Math.Tan(Field * Math.PI / 360);

    /// <summary>The place on the screen, and how far in front of the camera.</summary>
    (Point At, double Depth) Project(Point3D p)
    {
        var ahead = _camera.LookDirection; ahead.Normalize();
        var right = Vector3D.CrossProduct(ahead, _camera.UpDirection); right.Normalize();
        var up = Vector3D.CrossProduct(right, ahead);
        var to = p - _camera.Position;
        double depth = Vector3D.DotProduct(to, ahead);
        double k = Lens / Math.Max(depth, 0.01);
        return (new Point(_w / 2 + Vector3D.DotProduct(to, right) * k, _h / 2 - Vector3D.DotProduct(to, up) * k), depth);
    }

    /// <summary>The nearest planet at this place (as shares of the screen). Small ones are easier to hit than they look.</summary>
    public SpaceBody? At(Point share)
    {
        var p = new Point(share.X * _w, share.Y * _h);
        SpaceBody? best = null;
        double nearest = double.PositiveInfinity;
        foreach (var (name, place, radius) in _planets.Select(x => (x.Name, x.Globe.Place, x.Radius)).Append((SpaceBody.Sun, new Point3D(), Sky.Bodies[SpaceBody.Sun].Size)))
        {
            var (at, depth) = Project(place);
            if (depth <= 0) continue;
            double r = radius / depth * Lens, away = (at - p).Length;
            if (away > Math.Max(r, _w * 0.022)) continue;
            // Inside a disc counts most; then the closest.
            double score = away < r ? depth * 0.001 : away;
            if (score < nearest) (nearest, best) = (score, name);
        }
        return best;
    }

    /// <summary>For the checks.</summary>
    internal Point Where(SpaceBody b) { var p = Project(b == SpaceBody.Sun ? new Point3D() : _planets.First(x => x.Name == b).Globe.Place).At; return new Point(p.X / _w, p.Y / _h); }
}
