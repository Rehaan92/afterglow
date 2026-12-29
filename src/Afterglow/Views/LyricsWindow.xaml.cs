using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Afterglow.Core;
using Afterglow.Glow;
using Afterglow.Services;
using Page = Afterglow.Core.Page;

namespace Afterglow.Views;

/// <summary>The full-screen view: the cover page, and the clock and lyrics it opens into.</summary>
public partial class LyricsWindow : Window
{
    const double IdleSeconds = 3;
    /// <summary>Seconds for the cover to wake up, to turn into the lyrics, and to come back.</summary>
    const double WakeTime = 0.9, LeaveTime = 1.0, ReturnTime = 0.75, OpenTime = 1.5, FoldTime = 1.05, ArtFade = 0.6, BackFade = 1.2;

    readonly MediaSource _media;
    readonly Settings _settings;
    readonly ColorFade _colors;
    readonly Action _openSettings;
    readonly DispatcherTimer _noSong = new() { Interval = TimeSpan.FromSeconds(0.5) };
    readonly TransformGroup _artMove, _haloMove, _backMove;
    readonly DispatcherTimer _clock = new(DispatcherPriority.Background), _idle = new(DispatcherPriority.Background);
    readonly LyricsStage _stage;
    readonly ParticleField _specks = new();
    readonly AudioPulse.Listener? _beat;
    (LyricsStyle, string, double, bool, ClockPlace) _look;
    /// <summary>0 is asleep or cover, 1 is awake or lyrics.</summary>
    double _wake, _shift, _breath, _last, _drift;
    /// <summary>What the picture behind the lyrics was made from.</summary>
    (Artwork? Art, LyricsBackground Mode, bool Alone, double Width, double Height) _backOf;
    bool _volumeLoading;
    readonly TranslateTransform _clockMove = new();
    Page _page;
    string? _songKey;
    Artwork? _shownArt;
    bool _rendering, _suspended;
    Point _lastMouse = new(double.NaN, 0);
    Display? _display;

    /// <summary>Several windows can share one, so that they turn together. Whoever shares it also tells it about new songs.</summary>
    public CoverFlow Flow { get; }
    readonly bool _ownFlow;
    ScreenRole _role;
    /// <summary>What this display shows: the cover and the lyrics, only the picture, or only the cover.</summary>
    public ScreenRole Role
    {
        get => _role;
        set
        {
            _role = value;
            foreach (var e in new UIElement[] { CoverLyrics, SoonerButton, LaterButton, OffsetText, CoverButton, EditButton }) e.Visibility = value == ScreenRole.Lyrics ? Visibility.Visible : Visibility.Collapsed;
            CoverEdit.Visibility = value is ScreenRole.Lyrics or ScreenRole.Controls ? Visibility.Visible : Visibility.Collapsed;
            CoverSwap.Visibility = value == ScreenRole.Controls ? Visibility.Visible : Visibility.Collapsed;
            // The lyrics screen of two-screen mode never shows a cover or a button and never takes the keyboard. The control screen is a
            // window like any other, so that other programs can be used in front of it.
            if (IsStage)
            {
                _shift = 1;
                foreach (var e in new UIElement[] { CoverLayer, Side, Controls }) e.Visibility = Visibility.Collapsed;
                ShowActivated = ShowInTaskbar = Focusable = false;
                Title = "Afterglow lyrics screen";
            }
            Topmost = value is not (ScreenRole.Controls or ScreenRole.Wallpaper);
            ShowTwo();
            _stage.Reset();
            ShowBackdrop();
            if (IsLoaded) Refresh();
        }
    }
    bool ArtOnly => _role == ScreenRole.AlbumArt;
    /// <summary>The lyrics screen of two-screen mode.</summary>
    internal bool IsStage => _role is ScreenRole.Stage or ScreenRole.Wallpaper;
    bool IsWallpaper => _role == ScreenRole.Wallpaper;
    /// <summary>What is on screen, or on its way there.</summary>
    public Page Page => _page;
    /// <summary>How far the cover has turned into the lyrics, 0 to 1.</summary>
    internal double Shift => _shift;
    internal bool Drawing => _rendering;
    internal Display? Where => _display;
    internal double? PhraseStart => _stage.PhraseStart;
    internal LyricScene? Scene => _stage.Current;
    internal void Redraw(bool wake = false) { if (wake) Wake(); Update(); }
    internal string SongText => CoverTitle.Text;
    /// <summary>Set by the checks, so that a test never takes the keyboard away from whoever is using the PC.</summary>
    internal static bool Quiet;

    public LyricsWindow(MediaSource media, Settings settings, ColorFade colors, Action openSettings, AudioPulse? pulse = null, CoverFlow? flow = null)
    {
        InitializeComponent();
        (Flow, _ownFlow) = (flow ?? new CoverFlow(MediaSource.Now), flow is null);
        Flow.Changed += Refresh;
        _beat = pulse is null ? null : new AudioPulse.Listener(pulse);
        Specks.Children.Add(_specks);
        SpaceHost.Children.Add(_space);
        LyricsLayer.Children.Add(_next);
        Root.Children.Insert(Root.Children.IndexOf(CoverLayer) + 1, _hop);
        RingLayer.Children.Add(_ring);
        _ring.Ready += Refresh;
        OrbitLayer.Children.Add(_orbit);
        _orbit.Ready += Refresh;
        _notes = pulse?.NewSpectrum() ?? new Spectrum(new SoundTail());
        _space.Ready += Refresh;
        Root.Children.Add(_edges);
        (_media, _settings, _colors, _openSettings) = (media, settings, colors, openSettings);
        if (Quiet) { ShowActivated = ShowInTaskbar = false; SourceInitialized += (_, _) => Native.AddExStyle(this, true); }
        CoverArt.RenderTransform = OldArt.RenderTransform = _artMove = new TransformGroup { Children = { new ScaleTransform(), new TranslateTransform() } };
        Halo.RenderTransform = _haloMove = new TransformGroup { Children = { new ScaleTransform(), new TranslateTransform() } };
        Back.RenderTransform = OldBack.RenderTransform = _backMove = new TransformGroup { Children = { new ScaleTransform(), new TranslateTransform() } };
        ClockPanel.RenderTransform = _clockMove;
        PanelHost.RenderTransform = _panelMove;
        CoverLayer.RenderTransform = _coverMove;
        _spot = (settings.LyricsX, settings.LyricsY);
        _settle.Tick += (_, _) => Settle();
        media.Volume.Changed += ShowVolume;
        VolumeSlider.ValueChanged += (_, a) => { if (!_volumeLoading) _media.Volume.Set(a.NewValue / 100); };
        Flow.SetPlaying(media.SteadyPlaying);
        Flow.CoverSeconds = settings.CoverSeconds;
        _look = Look;
        _stage = new LyricsStage { Layout_ = Layout, RenderTransform = _slide };
        Stage.Children.Add(_stage);
        _songKey = media.Track?.Key;
        _wake = media.SteadyPlaying ? 1 : 0;
        _noSong.Tick += (_, _) => { _noSong.Stop(); ShowSong(); };
        media.SteadyChanged += OnSteady;
        media.ArtChanged += ShowArt;
        _clock.Tick += (_, _) => ShowClock();
        _idle.Interval = TimeSpan.FromSeconds(IdleSeconds);
        _idle.Tick += (_, _) => GoIdle();
        media.StateChanged += OnState;
        media.TrackChanged += OnTrack;
        settings.Changed += OnSettingsChanged;
        Root.SizeChanged += (_, _) => Resize();
        SourceInitialized += (_, _) =>
        {
            Native.DarkFrame(this);
            if (IsStage) Native.NeverActivate(this);
            HwndSource.FromHwnd(Native.Handle(this))!.AddHook(Hook);
        };
        Loaded += (_, _) => { Place(); ShowClock(); if (media.Track is null) _noSong.Start(); else ShowSong(); ShowArt(); OnState(); ShowOffset(); ShowVolume(); Wake(); if (ShowActivated) { Activate(); Focus(); } Edges(); };
        Activated += (_, _) => Edges();
        Deactivated += (_, _) => Edges();
        Closing += (_, _) => { _closing = true; Edges(); };
        Closed += (_, _) => Cleanup();
    }

