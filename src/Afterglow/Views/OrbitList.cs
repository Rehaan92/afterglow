using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using Afterglow.Core;
using Afterglow.Services;

namespace Afterglow.Views;

/// <summary>
/// A small moon in the bottom left corner with songs around its edge, like the hand of a clock each: earlier ones above, the current one
/// brightest, and the ones to come below. When the song changes, everything turns by one place. The user can turn it too, like a wheel; a click on a song chooses it.
/// </summary>
sealed class OrbitList : Canvas
{
    /// <summary>Sizes on a 1080-high screen.</summary>
    const double Moon = 128, Start = 156, CoverSide = 50, TextWide = 220, Step = 15.5, TurnTime = 1.1, WheelTime = 0.3, BackTime = 0.8;
    /// <summary>How far the songs reach from the corner.</summary>
    public const double Reach = Start + CoverSide + 14 + TextWide;
    const double First = 3, Last = 86;

    sealed class Row
    {
        public required FrameworkElement Look;
        public required RotateTransform Turn;
        public required SongItem Song;
        public double From, To, FromSeen, ToSeen, Angle, Seen;
        public bool? Can;
    }

    readonly Dictionary<string, Row> _rows = [];
    readonly Viewport3D _ball = new() { IsHitTestVisible = false, ClipToBounds = false };
    readonly Model3DGroup _world = new() { Children = { new AmbientLight(Color.FromRgb(24, 24, 28)), new DirectionalLight(Colors.White, new Vector3D(-0.35, -0.75, -0.7)) } };
    /// <summary>_edge smooths the edge of the moon, which the graphics card would only do at a high price.</summary>
    readonly System.Windows.Shapes.Ellipse _glow = new(), _path = new() { StrokeThickness = 1 }, _edge = new() { StrokeThickness = 2 };
    readonly TextBlock _from = new() { Text = "Up next on Spotify", Foreground = new SolidColorBrush(Color.FromArgb(0x8C, 255, 255, 255)), Opacity = 0 };
    Globe? _globe;
    double _since = double.NegativeInfinity, _spinFrom, _spinTo, _unit, _height;
    Color _color;
    bool _loading;

    public event Action? Ready;
    /// <summary>A song that is not the current one was clicked.</summary>
    public event Action<SongItem>? Clicked;
    /// <summary>The user has begun to turn the wheel (true), or it is back at the current song.</summary>
    public event Action<bool>? Browsing;
    public bool Browsed { get; private set; }
    /// <summary>The song that is brightest: the one that plays, or the one the user has turned to.</summary>
    internal SongItem? Chosen => At >= 0 && At < _songs.Count ? _songs[At] : null;
    int At => _place + _offset;
    IReadOnlyList<SongItem> _songs = [];
    string? _current;
    int _place, _offset;
    double _wheel, _time = TurnTime;
    bool _ahead;
    readonly System.Windows.Threading.DispatcherTimer _back = new() { Interval = TimeSpan.FromSeconds(6) };
    /// <summary>The moon itself, which plays the song that the wheel has been turned to.</summary>
    readonly System.Windows.Shapes.Ellipse _press = new() { Fill = Brushes.Transparent, IsHitTestVisible = false, Cursor = System.Windows.Input.Cursors.Hand };
    public bool Turning => MediaSource.Now() - _since < _time;
    internal IEnumerable<(SongItem Song, double Angle, double Opacity)> Shown => _rows.Values.Where(r => r.Seen > 0.01).OrderByDescending(r => r.Angle).Select(r => (r.Song, r.Angle, r.Seen));

    public OrbitList()
    {
        // The window switches this on while the mouse is in use.
        IsHitTestVisible = false;
        foreach (UIElement e in new UIElement[] { _glow, _path, _edge, _from }) e.IsHitTestVisible = false;
        _ball.Children.Add(new ModelVisual3D { Content = _world });
        RenderOptions.SetEdgeMode(_ball, EdgeMode.Aliased);
        _ball.Camera = new OrthographicCamera(new Point3D(0, 0, 4), new Vector3D(0, 0, -1), new Vector3D(0, 1, 0), 2) { NearPlaneDistance = 0.5, FarPlaneDistance = 8 };
        foreach (UIElement e in new UIElement[] { _glow, _path, _ball, _edge, _from, _press }) Children.Add(e);
        _back.Tick += (_, _) => Rest();
        _press.MouseLeftButtonUp += (_, e) => { e.Handled = true; Choose(); };
    }

