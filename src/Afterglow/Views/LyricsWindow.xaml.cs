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
    (LyricsStyle, string, double) _look;
    /// <summary>0 is asleep or cover, 1 is awake or lyrics.</summary>
    double _wake, _shift, _breath, _last, _artSince = double.NegativeInfinity, _backSince = double.NegativeInfinity, _drift;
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
            CoverLyrics.Visibility = value == ScreenRole.Lyrics ? Visibility.Visible : Visibility.Collapsed;
            foreach (var e in new UIElement[] { SoonerButton, LaterButton, OffsetText, CoverButton }) e.Visibility = value == ScreenRole.Lyrics ? Visibility.Visible : Visibility.Collapsed;
            _stage.Reset();
            ShowBackdrop();
            if (IsLoaded) Refresh();
        }
    }
    bool ArtOnly => _role == ScreenRole.AlbumArt;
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
        (_media, _settings, _colors, _openSettings) = (media, settings, colors, openSettings);
        if (Quiet) { ShowActivated = ShowInTaskbar = false; SourceInitialized += (_, _) => Native.AddExStyle(this, true); }
        CoverArt.RenderTransform = OldArt.RenderTransform = _artMove = new TransformGroup { Children = { new ScaleTransform(), new TranslateTransform() } };
        Halo.RenderTransform = _haloMove = new TransformGroup { Children = { new ScaleTransform(), new TranslateTransform() } };
        Back.RenderTransform = OldBack.RenderTransform = _backMove = new TransformGroup { Children = { new ScaleTransform(), new TranslateTransform() } };
        ClockPanel.RenderTransform = _clockMove;
        media.Volume.Changed += ShowVolume;
        VolumeSlider.ValueChanged += (_, a) => { if (!_volumeLoading) _media.Volume.Set(a.NewValue / 100); };
        Flow.SetPlaying(media.SteadyPlaying);
        Flow.CoverSeconds = settings.CoverSeconds;
        _look = Look;
        _stage = new LyricsStage { Layout_ = Layout };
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
            HwndSource.FromHwnd(Native.Handle(this))!.AddHook(Hook);
        };
        Loaded += (_, _) => { Place(); ShowClock(); if (media.Track is null) _noSong.Start(); else ShowSong(); ShowArt(); OnState(); ShowOffset(); ShowVolume(); Wake(); if (ShowActivated) { Activate(); Focus(); } };
        Closed += (_, _) => Cleanup();
    }

    void Cleanup()
    {
        Flow.Changed -= Refresh;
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

    void Place()
    {
        if (_display is { } d && Native.Handle(this) != 0) Native.PlaceTopmost(this, d.X, d.Y, d.Width, d.Height);
    }

    public void DisplaysChanged(Display display) { _display = display; Place(); }

    nint Hook(nint hwnd, int msg, nint w, nint l, ref bool handled)
    {
        // Keep covering exactly one monitor when Windows suggests a size for a new scale.
        if (msg == Native.WM_DPICHANGED) Dispatcher.BeginInvoke(Place, DispatcherPriority.Loaded);
        return 0;
    }

    public bool Suspended { set { _suspended = value; OnState(); } }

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
            _look = Look;
            _stage.Reset();
            Refresh();
        }
        ShowBackdrop();
    }

    /// <summary>The settings that change how the lyrics are laid out.</summary>
    (LyricsStyle, string, double) Look => (_settings.Style, _settings.Font, _settings.TextSize);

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
    bool Moving => !_suspended && (_media.SteadyPlaying || _wake != 0 || _shift != Goal || MediaSource.Now() - _artSince < ArtFade || (_shift > 0 && OldBack.Source is not null) || _colors.Active || (_shift > 0 && _stage.Leaving));
    double Goal => _page == Page.Lyrics ? 1 : 0;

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
        _stage.Reset();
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
        TimeText.Text = now.ToString(CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern.Replace("tt", "").Trim(), CultureInfo.CurrentCulture);
        _clock.Interval = TimeSpan.FromMilliseconds(60_000 - now.Second * 1000 - now.Millisecond + 20);
        _clock.Start();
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
        if (CoverArt.Source is not null) { OldArt.Source = CoverArt.Source; _artSince = MediaSource.Now(); }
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
    LyricsBackground BackMode => ArtOnly ? LyricsBackground.AlbumArt : _settings.Style == LyricsStyle.Chat ? LyricsBackground.Black : _settings.Background;

    static double Smooth(double x) { x = Math.Clamp(x, 0, 1); return x * x * (3 - 2 * x); }

    /// <summary>Moves the page towards where it should be. Both values keep their place, so turning back halfway never jumps.</summary>
    void AnimateCover(double now, double dt)
    {
        var page = _role switch { ScreenRole.CoverPage => Page.Cover, ScreenRole.AlbumArt => _media.Art is null ? Page.Cover : Page.Lyrics, _ => Flow.Page };
        if (page != _page)
        {
            _page = page;
            Side.Visibility = Controls.Visibility = page == Page.Lyrics ? Visibility.Visible : Visibility.Hidden;
            CoverLayer.IsHitTestVisible = page == Page.Cover;
            if (IsKeyboardFocusWithin) Focus();          // so that the space bar never presses a button that has gone
        }
        bool awake = _media.SteadyPlaying && !_suspended;
        if (_suspended) (_wake, _shift) = (0, Goal);
        _wake = awake ? Math.Min(1, _wake + dt / WakeTime) : Math.Max(0, _wake - dt / WakeTime);
        bool opens = Opens;
        _shift = page == Page.Lyrics ? Math.Min(1, _shift + dt / (opens ? OpenTime : LeaveTime)) : Math.Max(0, _shift - dt / (opens ? FoldTime : ReturnTime));

        double w = Smooth(_wake), s = Smooth(_shift);
        // A slow breath while the music plays. It grows with the waking, so it starts and ends without a step.
        _breath += dt * 1.5;
        double wave = Math.Sin(_breath) * w;
        CoverLayer.Visibility = _shift < 1 ? Visibility.Visible : Visibility.Hidden;
        CoverLayer.Opacity = opens ? 1 - Smooth((_shift - 0.72) / 0.2) : 1 - Smooth(_shift / 0.75);
        // First the picture, then the clock, then the words; backwards, the same in reverse.
        LyricsLayer.Opacity = _shift > 0 ? 1 : 0;
        double clock = ArtOnly ? 0 : Smooth((_shift - 0.4) / 0.35);
        ClockPanel.Opacity = clock;
        _clockMove.Y = -(1 - clock) * 90 * Unit;
        Stage.Opacity = Smooth((_shift - 0.72) / 0.28);
        AnimateBackdrop(now, dt);
        if (_shift < 1)
        {
            double u = Unit;
            double size = 1 + 0.05 * w + 0.007 * wave, y = -6 * wave * u;
            double art = Math.Clamp((now - _artSince) / ArtFade, 0, 1);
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
        var art = mode == LyricsBackground.Black ? null : _media.Art;
        if (w <= 0 || _backOf == (art, mode, alone, w, h)) return;
        var key = _backOf = (art, mode, alone, w, h);
        BitmapSource? picture = null;
        try { if (art is not null) picture = await EmojiArt.Paint(() => Backdrop.Compose(art, mode, w, h, scale, alone)); }
        catch (Exception ex) { Log.Write("Background", ex); }
        if (_backOf != key) return;                      // the next song was quicker
        // Whatever is showing stays underneath while the new picture fades in.
        if (Back.Source is not null) OldBack.Source = Back.Source;
        Back.Source = picture;
        _backSince = MediaSource.Now();
        if (IsLoaded) Refresh();
    }

    Color _specksColor = Colors.White;
    double _specksAt;

    void AnimateBackdrop(double now, double dt)
    {
        bool specks = _shift > 0 && Back.Source is not null && _settings.Particles != ParticleLevel.Off;
        Specks.Visibility = specks ? Visibility.Visible : Visibility.Hidden;
        if (specks && _media.SteadyPlaying && !_suspended) _beat?.Start(); else _beat?.Stop();
        BackLayer.Opacity = Opens ? Smooth((_shift - 0.08) / 0.42) : Smooth((_shift - 0.1) / 0.8);
        if (_shift == 0) { OldBack.Source = null; Back.Opacity = 1; return; }
        double p = Smooth((now - _backSince) / BackFade);
        Back.Opacity = p;
        OldBack.Opacity = Back.Source is null ? 1 - p : 1;
        if (p >= 1 && OldBack.Source is not null) OldBack.Source = null;
        if (Back.Source is null) return;
        if (specks)
        {
            Specks.Opacity = OldBack.Source is null || _shift < 1 ? p : 1;
            _specks.Update(Root.ActualWidth, Root.ActualHeight, _settings.Particles, _specksColor, dt, _beat?.Next(dt) ?? 0);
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

    // ---- stage ----

    void Update()
    {
        if (Root.ActualWidth <= 0) return;
        double seen = MediaSource.Now();
        // Slow frames still count in full, so the page turns in the same time on a busy PC; only a real freeze is cut short.
        AnimateCover(seen, Math.Clamp(seen - _last, 0, 0.3));
        _last = seen;
        if (_shift == 0 || ArtOnly)
        {
            _stage.Clear();
            return;
        }

        _stage.OnPicture = Back.Source is not null;
        _stage.Update(_media.Position - _settings.OffsetFor(_media.Track), _media.Track, _settings.Style, _colors, _page == Page.Lyrics, _rendering);
    }

    /// <summary>The lyrics stay clear of the clock and the buttons.</summary>
    StageLayout Layout()
    {
        double w = Root.ActualWidth, h = Root.ActualHeight, u = Unit;
        ClockPanel.UpdateLayout();
        double clock = Math.Max(ClockPanel.ActualWidth, 480 * u) + 60 * u, bar = Controls.ActualWidth + 50 * u, bottom = 62 * u + ClockPanel.ActualHeight + 10 * u, side = Side.Margin.Left + Side.ActualWidth + 12;
        Rect[] taken =
        [
            new((w - clock) / 2, 0, clock, bottom),
            new(0, (h - Side.ActualHeight) / 2, side - 12, Side.ActualHeight),
            new((w - bar) / 2, h - Controls.ActualHeight - Controls.Margin.Bottom - 16 * u, bar, h),
        ];
        return new StageLayout(w, h, u, new Rect(side, bottom, Math.Max(100, w - side * 2), Math.Max(100, h - bottom - 40 * u)), h * 0.57, taken, TextFace.Find(_settings.Font), _settings.TextSize);
    }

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
        Controls.IsHitTestVisible = Side.IsHitTestVisible = true;
        if (_page == Page.Lyrics) _media.Volume.Refresh();
        foreach (var e in new FrameworkElement[] { Controls, Side, CoverCorner }) e.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromSeconds(0.15)));
        _idle.Stop();
        _idle.Start();
    }

    void GoIdle()
    {
        if (Mouse.Captured is not null || CoverPanel.IsMouseOver || CoverCorner.IsMouseOver) return;
        _idle.Stop();
        Cursor = Cursors.None;
        Controls.IsHitTestVisible = Side.IsHitTestVisible = false;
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
        switch (e.Key)
        {
            case Key.Escape: Close(); break;
            case Key.Left when _page == Page.Lyrics: Nudge(-0.1); break;
            case Key.Right when _page == Page.Lyrics: Nudge(0.1); break;
            case Key.Space when !Controls.IsKeyboardFocusWithin && !Side.IsKeyboardFocusWithin && !CoverLayer.IsKeyboardFocusWithin: _media.PlayPause(); break;
            default:
                if (e.Key == Key.Tab) Wake();
                base.OnPreviewKeyDown(e);
                return;
        }
        e.Handled = true;
    }

    void OnPrevious(object s, RoutedEventArgs e) => _media.Previous();
    void OnPlayPause(object s, RoutedEventArgs e) => _media.PlayPause();
    void OnNext(object s, RoutedEventArgs e) => _media.Next();
    void OnBack15(object s, RoutedEventArgs e) => _media.SeekBy(-15);
    void OnForward15(object s, RoutedEventArgs e) => _media.SeekBy(15);
    void OnSooner(object s, RoutedEventArgs e) => Nudge(-0.1);
    void OnLater(object s, RoutedEventArgs e) => Nudge(0.1);
    void OnLyrics(object s, RoutedEventArgs e) => AskLyrics();
    void OnCover(object s, RoutedEventArgs e) => AskCover();
    void OnSettings(object s, RoutedEventArgs e) => _openSettings();
    void OnExit(object s, RoutedEventArgs e) => Close();
}