    // ---- edge light ----

    /// <summary>Draws the edge light inside this window while it covers its display.</summary>
    internal GlowController? Light { get; init; }
    readonly GlowLayer _edges = new();
    bool _closing;
    internal GlowLayer EdgeLayer => _edges;

    void Edges()
    {
        // The controls of two-screen mode are a normal window, which others can cover; the light must then stay above those.
        bool covers = IsLoaded && !_closing && !IsWallpaper && WindowState != WindowState.Minimized && (_role != ScreenRole.Controls || IsActive);
        Light?.Cover(_edges, covers ? _display?.Key : null);
    }

    void Cleanup()
    {
        Flow.Changed -= Refresh;
        _settle.Stop();
        ClosePanel(false);
        _clock.Stop();
        _idle.Stop();
        _noSong.Stop();
        _media.SteadyChanged -= OnSteady;
        _media.ArtChanged -= ShowArt;
        _media.Volume.Changed -= ShowVolume;
        _media.StateChanged -= OnState;
        _media.TrackChanged -= OnTrack;
        _settings.Changed -= OnSettingsChanged;
        Render(false);
        _beat?.Stop();
        Mouse.OverrideCursor = null;
    }

    // ---- window ----

    public void OpenOn(Display display)
    {
        _display = display;
        new WindowInteropHelper(this).EnsureHandle();
        Place();
        Show();
        Place();
    }

    /// <summary>Where in the desktop this window hangs, for a wallpaper.</summary>
    internal DesktopHost.Place? Behind { get; private set; }
    nint _frame;

    /// <summary>Opens as a wallpaper. False when Windows does not allow it; the window is then not shown.</summary>
    internal bool OpenBehind(Display display, DesktopHost.Place at)
    {
        _display = display;
        nint hwnd = new WindowInteropHelper(this).EnsureHandle();
        if ((_frame = DesktopHost.Attach(hwnd, at)) == 0) return false;
        nint frame = _frame;
        Closed += (_, _) => DesktopHost.Remove(frame);
        Behind = at;
        Place();
        Show();
        Place();
        return DesktopHost.Holds(hwnd, at, display);
    }

    void Place()
    {
        if (_display is not { } d || Native.Handle(this) == 0) return;
        if (IsWallpaper) { if (Behind is { } at) DesktopHost.Move(Native.Handle(this), _frame, at, d); return; }
        if (_role == ScreenRole.Controls) Native.PlaceNormal(this, d.X, d.Y, d.Width, d.Height); else Native.PlaceTopmost(this, d.X, d.Y, d.Width, d.Height);
    }

    public void DisplaysChanged(Display display) { _display = display; Place(); ShowTwo(); Edges(); }

    nint Hook(nint hwnd, int msg, nint w, nint l, ref bool handled)
    {
        // Keep covering exactly one monitor when Windows suggests a size for a new scale.
        if (msg == Native.WM_DPICHANGED) Dispatcher.BeginInvoke(Place, DispatcherPriority.Loaded);
        // Windows limits a window to the size of the desktop, which can be out of date for a moment while a larger monitor is being connected.
        if (msg == 0x24) { System.Runtime.InteropServices.Marshal.WriteInt32(l, 32, 16000); System.Runtime.InteropServices.Marshal.WriteInt32(l, 36, 16000); }
        if (IsStage && msg == Native.WM_MOUSEACTIVATE) { handled = true; return 3; }                         // a click there changes nothing, not even which window has the keyboard
        if (IsStage && msg == 0x112 && ((int)w & 0xFFF0) == 0xF020) { handled = true; return 0; }             // "Minimise"
        return 0;
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        if (IsStage && WindowState != WindowState.Normal) { WindowState = WindowState.Normal; Place(); }
        Edges();
    }

    public bool Suspended { set { if (value == _suspended) return; _suspended = value; OnState(); } }
    /// <summary>Set while a full-screen game runs: the words go on, and everything that costs more rests.</summary>
    public bool Calm { get => _calm; set { if (value == _calm) return; _calm = value; _calmFor = 0; Refresh(); } }
    bool _calm;
    double _calmFor;

    // ---- state ----

    public void SetLyrics(LyricsTimeline? lyrics, LyricsState state)
    {
        Flow.Lyrics = state;
        CoverLyrics.IsEnabled = _media.Track is not null && state is LyricsState.Looking or LyricsState.Found;
        CoverLyrics.Content = _media.Track is null ? "Lyrics" : state switch
        {
            LyricsState.None => "No synced lyrics for this song",
            LyricsState.Offline => "Can't reach the lyrics service",
            _ => "Lyrics",
        };
        _stage.SetLyrics(lyrics);
        Refresh();
    }

    void OnTrack()
    {
        ShowOffset();
        // Songs are swapped in place; "nothing playing" waits, because some players vanish for a moment between songs.
        _noSong.Stop();
        if (_media.Track is null) { _noSong.Start(); return; }
        ShowSong();
        if (_media.Track.Key == _songKey) return;       // only a detail, such as the album, arrived late
        _songKey = _media.Track.Key;
        if (_ownFlow) Flow.NewSong();
        Refresh();
    }