    /// <summary>The songs have changed.</summary>
    /// <param name="ahead">The songs to come are known, so the current one is in the middle of the arc instead of at its end.</param>
    public void Set(IReadOnlyList<SongItem> songs, int current, bool ahead, double unit)
    {
        if (unit != _unit) { foreach (var r in _rows.Values) Children.Remove(r.Look); _rows.Clear(); _unit = unit; }
        string? now = current >= 0 && current < songs.Count ? songs[current].Id : null;
        // Another song plays, so the wheel is there and no longer where the user turned it.
        bool stop = Browsed && now != _current;
        if (now != _current) _offset = 0;
        bool other = now != _current;
        (_songs, _place, _current, _ahead) = (songs, current, now, ahead);
        _offset = Math.Clamp(_offset, Math.Min(0, -_place), Math.Max(0, songs.Count - 1 - _place));
        if (stop) Browse(false);
        Arrange(0, TurnTime, other);
        if (stop) Browsing?.Invoke(false);
    }

    void Browse(bool on)
    {
        (Browsed, _wheel) = (on, 0);
        _back.Stop();
        _press.IsHitTestVisible = on;
        _from.Text = on ? "Click a song to play it" : "Up next on Spotify";
    }

    /// <summary>Turns the wheel: forward to the songs to come, back to earlier ones. Touchpads send small parts of a step.</summary>
    public void Turn(double by)
    {
        if (_songs.Count == 0 || _place < 0) return;
        if (!Browsed) { Browse(true); Browsing?.Invoke(true); }
        _back.Stop();
        _back.Start();
        if (_wheel * by < 0) _wheel = 0;
        _wheel += by;
        int steps = (int)_wheel;
        _wheel -= steps;
        int to = Math.Max(-_place, Math.Min(_offset + steps, _songs.Count - 1 - _place));
        (steps, _offset) = (to - _offset, to);
        Arrange(steps, WheelTime);
    }

    /// <summary>Turns back to the song that plays.</summary>
    public void Rest()
    {
        if (!Browsed) return;
        int by = -_offset;
        _offset = 0;
        Browse(false);
        Arrange(by, BackTime);
        Browsing?.Invoke(false);
    }

    /// <summary>Plays the song that the wheel has been turned to.</summary>
    public void Choose()
    {
        if (!Browsed || Chosen is not { } song || song.Id == _current) return;
        _back.Stop();
        _back.Start();
        Clicked?.Invoke(song);
    }

    /// <param name="by">How many places the user has turned; 0 when the songs themselves have changed.</param>
    void Arrange(int by, double time, bool other = false)
    {
        var songs = _songs;
        int current = At;
        bool fresh = _rows.Count == 0, ahead = _ahead;
        double middle = ahead || Browsed ? 44 : 12, way = by == 0 ? Step : by * Step;
        var wanted = new HashSet<string>();
        bool moved = false;
        foreach (var r in _rows.Values) (r.From, r.FromSeen) = (r.Angle, r.Seen);
        for (int i = 0; i < songs.Count; i++)
        {
            double to = middle + (current - i) * Step;
            if (to is < First - Step or > Last + Step) continue;
            var song = songs[i];
            wanted.Add(song.Id);
            double seen = to is < First - 1 or > Last ? 0 : i == current ? 1 : Math.Max(0.16, 0.62 - 0.11 * (Math.Abs(i - current) - 1));
            if (!_rows.TryGetValue(song.Id, out var row) || row.Song != song)
            {
                // A cover that has just arrived replaces the row where it is.
                var made = Make(song);
                (made.From, made.FromSeen) = row is null ? (fresh ? to : to - way, 0) : (row.From, row.FromSeen);
                if (row is not null) Children.Remove(row.Look);
                _rows[song.Id] = row = made;
                Children.Add(row.Look);
            }
            moved |= Math.Abs(row.From - to) > 0.5 || Math.Abs(row.FromSeen - seen) > 0.01;
            (row.To, row.ToSeen) = (to, seen);
        }
        foreach (var r in _rows.Values.Where(r => !wanted.Contains(r.Song.Id))) { (r.To, r.ToSeen) = (r.From + way, 0); moved = true; }
        _from.Tag = ahead || Browsed;
        if (!moved) return;
        (_spinFrom, _spinTo) = (Spin, fresh || by == 0 && !other ? _spinTo : _spinTo + way);
        (_since, _time) = (MediaSource.Now(), time);
        if (_globe is null && !_loading) Load();
    }

    double Spin => _spinFrom + (_spinTo - _spinFrom) * Ease;
    double Ease { get { double t = Math.Clamp((MediaSource.Now() - _since) / _time, 0, 1); return _time < TurnTime ? 1 - Math.Pow(1 - t, 3) : t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(2 - 2 * t, 3) / 2; } }

