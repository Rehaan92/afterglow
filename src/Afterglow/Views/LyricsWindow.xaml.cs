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
    /// <summary>Words start moving slightly early so they have arrived when they are sung.</summary>
    internal const double Lead = 0.10;
    const double EnterTime = 0.42, ExitTime = 0.28, IdleSeconds = 3;
    /// <summary>Gaps longer than this show the song title (intro) or a resting note.</summary>
    const double LongGap = 4;
    /// <summary>Seconds for the cover to wake up, to turn into the lyrics, and to come back.</summary>
    const double WakeTime = 0.9, LeaveTime = 1.0, ReturnTime = 0.75, OpenTime = 1.5, FoldTime = 1.05, ArtFade = 0.6, BackFade = 1.2;

    readonly MediaSource _media;
    readonly Settings _settings;
    readonly ColorFade _colors;
    readonly Action _openSettings;
    readonly DispatcherTimer _noSong = new() { Interval = TimeSpan.FromSeconds(0.5) };
    readonly TransformGroup _artMove, _haloMove, _backMove;
    readonly DispatcherTimer _clock = new(DispatcherPriority.Background), _idle = new(DispatcherPriority.Background);
    readonly List<WordVisual> _words = [];
    readonly List<WordVisual> _card = [];
    Canvas? _current, _leaving;
    double _leaveStart, _sceneStart, _colorTime;
    Color _color;
    Scene _scene;
    LyricsTimeline? _lyrics;
    StarPlan? _plan;
    StarField? _field;
    LyricsStyle _style;
    /// <summary>0 is asleep or cover, 1 is awake or lyrics.</summary>
    double _wake, _shift, _breath, _last, _artSince = double.NegativeInfinity, _backSince = double.NegativeInfinity, _drift;
    /// <summary>What the picture behind the lyrics was made from.</summary>
    (Artwork? Art, LyricsBackground Mode, double Width, double Height) _backOf;
    bool _volumeLoading;
    readonly TranslateTransform _clockMove = new();
    Page _page;
    string? _songKey;
    Artwork? _shownArt;
    bool _rendering, _suspended;
    Point _lastMouse = new(double.NaN, 0);
    Display? _display;

    /// <summary>What is on the stage: nothing, a phrase (Index), a sky of stars (first word), the title card or the resting note.</summary>
    readonly record struct Scene(char Kind, int Index);
    static readonly Scene Empty = new(' ', 0), Title_ = new('T', 0), Rest = new('R', 0);

    public CoverFlow Flow { get; } = new(MediaSource.Now);
    /// <summary>What is on screen, or on its way there.</summary>
    public Page Page => _page;
    /// <summary>How far the cover has turned into the lyrics, 0 to 1.</summary>
    internal double Shift => _shift;
    internal bool Drawing => _rendering;
    internal double? PhraseStart => _scene.Kind == 'P' ? _lyrics!.Phrases[_scene.Index].Start : null;
    internal StarField? Stars => _field;
    internal void Redraw(bool wake = false) { if (wake) Wake(); Update(); }
    internal string SongText => CoverTitle.Text;
    /// <summary>Set by the checks, so that a test never takes the keyboard away from whoever is using the PC.</summary>
    internal static bool Quiet;

    public LyricsWindow(MediaSource media, Settings settings, ColorFade colors, Action openSettings)
    {
        InitializeComponent();
        (_media, _settings, _colors, _openSettings) = (media, settings, colors, openSettings);
        if (Quiet) ShowActivated = ShowInTaskbar = false;
        CoverArt.RenderTransform = OldArt.RenderTransform = _artMove = new TransformGroup { Children = { new ScaleTransform(), new TranslateTransform() } };
        Halo.RenderTransform = _haloMove = new TransformGroup { Children = { new ScaleTransform(), new TranslateTransform() } };
        Back.RenderTransform = OldBack.RenderTransform = _backMove = new TransformGroup { Children = { new ScaleTransform(), new TranslateTransform() } };
        ClockPanel.RenderTransform = _clockMove;
        media.Volume.Changed += ShowVolume;
        VolumeSlider.ValueChanged += (_, a) => { if (!_volumeLoading) _media.Volume.Set(a.NewValue / 100); };
        Flow.SetPlaying(media.SteadyPlaying);
        Flow.CoverSeconds = settings.CoverSeconds;
        _style = settings.Style;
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
        (_lyrics, _plan) = (lyrics, null);
        Flow.Lyrics = state;
        CoverLyrics.IsEnabled = _media.Track is not null && state is LyricsState.Looking or LyricsState.Found;
        CoverLyrics.Content = _media.Track is null ? "Lyrics" : state switch
        {
            LyricsState.None => "No synced lyrics for this song",
            LyricsState.Offline => "Can't reach the lyrics service",
            _ => "Lyrics",
        };
        Swap(Empty);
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
        Flow.NewSong();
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
        ShowBackdrop();
        if (_style == _settings.Style) return;
        _style = _settings.Style;
        Refresh();
    }

    /// <summary>Shows a change now, and starts drawing frames if it needs an animation.</summary>
    void Refresh() { Update(); Render(Moving); }

    public void AskLyrics() { Flow.AskLyrics(); Refresh(); }
    public void AskCover() { Flow.AskCover(); Refresh(); }
    public void ShowOpened() { Flow.Opened(); Refresh(); }

    void OnState()
    {
        CoverPlay.Content = SidePlay.Content = _media.IsPlaying ? "\uE769" : "\uE768";
        CoverBack.IsEnabled = CoverForward.IsEnabled = SideBack.IsEnabled = SideForward.IsEnabled = _media.CanSeek && _media.Track is not null;
        foreach (var b in new[] { CoverBack, SideBack }) b.ToolTip = _media.CanSeek ? "Back 15 seconds" : null;
        foreach (var b in new[] { CoverForward, SideForward }) b.ToolTip = _media.CanSeek ? "Forward 15 seconds" : null;
        Refresh();
    }

    /// <summary>Whether anything on screen is still changing. A paused song that has settled needs no frames at all.</summary>
    bool Moving => !_suspended && (_media.SteadyPlaying || _wake != 0 || _shift != Goal || MediaSource.Now() - _artSince < ArtFade || (_shift > 0 && OldBack.Source is not null) || _colors.Active || (_shift > 0 && _leaving is not null));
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
        _scene = new Scene('?', 0);
        _plan = null;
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
    bool Opens => _settings.Background == LyricsBackground.AlbumArt && Back.Source is not null && _backOf.Mode == LyricsBackground.AlbumArt;

    static double Smooth(double x) { x = Math.Clamp(x, 0, 1); return x * x * (3 - 2 * x); }

    /// <summary>Moves the page towards where it should be. Both values keep their place, so turning back halfway never jumps.</summary>
    void AnimateCover(double now, double dt)
    {
        var page = Flow.Page;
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
        double clock = Smooth((_shift - 0.4) / 0.35);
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
        var mode = _settings.Background;
        double w = Root.ActualWidth, h = Root.ActualHeight, scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var art = mode == LyricsBackground.Black ? null : _media.Art;
        if (w <= 0 || _backOf == (art, mode, w, h)) return;
        var key = _backOf = (art, mode, w, h);
        BitmapSource? picture = null;
        try { if (art is not null) picture = await EmojiArt.Paint(() => Backdrop.Compose(art, mode, w, h, scale)); }
        catch (Exception ex) { Log.Write("Background", ex); }
        if (_backOf != key) return;                      // the next song was quicker
        // Whatever is showing stays underneath while the new picture fades in.
        if (Back.Source is not null) OldBack.Source = Back.Source;
        Back.Source = picture;
        _backSince = MediaSource.Now();
        if (IsLoaded) Refresh();
    }

    void AnimateBackdrop(double now, double dt)
    {
        BackLayer.Opacity = Opens ? Smooth((_shift - 0.08) / 0.42) : Smooth((_shift - 0.1) / 0.8);
        if (_shift == 0) { OldBack.Source = null; Back.Opacity = 1; return; }
        double p = Smooth((now - _backSince) / BackFade);
        Back.Opacity = p;
        OldBack.Opacity = Back.Source is null ? 1 - p : 1;
        if (p >= 1 && OldBack.Source is not null) OldBack.Source = null;
        if (Back.Source is null) return;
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
        if (_shift == 0)
        {
            if (_scene.Kind != ' ' || _leaving is not null) { Swap(Empty); Swap(Empty); }      // twice also drops what was fading out
            return;
        }

        double t = _media.Position - _settings.OffsetFor(_media.Track) + Lead, now = MediaSource.Now();
        var next = Choose(t);
        if (next != _scene) Swap(next);
        // The time since the last swap drives the fade-out, so finish it at once if nothing will redraw.
        AnimateLeaving(_rendering ? (now - _leaveStart) / ExitTime : 1);

        // A new colour means redrawing the letters, so take a dozen steps per fade rather than sixty.
        if (!_colors.Active || now - _colorTime > 0.08) (_color, _colorTime) = (Back.Source is null ? Palette.ForText(_colors.Current.A) : Palette.OnPicture(_colors.Current.A), now);
        var color = _color;
        switch (_scene.Kind)
        {
            case 'P': AnimateWords(_lyrics!.Phrases[_scene.Index], t, color); break;
            case 'S': _field!.Update(t, color); break;
            case 'T' or 'R': AnimateCard(now, color); break;
        }
    }

    Scene Choose(double t)
    {
        if (_media.Track is null || _lyrics is null) return _page == Page.Lyrics ? Title_ : Empty;
        if (_style == LyricsStyle.Constellation)
        {
            _plan ??= PlanStars();
            int word = _plan.IndexAt(t);
            if (word >= 0 && t < StarField.EndOf(_plan, word)) return new Scene('S', _plan.SectionOf(word).From);
        }
        else if (_lyrics.Find(t) is >= 0 and int i) return new Scene('P', i);
        double next = _lyrics.NextStart(t);
        if (t < _lyrics.Phrases[0].Start) return next > 1.5 && next - t > 0.5 ? Title_ : Empty;
        if (double.IsInfinity(next)) return Title_;
        // Short gaps stay dark; long instrumental parts get a resting note.
        int before = -1;
        for (int k = 0; k < _lyrics.Phrases.Count && _lyrics.Phrases[k].Start <= t; k++) before = k;
        double end = _lyrics.Phrases[before].End;
        return next - end > LongGap && next - t > 0.5 ? Rest : Empty;
    }

    /// <summary>Words stay clear of the clock, the controls and the glowing edge.</summary>
    StarPlan PlanStars()
    {
        double w = Root.ActualWidth, h = Root.ActualHeight, u = Unit, edge = 34 * u, drift = StarField.DriftLimit * u + 2;
        ClockPanel.UpdateLayout();
        double clock = Math.Max(ClockPanel.ActualWidth, 480 * u) + 60 * u, bar = Controls.ActualWidth + 50 * u;
        var taken = new[]
        {
            new Rect((w - clock) / 2, 0, clock, 62 * u + ClockPanel.ActualHeight + 10 * u),
            new Rect(0, (h - Side.ActualHeight) / 2, Side.Margin.Left + Side.ActualWidth, Side.ActualHeight),
            new Rect((w - bar) / 2, h - Controls.ActualHeight - Controls.Margin.Bottom - 16 * u, bar, h),
        };
        return new StarPlan(_lyrics!, new Rect(edge, edge, w - edge * 2, h - edge * 2), [.. taken.Select(r => Rect.Inflate(r, drift, drift))], 122 * u, WordVisual.Measure);
    }

    void Swap(Scene next)
    {
        if (_leaving is not null) Stage.Children.Remove(_leaving);
        _leaving = _current;
        _leaveStart = _sceneStart = MediaSource.Now();
        _words.Clear();
        _card.Clear();
        _current = _field = null;
        _scene = next;
        if (Root.ActualWidth <= 0 || next.Kind is ' ' or '?') return;
        _current = next.Kind == 'S' ? _field = new StarField(_plan!, next.Index, Unit) : new Canvas();
        Stage.Children.Add(_current);
        if (next.Kind == 'S') return;
        if (next.Kind == 'P') BuildPhrase(_lyrics!.Phrases[next.Index]);
        else BuildCard(next.Kind == 'R');
    }

    void AnimateLeaving(double p)
    {
        if (_leaving is null) return;
        if (p >= 1)
        {
            Stage.Children.Remove(_leaving);
            _leaving = null;
            return;
        }
        double ease = p * p;
        _leaving.Opacity = 1 - p;
        _leaving.RenderTransform = new TranslateTransform(0, -ease * 60 * Unit);
    }

    double MiddleY => Root.ActualHeight * 0.57;

    void BuildPhrase(Phrase phrase)
    {
        double max = Math.Min(Root.ActualWidth * 0.84, Root.ActualWidth - 2 * (Side.Margin.Left + Side.ActualWidth + 12)), size = 150 * Unit;
        void Measure()
        {
            _words.Clear();
            foreach (var w in phrase.Words) _words.Add(new WordVisual(w.Text, size, null, 0, w.Icon));
        }
        Measure();
        // Shrink a little to stay on one row, or as far as needed for one very long word.
        double all = _words.Sum(w => w.Width) + size * 0.04 * _words.Count, fit = max / all, longest = max / _words.Max(w => w.Width);
        double shrink = fit >= 0.68 ? fit : longest;
        if (shrink < 1) { size *= shrink * 0.99; Measure(); }

        // Fill rows left to right, then centre each one.
        var rows = new List<(List<int> Items, double Width)>();
        double gap = size * 0.04;
        for (int i = 0; i < _words.Count; i++)
        {
            double w = _words[i].Width + (rows.Count > 0 && rows[^1].Items.Count > 0 && phrase.Words[i].SpaceBefore ? gap : 0);
            if (rows.Count == 0 || rows[^1].Width + w > max) rows.Add(([i], _words[i].Width));
            else { rows[^1].Items.Add(i); rows[^1] = (rows[^1].Items, rows[^1].Width + w); }
        }
        bool rtl = phrase.Words.Any(w => w.Text.Any(WordVisual.IsRtl));
        double rowHeight = size * 1.42, y = MiddleY - rows.Count * rowHeight / 2;
        foreach (var (items, width) in rows)
        {
            double x = (Root.ActualWidth - width) / 2;
            if (rtl) items.Reverse();
            for (int k = 0; k < items.Count; k++)
            {
                var v = _words[items[k]];
                if (k > 0 && phrase.Words[items[k]].SpaceBefore) x += gap;
                Canvas.SetLeft(v, x);
                Canvas.SetTop(v, y);
                x += v.Width;
                v.Opacity = 0;
                _current!.Children.Add(v);
            }
            y += rowHeight;
        }
    }

    /// <summary>Driven entirely by song time, so seeking and pausing always show the right state.</summary>
    void AnimateWords(Phrase phrase, double t, Color color)
    {
        for (int i = 0; i < _words.Count; i++)
        {
            var w = phrase.Words[i];
            double age = t - w.Start;
            _words[i].Enter(age / EnterTime);
            _words[i].Pop(age - Lead);
            if (age <= 0) continue;                  // not drawn until needed, which spreads the work out
            double on = Math.Clamp(age / 0.09, 0, 1), off = Math.Clamp((t - w.End) / 0.14, 0, 1);
            _words[i].Paint(color, Math.Min(on, 1 - off));
        }
    }

    void BuildCard(bool rest)
    {
        double u = Unit, width = Root.ActualWidth * 0.8;
        if (rest)
        {
            var note = new WordVisual("\u200B", 110 * u, WordIcons.MusicNote) { Tag = 0.7 };
            Add(note, MiddleY - note.Height / 2);
        }
        else
        {
            string title = _media.Track?.Title ?? "Nothing playing", artist = _media.Track?.Artist ?? "";
            double size = (title.Length > 28 ? 84 : title.Length > 14 ? 112 : 150) * u;
            var head = new WordVisual(title, size, null, width) { Tag = 1.0 };
            var sub = artist.Length > 0 ? new WordVisual(artist, 50 * u, null, width) { Tag = 0.55 } : null;
            double total = head.Height + (sub is null ? 0 : sub.Height + 8 * u);
            Add(head, MiddleY - total / 2);
            if (sub is not null) Add(sub, MiddleY + total / 2 - sub.Height);
        }

        void Add(WordVisual v, double y)
        {
            Canvas.SetLeft(v, (Root.ActualWidth - v.Width) / 2);
            Canvas.SetTop(v, y);
            _card.Add(v);
            _current!.Children.Add(v);
        }
    }

    /// <summary>A slow float and breath, faded in when the card appears.</summary>
    void AnimateCard(double now, Color color)
    {
        double age = now - _sceneStart, appear = _rendering ? Math.Clamp(age / 0.8, 0, 1) : 1;
        appear = appear * appear * (3 - 2 * appear);
        for (int i = 0; i < _card.Count; i++)
        {
            double wave = Math.Sin(now * 1.1 - i * 0.7), strength = (double)_card[i].Tag;
            _card[i].Opacity = appear * strength * (0.86 + 0.14 * wave);
            _card[i].OffsetY = (wave * 7 + (1 - appear) * 30) * Unit;
            _card[i].SetBlur((1 - appear) * 24 * Unit);
            _card[i].Paint(color, 0);
        }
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