    void ShowSong()
    {
        var t = _media.Track;
        CoverTitle.Text = t?.Title ?? "Nothing playing";
        CoverArtist.Text = t is null ? "Start a song in any music app" : t.Artist;
        CoverPrevious.IsEnabled = CoverPlay.IsEnabled = CoverNext.IsEnabled = SidePrevious.IsEnabled = SidePlay.IsEnabled = SideNext.IsEnabled = t is not null;
        OnState();
        if (t is null) (_songKey, CoverLyrics.IsEnabled, CoverLyrics.Content) = (null, false, "Lyrics");
    }

    void OnSteady()
    {
        Flow.SetPlaying(_media.SteadyPlaying);
        OnState();
    }

    void OnSettingsChanged()
    {
        Flow.CoverSeconds = _settings.CoverSeconds;
        ShowOffset();
        if (_look != Look)
        {
            bool style = _look.Item1 != Look.Item1;
            _look = Look;
            PlaceClock();
            if (style) _stage.Reset(); else _stage.Relay();
            Refresh();
        }
        if (_spot != (_settings.LyricsX, _settings.LyricsY))
        {
            // The words follow the mouse as they are, and are laid out for their new place when it rests.
            _spot = (_settings.LyricsX, _settings.LyricsY);
            if (_laid is { } laid)
            {
                var to = Region().Where;
                (_slide.X, _slide.Y) = (to.X + to.Width / 2 - laid.X - laid.Width / 2, to.Y + to.Height / 2 - laid.Y - laid.Height / 2);
            }
            _settle.Stop();
            _settle.Start();
            Refresh();
        }
        ShowBackdrop();
        ShowTwo();
    }

    /// <summary>The settings that change how the lyrics are laid out.</summary>
    (LyricsStyle, string, double, bool, ClockPlace) Look => (_settings.Style, _settings.Font, _settings.TextSize, HasOrbit, _settings.Clock);
    (double?, double?) _spot;
    /// <summary>Where the lyrics on screen were laid out, and how far they have been dragged since.</summary>
    Rect? _laid;
    readonly TranslateTransform _slide = new();
    readonly DispatcherTimer _settle = new() { Interval = TimeSpan.FromMilliseconds(160) };

    void Settle()
    {
        _settle.Stop();
        (_slide.X, _slide.Y) = (0, 0);
        _stage.Relay();
        Refresh();
    }

    /// <summary>Shows a change now, and starts drawing frames if it needs an animation.</summary>
    void Refresh() { Update(); Render(Moving); }

    public void AskLyrics() => Flow.AskLyrics();
    public void AskCover() => Flow.AskCover();

    void OnState()
    {
        CoverPlay.Content = SidePlay.Content = _media.IsPlaying ? "\uE769" : "\uE768";
        CoverBack.IsEnabled = CoverForward.IsEnabled = SideBack.IsEnabled = SideForward.IsEnabled = _media.CanSeek && _media.Track is not null;
        foreach (var b in new[] { CoverBack, SideBack }) b.ToolTip = _media.CanSeek ? "Back 15 seconds" : null;
        foreach (var b in new[] { CoverForward, SideForward }) b.ToolTip = _media.CanSeek ? "Forward 15 seconds" : null;
        Refresh();
    }

    /// <summary>Whether anything on screen is still changing. A paused song that has settled needs no frames at all.</summary>
    bool Moving => !_suspended && (_media.SteadyPlaying || _wake != 0 || _hop.Strength > 0 || _dim != DimGoal || _shift != Goal || _artShare < 1 || (_shift > 0 && (OldBack.Source is not null || _backShare < 1)) || _colors.Active || (_shift > 0 && (_space.Busy || _sky != (InSpace ? 1 : 0) || _ringOn != (_settings.Ring && !ArtOnly ? 1 : 0) || _orbitOn != (HasOrbit ? 1 : 0) || _orbit.Turning)) || (_shift > 0 && _stage.Leaving));
    double Goal => _page == Page.Lyrics ? 1 : 0;
    /// <summary>In two-screen mode a paused song dims the lyrics screen; everything on it stays where it is.</summary>
    double _dim;
    double DimGoal => _role == ScreenRole.Stage && !_media.SteadyPlaying && _media.Track is not null ? 1 : 0;
    const double DimTime = 0.6, DimTo = 0.62;

    /// <summary>Per-frame drawing only happens while something moves.</summary>
    void Render(bool on)
    {
        if (on == _rendering) return;
        _rendering = on;
        _last = MediaSource.Now();
        if (on) CompositionTarget.Rendering += OnFrame; else CompositionTarget.Rendering -= OnFrame;
    }

    void OnFrame(object? s, EventArgs e) => Refresh();

    void Resize()
    {
        double u = Unit;
        ClockPanel.Margin = new Thickness(0, 62 * u, 0, 0);
        DateText.FontSize = 26 * u;
        TimeText.FontSize = 138 * u;
        TimeText.LineHeight = 146 * u;
        (CornerTime.FontSize, CornerTime.LineHeight, CornerDate.FontSize) = (44 * u, 48 * u, 16 * u);
        PlaceClock();
        _stage.Reset();
        OnSongs();
        SizeCover();
        ShowBackdrop();
        Update();
    }

    /// <summary>1.0 on a 1080-high screen, so proportions hold on any monitor.</summary>
    double Unit => Math.Max(0.4, Math.Min(Root.ActualHeight / 1080, Root.ActualWidth / 1700));

    void ShowClock()
    {
        var now = DateTime.Now;
        DateText.Text = now.ToString("dddd, d MMMM", CultureInfo.CurrentCulture);
        CornerDate.Text = now.ToString("ddd d MMM", CultureInfo.CurrentCulture);
        CornerTime.Text = TimeText.Text = now.ToString(CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern.Replace("tt", "").Trim(), CultureInfo.CurrentCulture);
        _clock.Interval = TimeSpan.FromMilliseconds(60_000 - now.Second * 1000 - now.Millisecond + 20);
        _clock.Start();
    }

    /// <summary>The corner of the small clock. The song list keeps the bottom left for itself.</summary>
    ClockPlace ClockAt => _settings.Clock == ClockPlace.BottomLeft && HasOrbit ? ClockPlace.TopLeft : _settings.Clock;
    bool ClockAbove => ClockAt is ClockPlace.TopLeft or ClockPlace.TopRight;
    bool ClockBelow => ClockAt is ClockPlace.BottomLeft or ClockPlace.BottomRight;

    void PlaceClock()
    {
        ClockPanel.Visibility = ClockAt == ClockPlace.Large ? Visibility.Visible : Visibility.Hidden;
        CornerClock.Visibility = ClockAbove || ClockBelow ? Visibility.Visible : Visibility.Hidden;
        bool right = ClockAt is ClockPlace.TopRight or ClockPlace.BottomRight;
        CornerClock.HorizontalAlignment = CornerTime.HorizontalAlignment = CornerDate.HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        CornerClock.VerticalAlignment = ClockAbove ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        double u = Unit;
        CornerClock.Margin = new Thickness(44 * u, 34 * u, 44 * u, 34 * u);
    }