    public void Update(double height, Color color)
    {
        double t = Ease, u = _unit, reach = Moon * u, x = 14 * u, y = height - 14 * u;
        if (height != _height || color != _color)
        {
            (_height, _color) = (height, color);
            void Circle(FrameworkElement e, double r) { e.Width = e.Height = r * 2; SetLeft(e, x - r); SetTop(e, y - r); }
            Circle(_ball, reach);
            Circle(_glow, reach * 1.55);
            Circle(_path, (Start - 13) * u);
            Circle(_edge, reach + 1);
            Circle(_press, reach);
            Color A(byte a) => Color.FromArgb(a, color.R, color.G, color.B);
            _glow.Fill = new RadialGradientBrush([new(A(150), 0.60), new(A(56), 0.72), new(A(0), 1)]);
            _path.Stroke = new SolidColorBrush(A(64));
            _edge.Stroke = new SolidColorBrush(A(150));
            _from.FontSize = 14 * u;
            SetLeft(_from, (Start + CoverSide + 22) * u);
            SetTop(_from, height - 32 * u);
        }
        if (_globe is not null) _globe.Spin = Spin * 1.5;
        foreach (var (id, r) in _rows.ToList())
        {
            r.Angle = r.From + (r.To - r.From) * t;
            r.Seen = r.FromSeen + (r.ToSeen - r.FromSeen) * t;
            if (t >= 1 && r.ToSeen == 0) { Children.Remove(r.Look); _rows.Remove(id); continue; }
            double look = r.Seen * Math.Clamp((r.Angle - First + 6) / 5, 0, 1);
            if (r.Look.Opacity != look) r.Look.Opacity = look;
            bool can = look > 0.1 && id != _current;
            // Kept here because WPF says no for everything while the whole list is switched off.
            if (r.Can != can) r.Look.IsHitTestVisible = (r.Can = can) == true;
            if (r.Turn.Angle != -r.Angle) r.Turn.Angle = -r.Angle;
            SetLeft(r.Look, x);
            SetTop(r.Look, y - r.Look.Height / 2);
        }
    }

    async void Load()
    {
        _loading = true;
        try
        {
            var map = await Sky.Load("moon", 1024);
            _globe = new Globe(map, 1, new Quaternion(new Vector3D(0, 0, 1), -12)) { Spin = Spin };
            _world.Children.Add(_globe.Model);
            Ready?.Invoke();
        }
        catch (Exception ex) { Log.Write("Song list", ex); }
    }

    Row Make(SongItem song)
    {
        double u = _unit;
        TextBlock Text(string text, double size, FontWeight weight, byte strength) => new()
        {
            Text = text, FontSize = size * u, FontWeight = weight, FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"), Foreground = new SolidColorBrush(Color.FromArgb(strength, 255, 255, 255)),
            TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = TextWide * u,
        };
        var cover = new Border { Width = CoverSide * u, Height = CoverSide * u, CornerRadius = new CornerRadius(4 * u), Background = song.Cover is null ? new SolidColorBrush(Color.FromRgb(46, 44, 56)) : new ImageBrush(song.Cover) { Stretch = Stretch.UniformToFill } };
        RenderOptions.SetBitmapScalingMode(cover, BitmapScalingMode.HighQuality);
        if (song.Cover is null) cover.Child = new TextBlock { Text = "\uE8D6", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 20 * u, Foreground = new SolidColorBrush(Color.FromArgb(0x99, 255, 255, 255)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var words = new StackPanel { Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14 * u, 0, 0, 0), Children = { Text(song.Title, 19, FontWeights.SemiBold, 255) } };
        if (song.Artist.Length > 0) words.Children.Add(Text(song.Artist, 15, FontWeights.Normal, 0xB4));
        // From the middle of the moon outwards, so that turning it moves the song around the edge.
        double height = (CoverSide + 6) * u;
        var turn = new RotateTransform(0, 0, height / 2);
        var look = new StackPanel { Orientation = Orientation.Horizontal, Height = height, Opacity = 0, RenderTransform = turn, CacheMode = new BitmapCache(1.5) { EnableClearType = false }, Children = { new Border { Width = Start * u }, cover, words } };
        look.Cursor = System.Windows.Input.Cursors.Hand;
        look.MouseLeftButtonUp += (_, e) => { e.Handled = true; if (Browsed) { _back.Stop(); _back.Start(); } Clicked?.Invoke(song); };
        return new Row { Look = look, Turn = turn, Song = song };
    }

    public bool Ahead => _from.Tag is true;
    /// <summary>The line that says where the queue comes from.</summary>
    public void Label(double opacity) { double to = Ahead ? opacity : 0; if (_from.Opacity != to) _from.Opacity = to; }
}