    // ---- cover page ----

    double ArtSize => Math.Round(Math.Min(Root.ActualHeight * 0.46, Root.ActualWidth * 0.4));

    void SizeCover()
    {
        double u = Unit, size = ArtSize;
        CoverBox.Width = CoverBox.Height = size;
        Halo.Margin = new Thickness(-size * 0.45);
        CoverPanel.Margin = new Thickness(0, 46 * u, 0, 0);
        CoverPanel.MaxWidth = Root.ActualWidth * 0.8;
        CoverTitle.FontSize = Math.Max(24, 50 * u);
        CoverArtist.FontSize = Math.Max(15, 28 * u);
        _shownArt = null;
        CoverArt.Source = null;
        ShowArt();
    }

    void ShowArt()
    {
        if (Root.ActualWidth <= 0) return;
        var art = _media.Art;
        if (CoverArt.Source is not null && art == _shownArt) return;
        _shownArt = art;
        if (CoverArt.Source is not null) { OldArt.Source = CoverArt.Source; (_artShare, _artDriven) = (0, _media.Blend is not null); }
        double size = ArtSize, scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        CoverArt.Source = Picture(size, scale * 1.05, dc =>
        {
            var box = new Rect(0, 0, size, size);
            dc.PushClip(new RectangleGeometry(box, size * 0.05, size * 0.05));
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x1B, 0x1A, 0x24)), null, box);
            if (art is not null) dc.DrawRectangle(new ImageBrush(art.Image) { Stretch = Stretch.UniformToFill }, null, box);
            else
            {
                var note = new FormattedText("\uEC4F", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(new FontFamily(WordIcons.FontFamily), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), size * 0.3, new SolidColorBrush(Color.FromArgb(0x50, 255, 255, 255)), 1);
                dc.DrawText(note, new Point((size - note.Width) / 2, (size - note.Height) / 2));
            }
        });
        // The light behind it: an already blurred copy that fades away from the middle.
        Halo.Source = art is null ? null : Picture(256, 1, dc =>
        {
            dc.PushOpacityMask(new RadialGradientBrush([new(Color.FromArgb(255, 0, 0, 0), 0.36), new(Color.FromArgb(130, 0, 0, 0), 0.54), new(Color.FromArgb(52, 0, 0, 0), 0.7), new(Color.FromArgb(14, 0, 0, 0), 0.85), new(Color.FromArgb(0, 0, 0, 0), 1)]));
            dc.DrawRectangle(new ImageBrush(art.Blurred) { Stretch = Stretch.UniformToFill }, null, new Rect(0, 0, 256, 256));
        });
        ShowBackdrop();
        if (IsLoaded) Refresh();
    }

    static RenderTargetBitmap Picture(double size, double scale, Action<DrawingContext> draw)
    {
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen()) draw(dc);
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(size * scale), (int)Math.Ceiling(size * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>With the album art as background, the cover opens into it. Otherwise it shrinks and fades.</summary>
    bool Opens => BackMode == LyricsBackground.AlbumArt && Back.Source is not null && _backOf.Mode == LyricsBackground.AlbumArt;

    /// <summary>A conversation has a black background of its own.</summary>
    LyricsBackground BackMode => ArtOnly ? LyricsBackground.AlbumArt : _settings.Style == LyricsStyle.Chat && _settings.Background is LyricsBackground.AlbumArt or LyricsBackground.BlurredArt ? LyricsBackground.Black : _settings.Background;

    /// <summary>The planets, the pictures of space and the photos.</summary>
    readonly SpaceView _space = new() { Visibility = Visibility.Collapsed };
    internal SpaceView Space => _space;
    bool InSpace => BackMode is LyricsBackground.Space or LyricsBackground.Photo;
    /// <summary>1 while they show, and in between while another background takes over.</summary>
    double _sky;
    bool OnPicture => Back.Source is not null || InSpace;

    /// <summary>How far the change to a new cover and to a new picture behind the words is.</summary>
    double _artShare = 1, _backShare = 1;
    /// <summary>These follow the DJ's transition.</summary>
    bool _artDriven, _backDriven;
    double Go(double share, bool driven, double dt, double time) => driven && share < 1 ? share + Math.Clamp((_media.Blend ?? 1) - share, 0, dt / 0.35) : Math.Min(1, share + dt / time);

    readonly HopView _hop = new();
    internal HopView HopView => _hop;
    readonly NextCard _next = new();
    internal NextCard NextCard => _next;
    bool _cardKept;

    static double Smooth(double x) { x = Math.Clamp(x, 0, 1); return x * x * (3 - 2 * x); }

    /// <summary>Moves the page towards where it should be. Both values keep their place, so turning back halfway never jumps.</summary>
    void AnimateCover(double now, double dt)
    {
        var page = _role switch { ScreenRole.CoverPage => Page.Cover, ScreenRole.AlbumArt => _media.Art is null ? Page.Cover : Page.Lyrics, ScreenRole.Controls => Page.Cover, ScreenRole.Stage or ScreenRole.Wallpaper => Page.Lyrics, _ => PanelOpen ? Page.Lyrics : Flow.Page };
        if (page != _page)
        {
            _page = page;
            if (!IsStage) Side.Visibility = Controls.Visibility = page == Page.Lyrics ? Visibility.Visible : Visibility.Hidden;
            CoverLayer.IsHitTestVisible = page == Page.Cover;
            if (IsKeyboardFocusWithin && !PanelHost.IsKeyboardFocusWithin) Focus();          // so that the space bar never presses a button that has gone
        }
        _dim = _suspended ? DimGoal : _dim < DimGoal ? Math.Min(DimGoal, _dim + dt / DimTime) : Math.Max(DimGoal, _dim - dt / DimTime);
        Dim.Opacity = DimTo * Smooth(_dim);
        bool awake = _media.SteadyPlaying && !_suspended;
        if (_suspended) (_wake, _shift) = (0, Goal);
        _wake = awake ? Math.Min(1, _wake + dt / WakeTime) : Math.Max(0, _wake - dt / WakeTime);
        bool opens = Opens;
        _shift = page == Page.Lyrics ? Math.Min(1, _shift + dt / (opens ? OpenTime : LeaveTime)) : Math.Max(0, _shift - dt / (opens ? FoldTime : ReturnTime));

        double w = Smooth(_wake), s = Smooth(_shift);
        // A slow breath while the music plays. It grows with the waking, so it starts and ends without a step.
        _breath += dt * 1.5;
        double wave = Math.Sin(_breath) * w;
        if (!IsStage) CoverLayer.Visibility = _shift < 1 ? Visibility.Visible : Visibility.Hidden;
        CoverLayer.Opacity = opens ? 1 - Smooth((_shift - 0.72) / 0.2) : 1 - Smooth(_shift / 0.75);
        // First the picture, then the clock, then the words; backwards, the same in reverse.
        LyricsLayer.Opacity = _shift > 0 ? 1 : 0;
        double clock = ArtOnly ? 0 : Smooth((_shift - 0.4) / 0.35);
        ClockPanel.Opacity = CornerClock.Opacity = clock;
        _clockMove.Y = -(1 - clock) * 90 * Unit;
        // On the desktop the words are only there while a song plays.
        Stage.Opacity = Smooth((_shift - 0.72) / 0.28) * (IsWallpaper ? w : 1);
        AnimateBackdrop(now, dt);
        if (_shift < 1)
        {
            double u = Unit;
            double size = 1 + 0.05 * w + 0.007 * wave, y = -6 * wave * u;
            double art = _artShare = Go(_artShare, _artDriven, dt, ArtFade);
            CoverArt.Opacity = Smooth(art);
            if (opens)
            {
                // The cover grows until it lies exactly on the sharp cover of the background, which then takes over.
                double grow = Smooth(_shift / 0.55);
                double middle = CoverBox.TransformToAncestor(Root).Transform(new Point(0, CoverBox.ActualHeight / 2)).Y;
                double full = Backdrop.CoverSide(Root.ActualWidth, Root.ActualHeight) / ArtSize * ((ScaleTransform)_backMove.Children[0]).ScaleX;
                Move(_artMove, size + (full - size) * grow, y + (Root.ActualHeight / 2 + ((TranslateTransform)_backMove.Children[1]).Y - middle - y) * grow);
                Move(_haloMove, (0.94 + 0.10 * w + 0.04 * wave) * (1 + 0.8 * grow), y);
                CoverArt.Opacity *= 1 - Smooth((_shift - 0.52) / 0.2);
                Halo.Opacity = (0.42 + 0.42 * w + 0.12 * wave) * (1 - Smooth(_shift / 0.4));
                CoverPanel.Opacity = 1 - Smooth((_shift - 0.12) / 0.38);
            }
            else
            {
                Move(_artMove, size * (1 - 0.5 * s), y - 90 * s * u);
                Move(_haloMove, (0.94 + 0.10 * w + 0.04 * wave) * (1 - 0.4 * s), y - 90 * s * u);
                Halo.Opacity = 0.42 + 0.42 * w + 0.12 * wave;
                CoverPanel.Opacity = 1 - Smooth(_shift / 0.4);
            }
            if (art >= 1 && OldArt.Source is not null) OldArt.Source = null;
        }

        static void Move(TransformGroup g, double scale, double y)
        {
            var size = (ScaleTransform)g.Children[0];
            size.ScaleX = size.ScaleY = scale;
            ((TranslateTransform)g.Children[1]).Y = y;
        }
    }

    // ---- picture behind the lyrics ----

    async void ShowBackdrop()
    {
        var mode = BackMode;
        bool alone = ArtOnly;
        double w = Root.ActualWidth, h = Root.ActualHeight, scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var art = mode is LyricsBackground.AlbumArt or LyricsBackground.BlurredArt ? _media.Art : null;
        if (w <= 0 || _backOf == (art, mode, alone, w, h)) return;
        var key = _backOf = (art, mode, alone, w, h);
        BitmapSource? picture = null;
        try { if (art is not null) picture = await EmojiArt.Paint(() => Backdrop.Compose(art, mode, w, h, scale, alone)); }
        catch (Exception ex) { Log.Write("Background", ex); }
        if (_backOf != key) return;                      // the next song was quicker
        // Whatever is showing stays underneath while the new picture fades in.
        if (Back.Source is not null) OldBack.Source = Back.Source;
        Back.Source = picture;
        (_backShare, _backDriven) = (0, _media.Blend is not null);
        if (IsLoaded) Refresh();
    }

    Color _specksColor = Colors.White;
    double _specksAt;

    void AnimateBackdrop(double now, double dt)
    {
        bool specks = _shift > 0 && OnPicture && _settings.Particles != ParticleLevel.Off, pulse = _shift > 0 && InSpace && _settings.SpaceMotion == SpaceMotion.BeatPulse;
        Specks.Visibility = specks ? Visibility.Visible : Visibility.Hidden;
        bool ring = _shift > 0 && _settings.Ring && !ArtOnly;
        if ((specks || pulse || ring) && _media.SteadyPlaying && !_suspended) _beat?.Start(); else _beat?.Stop();
        double bass = _beat?.Next(dt) ?? 0;
        AnimateRing(ring, dt, bass);
        BackLayer.Opacity = Opens ? Smooth((_shift - 0.08) / 0.42) : Smooth((_shift - 0.1) / 0.8);
        AnimateOrbit(dt);
        if (_shift == 0) { OldBack.Source = null; (Back.Opacity, _backShare) = (1, 1); return; }
        double p = Smooth(_backShare = Go(_backShare, _backDriven, dt, BackFade));
        Back.Opacity = p;
        OldBack.Opacity = Back.Source is null ? 1 - p : 1;
        if (p >= 1 && OldBack.Source is not null) OldBack.Source = null;
        _sky = InSpace ? Math.Min(1, _sky + dt / 0.9) : Math.Max(0, _sky - dt / 0.9);
        if (_sky == 0 && !InSpace) _space.Clear();
        else
        {
            _space.Opacity = Smooth(_sky);
            if (InSpace) { var place = Region().Where; _space.Update(_settings, Root.ActualWidth, Root.ActualHeight, VisualTreeHelper.GetDpi(this).DpiScaleX, _colors.Current, dt, bass, new Rect(place.X + _slide.X, place.Y + _slide.Y, place.Width, place.Height), _calm, _media.Blend); }
        }
        if (!OnPicture || _calm) return;
        if (specks)
        {
            Specks.Opacity = InSpace ? Math.Max(p, _sky) : OldBack.Source is null || _shift < 1 ? p : 1;
            _specks.Update(Root.ActualWidth, Root.ActualHeight, _settings.Particles, _specksColor, dt, bass);
            if (!_colors.Active || now - _specksAt > 0.12) (_specksColor, _specksAt) = (Palette.ForText(_colors.Current.A), now);
        }
        // A very slow zoom and drift; it never shows an edge because the picture is always a little too large.
        _drift += dt;
        var size = (ScaleTransform)_backMove.Children[0];
        var move = (TranslateTransform)_backMove.Children[1];
        size.ScaleX = size.ScaleY = 1.05 + 0.025 * Math.Sin(_drift * 0.09);
        move.X = Root.ActualWidth * 0.010 * Math.Sin(_drift * 0.061);
        move.Y = Root.ActualHeight * 0.010 * Math.Sin(_drift * 0.047 + 1);
    }

    // ---- the round visualizer ----

    readonly SoundRing _ring = new();
    readonly Spectrum _notes;
    internal SoundRing Ring => _ring;
    /// <summary>How far it has faded in.</summary>
    double _ringOn;
    BitmapSource? _ringArt;

    void AnimateRing(bool on, double dt, double bass)
    {
        _ringOn = on ? Math.Min(1, _ringOn + dt / 0.5) : Math.Max(0, _ringOn - dt / 0.35);
        RingLayer.Visibility = _ringOn > 0 && _shift > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (RingLayer.Visibility != Visibility.Visible) return;
        RingLayer.Opacity = Smooth(_ringOn) * Smooth((_shift - 0.45) / 0.45);
        var words = Region().Where;
        words.Offset(_slide.X, _slide.Y);
        var levels = _notes.Next(_settings.RingBars / 2, dt);
        if (_calm)
        {
            // The bars sink, and then the disc stands still.
            if ((_calmFor += dt) > 1.2) return;
            levels = [.. levels.Select(l => l * Math.Max(0, 1 - _calmFor))];
            bass = 0;
        }
        _ring.Update(_settings, Root.ActualWidth, Root.ActualHeight, RingHome, _colors.Current, _media.Blend is < 0.5 ? _ringArt : _ringArt = _media.Art?.Image, levels, bass, dt, words);
    }

    /// <summary>Where it is until the user moves it: behind the words, or beside them when they are on one side.</summary>
    Point RingHome => StyleSpot(_settings.Style) is { X: < 0.5 } ? new Point(0.755, 0.56) : new Point(0.5, 0.57);

    /// <summary>For the preview, as shares of the screen; null while it is off.</summary>
    internal Rect? RingPlace
    {
        get
        {
            if (!_settings.Ring || Root.ActualWidth <= 0) return null;
            var r = SoundRing.Where(_settings, Root.ActualWidth, Root.ActualHeight, RingHome);
            return new Rect(r.X / Root.ActualWidth, r.Y / Root.ActualHeight, r.Width / Root.ActualWidth, r.Height / Root.ActualHeight);
        }
    }

    // ---- the songs in the corner ----

    readonly OrbitList _orbit = new();
    internal OrbitList Orbit => _orbit;
    double _orbitOn;
    /// <summary>Null in windows that have no list.</summary>
    public SongList? Songs { get => _songs; init { _songs = value; if (value is not null) { value.Changed += OnSongs; value.Picking += Flow.Chosen; _orbit.Clicked += OnOrbitSong; _orbit.Browsing += on => value.Whole = on; Closed += (_, _) => { value.Changed -= OnSongs; value.Picking -= Flow.Chosen; _orbit.Rest(); }; } } }
    readonly SongList? _songs;
    bool HasOrbit => _settings.Orbit && _songs is not null && !ArtOnly;

    void OnSongs()
    {
        if (!HasOrbit || Root.ActualWidth <= 0) return;
        _orbit.Set(_songs!.Items, _songs.Current, _songs.Ahead, Unit);
        if (IsLoaded) Refresh();
    }

    /// <summary>A click on a song in the corner plays it.</summary>
    async void OnOrbitSong(SongItem song)
    {
        if (IsWallpaper || _songs is not { } songs) return;
        // The lyrics screen never takes the keyboard, so the window goes where the controls are.
        var near = IsStage ? null : this;
        if (!songs.Spotify.CanPlay && !(songs.FromDj?.Invoke() is not null && song.Uri is not null)) { SongPicker.Open(songs, _media, near); return; }
        try { if (await songs.PlayAsync(song.Title, song.Artist, song.Uri, song.Uri is not null, song.Cover) is { } problem && IsVisible) SongPicker.Open(songs, _media, near, problem); }
        catch (Exception ex) { Log.Write("Choosing a song", ex); }
    }
    /// <summary>The songs in the corner turn like a wheel, wherever the mouse is on the lyrics.</summary>
    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        base.OnPreviewMouseWheel(e);
        if (e.Handled || PanelHost.IsMouseOver || Side.IsMouseOver || Turner is not { } wheel) return;
        e.Handled = true;
        wheel.TurnSongs(-e.Delta / 120.0);
    }
    bool CanTurn => HasOrbit && !IsWallpaper && _page == Page.Lyrics;
    /// <summary>The window with the songs that this one turns: with two screens they are on the other one.</summary>
    LyricsWindow? Turner => (_role == ScreenRole.Controls ? FindStage?.Invoke() : this) is { CanTurn: true } w ? w : null;
    internal void TurnSongs(double by)
    {
        Wake();
        _orbit.Turn(by);
        Refresh();
    }
    void OnSongList(object s, RoutedEventArgs e) { if (_songs is not null) SongPicker.Open(_songs, _media, this); }

    /// <summary>Makes room for the browser while the user logs in there.</summary>
    internal bool Aside { set { if (_role != ScreenRole.Controls && !IsStage) Topmost = !value; } }

    void AnimateOrbit(double dt)
    {
        bool on = HasOrbit;
        if (on && _orbitOn == 0) _orbit.Set(_songs!.Items, _songs.Current, _songs.Ahead, Unit);
        _orbitOn = on ? Math.Min(1, _orbitOn + dt / 0.5) : Math.Max(0, _orbitOn - dt / 0.35);
        OrbitLayer.Visibility = _orbitOn > 0 && _shift > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (OrbitLayer.Visibility != Visibility.Visible) return;
        OrbitLayer.Opacity = Smooth(_orbitOn) * Smooth((_shift - 0.5) / 0.4);
        _orbit.Update(Root.ActualHeight, Palette.ForText(_colors.Current.A));
        _orbit.Label(1);
    }

    // ---- stage ----

    void Update()
    {
        if (Root.ActualWidth <= 0) return;
        double seen = MediaSource.Now();
        // Slow frames still count in full, so the page turns in the same time on a busy PC; only a real freeze is cut short.
        AnimateCover(seen, Math.Clamp(seen - _last, 0, 0.3));
        // Where the buttons are in two-screen mode, they stay in sight.
        _hop.Update(_role == ScreenRole.Controls ? null : _media.Hop, _colors.Current, Unit, Math.Clamp(seen - _last, 0, 0.1));
        _last = seen;
        if (_shift == 0 || ArtOnly)
        {
            _stage.Clear();
            return;
        }

        if (_cardKept != _media.KeepsCard) { _cardKept = !_cardKept; _stage.Reset(); }
        _next.Update(_cardKept ? _media.Next_ : null, Unit, ClockAt == ClockPlace.TopRight, Math.Clamp(seen - _cardAt, 0, 0.3));
        _cardAt = seen;
        _stage.Gently = _media.OwnPlayer;
        _stage.OnPicture = OnPicture;
        _stage.Update(_media.Position - _settings.OffsetFor(_media.Track), _media.Track, _settings.Style, _colors, _page == Page.Lyrics, _rendering);
    }

    double _cardAt;

    /// <summary>The lyrics stay clear of the clock and the buttons.</summary>
    StageLayout Layout()
    {
        double w = Root.ActualWidth, h = Root.ActualHeight, u = Unit;
        ClockPanel.UpdateLayout();
        double clock = Math.Max(ClockPanel.ActualWidth, 480 * u) + 60 * u, bar = Controls.ActualWidth + 50 * u, corner = 124 * u, bottom = ClockAt == ClockPlace.Large ? 62 * u + ClockPanel.ActualHeight + 10 * u : ClockAbove ? corner : 44 * u, side = IsStage ? 48 * u : Side.Margin.Left + Side.ActualWidth + 12;
        // The buttons on the left move up to make room for the songs in the corner.
        double lift = HasOrbit ? Math.Clamp((h + Side.ActualHeight) / 2 - (h - (OrbitList.Reach + 34) * u), 0, Math.Max(0, (h - Side.ActualHeight) / 2 - (ClockAt == ClockPlace.TopLeft ? corner : 16))) : 0;
        if (Math.Abs(Side.Margin.Bottom - lift * 2) > 0.5) Side.Margin = new Thickness(Side.Margin.Left, 0, 0, lift * 2);
        double aside = PlaceControls();
        Rect[] taken = IsStage ? [new((w - clock) / 2, 0, clock, bottom)] :
        [
            new((w - clock) / 2, 0, clock, bottom),
            new(0, (h - Side.ActualHeight) / 2 - lift, side - 12, Side.ActualHeight),
            new((w - bar) / 2 + aside, h - Controls.ActualHeight - Controls.Margin.Bottom - 16 * u, bar, h),
        ];
        double below = ClockBelow ? corner : 40 * u;
        if (_media.KeepsCard)
        {
            // Room for "Up next", so that the words never lie under it
            double wide = (NextCard.Wide + 56) * u;
            taken = [.. taken, new Rect(ClockAt == ClockPlace.TopRight ? 0 : w - wide, 0, wide, corner)];
            bottom = Math.Max(bottom, corner);
        }
        if (HasOrbit)
        {
            // The songs take a quarter of a circle. On a wide screen the words keep to its right, on a tall one above it.
            double reach = OrbitList.Reach * u;
            taken = [.. taken, new Rect(0, h - reach, reach * 0.94, reach)];
            if (w > h * 1.2) side = Math.Max(side, reach * 0.74); else below = Math.Max(below, reach * 0.86);
        }
        _free = new Rect(side, bottom, Math.Max(100, w - side * 2), Math.Max(100, h - bottom - below));
        var (where, moved) = Region();
        _laid = where;
        return new StageLayout(w, h, u, moved ? where : _free, moved ? where.Y + where.Height / 2 : Middle, taken, TextFace.Find(_settings.Font), _settings.TextSize, moved);
    }

    /// <summary>The buttons at the bottom keep clear of the songs in the corner and of the Edit panel. Returns how far they are from the middle.</summary>
    double PlaceControls()
    {
        double w = Root.ActualWidth, wide = Controls.ActualWidth;
        double left = HasOrbit && !IsStage && !PanelOpen ? Math.Clamp(2 * (OrbitList.Reach * Unit + 8) - (w - wide), 0, Math.Max(0, w - wide - 32)) : 0;
        var margin = new Thickness(left, 0, PanelOpen ? PanelHost.Width : 0, 56);
        if (Controls.Margin != margin) Controls.Margin = margin;
        return left / 2;
    }

    Rect _free = new(0, 0, 100, 100);
    /// <summary>The height at which lyrics are centred: a little below the middle, or higher when the free space ends early.</summary>
    double Middle => Math.Min(Root.ActualHeight * 0.57, _free.Y + _free.Height * 0.56);

    /// <summary>Where the lyrics go: where the style puts them, or around the place the user chose.</summary>
    (Rect Where, bool Moved) Region()
    {
        double w = Root.ActualWidth, h = Root.ActualHeight;
        var style = StyleSpot(_settings.Style);
        if (_settings.LyricsX is null && _settings.LyricsY is null && style is null)
        {
            double half = Math.Min(Middle - _free.Y, _free.Bottom - Middle);
            return (new Rect(_free.X, Middle - half, _free.Width, half * 2), false);
        }
        var (wide, high) = _settings.Style switch { LyricsStyle.Focus => (0.40, 0.24), LyricsStyle.Poster => (w > h ? 0.46 : 0.90, 0.54), _ => (0.54, 0.54) };
        return (StageLayout.Around(_free, w * (_settings.LyricsX ?? style?.X ?? 0.5), h * (_settings.LyricsY ?? style?.Y ?? 0.57), w * wide, h * high), true);
    }

    /// <summary>The place of a style that is not in the middle.</summary>
    Point? StyleSpot(LyricsStyle style) => style == LyricsStyle.Poster ? new Point(Root.ActualWidth > Root.ActualHeight ? HasOrbit ? 0.36 : 0.29 : 0.5, HasOrbit ? 0.50 : 0.58) : null;

    // ---- edit panel ----

    EditPanel? _panel;
    internal EditPanel? Panel => _panel;
    /// <summary>Set by whoever owns the undo history.</summary>
    public LookHistory? History { get; init; }
    /// <summary>The window that shows the lyrics while this one shows the controls.</summary>
    internal Func<LyricsWindow?>? FindStage { get; init; }
    bool PanelOpen => _panel is not null;
    readonly TranslateTransform _panelMove = new(), _coverMove = new();

    internal void OpenPanel()
    {
        if (_panel is not null || _role is not (ScreenRole.Lyrics or ScreenRole.Controls)) return;
        _panel = new EditPanel(_settings, _media, History, () => _role == ScreenRole.Controls ? FindStage?.Invoke() : this, _songs);
        _panel.CloseAsked += () => ClosePanel();
        PanelHost.Child = _panel;
        PanelHost.Visibility = Visibility.Visible;
        PlaceControls();
        SlidePanel(true);
        Refresh();
    }

    internal void ClosePanel(bool slowly = true)
    {
        if (_panel is null) return;
        _panel.Stop();
        _panel = null;
        if (!slowly) return;
        PlaceControls();
        if (PanelHost.IsKeyboardFocusWithin) Focus();
        SlidePanel(false);
        Refresh();
        Wake();
    }

    void SlidePanel(bool open)
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var time = TimeSpan.FromSeconds(open ? 0.28 : 0.2);
        double width = PanelHost.Width;
        if (open) _panelMove.X = width;
        var move = new DoubleAnimation(open ? 0 : width, time) { EasingFunction = ease };
        if (!open) move.Completed += (_, _) => { if (_panel is null) { PanelHost.Child = null; PanelHost.Visibility = Visibility.Collapsed; } };
        _panelMove.BeginAnimation(TranslateTransform.XProperty, move);
        // The cover makes room.
        bool beside = open && _role == ScreenRole.Controls;
        CoverPanel.MaxWidth = (Root.ActualWidth - (beside ? width : 0)) * 0.8;
        _coverMove.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(beside ? -width / 2 : 0, time) { EasingFunction = ease });
    }

    /// <summary>For the preview: the place of the lyrics as shares of the screen.</summary>
    internal Rect LyricsPlace
    {
        get { var r = Region().Where; double w = Math.Max(1, Root.ActualWidth), h = Math.Max(1, Root.ActualHeight); return new Rect(r.X / w, r.Y / h, r.Width / w, r.Height / h); }
    }
    internal Grid Live => Show_;

    // ---- two screens ----

    string? _hint;

    void ShowTwo()
    {
        bool offer = _role == ScreenRole.Lyrics && !_settings.TwoScreens && (Display.All().Count > 1 || Display.Duplicated);
        CoverTwo.Visibility = offer ? Visibility.Visible : Visibility.Collapsed;
        // Two screens were set up, but there is only one now: say what is missing if that is Windows' "Duplicate".
        _hint = _role == ScreenRole.Lyrics && _settings.TwoScreens && Display.Duplicated ? Screens.TwoProblem() : null;
        CoverHint.Text = _hint ?? "";
        CoverHint.Visibility = _hint is null ? Visibility.Collapsed : Visibility.Visible;
    }

    void OnTwo(object s, RoutedEventArgs e) => Screens.SetTwo(_settings, true);
    void OnSwap(object s, RoutedEventArgs e) => Screens.Swap(_settings);
    void OnEdit(object s, RoutedEventArgs e) { if (_panel is null) OpenPanel(); else ClosePanel(); }

    // ---- controls ----

    void ShowOffset()
    {
        double o = _settings.OffsetFor(_media.Track);
        OffsetText.Text = o.ToString("+0.0;\u22120.0;0.0", CultureInfo.CurrentCulture) + " s";
        if (!_rendering) Update();
    }

    void ShowVolume()
    {
        var v = _media.Volume;
        _volumeLoading = true;
        VolumeSlider.IsEnabled = v.Level is not null;
        // While it is being dragged, the slider is ahead of what was last read.
        if (Mouse.Captured is null && v.Level is { } level) VolumeSlider.Value = level * 100;
        VolumeSlider.ToolTip = v.OnlyApp ? "Volume of the music app" : "System volume";
        VolumeIcon.Text = v.Level is 0 ? "\uE74F" : v.Level < 0.34 ? "\uE993" : v.Level < 0.67 ? "\uE994" : "\uE767";
        _volumeLoading = false;
    }

    void Nudge(double by)
    {
        _settings.SetOffset(_media.Track, _settings.OffsetFor(_media.Track) + by);
        Wake();
    }

    void Wake()
    {
        Cursor = Cursors.Arrow;
        _orbit.IsHitTestVisible = !IsWallpaper;
        if (IsStage) { _idle.Stop(); _idle.Start(); return; }
        Controls.IsHitTestVisible = Side.IsHitTestVisible = true;
        if (_page == Page.Lyrics) _media.Volume.Refresh();
        foreach (var e in new FrameworkElement[] { Controls, Side, CoverCorner }) e.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromSeconds(0.15)));
        _idle.Stop();
        _idle.Start();
    }

    void GoIdle()
    {
        if (IsStage) { _idle.Stop(); Cursor = Cursors.None; _orbit.IsHitTestVisible = false; return; }
        if (Mouse.Captured is not null || PanelOpen || CoverPanel.IsMouseOver || CoverCorner.IsMouseOver) return;
        _idle.Stop();
        Cursor = Cursors.None;
        Controls.IsHitTestVisible = Side.IsHitTestVisible = _orbit.IsHitTestVisible = false;
        foreach (var e in new FrameworkElement[] { Controls, Side, CoverCorner }) e.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromSeconds(0.5)));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var p = e.GetPosition(this);       // WPF also reports "moves" when only the content changed
        if (p == _lastMouse) return;
        bool first = double.IsNaN(_lastMouse.X);
        _lastMouse = p;
        if (!first) Wake();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        // Keys that are meant for a slider or a text box in the panel
        if (PanelHost.IsKeyboardFocusWithin && e.Key != Key.Escape) { base.OnPreviewKeyDown(e); return; }
        switch (e.Key)
        {
            case Key.Escape when PanelOpen: ClosePanel(); break;
            case Key.Escape: Close(); break;
            case Key.Left when _page == Page.Lyrics: Nudge(-0.1); break;
            case Key.Right when _page == Page.Lyrics: Nudge(0.1); break;
            case Key.Up or Key.Down when !Side.IsKeyboardFocusWithin && Turner is { } wheel: wheel.TurnSongs(e.Key == Key.Down ? 1 : -1); break;
            case Key.Enter when !Controls.IsKeyboardFocusWithin && !Side.IsKeyboardFocusWithin && !CoverLayer.IsKeyboardFocusWithin && Turner is { _orbit.Browsed: true } turned: turned._orbit.Choose(); break;
            case Key.Space when !Controls.IsKeyboardFocusWithin && !Side.IsKeyboardFocusWithin && !CoverLayer.IsKeyboardFocusWithin: _media.PlayPause(); break;
            default:
                if (e.Key == Key.Tab) Wake();
                base.OnPreviewKeyDown(e);
                return;
        }
        e.Handled = true;
    }

    void OnPrevious(object s, RoutedEventArgs e) { Flow.Chosen(); if (_songs is null) _media.Previous(); else _songs.Skip(false); }
    void OnPlayPause(object s, RoutedEventArgs e) => _media.PlayPause();
    void OnNext(object s, RoutedEventArgs e) { Flow.Chosen(); if (_songs is null) _media.Next(); else _songs.Skip(true); }
    void OnBack15(object s, RoutedEventArgs e) => _media.SeekBy(-15);
    void OnForward15(object s, RoutedEventArgs e) => _media.SeekBy(15);
    void OnSooner(object s, RoutedEventArgs e) => Nudge(-0.1);
    void OnLater(object s, RoutedEventArgs e) => Nudge(0.1);
    void OnLyrics(object s, RoutedEventArgs e) => AskLyrics();
    void OnCover(object s, RoutedEventArgs e) => AskCover();
    void OnSettings(object s, RoutedEventArgs e) => _openSettings();
    void OnExit(object s, RoutedEventArgs e) => Close();
}
