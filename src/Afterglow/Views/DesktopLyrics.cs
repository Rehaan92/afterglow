using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Afterglow.Core;
using Afterglow.Services;

namespace Afterglow.Views;

/// <summary>
/// The lyrics over the normal desktop. The window is transparent, lets every click through and never takes the
/// keyboard. It is only as large as the lyrics need, and draws nothing while there is nothing to sing.
/// </summary>
public sealed class DesktopLyrics : Window
{
    const double FadeTime = 0.45, HintSeconds = 2.5;

    readonly MediaSource _media;
    readonly Settings _s;
    readonly ColorFade _colors;
    readonly LyricsStage _stage;
    readonly Grid _root = new();
    readonly Border _hint;
    readonly DispatcherTimer _slow = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(50) };
    Display? _display;
    object? _look, _place;
    bool _frames, _suspended, _covered;
    double _last, _fade, _hintUntil, _raised, _emptySince;

    internal LyricScene? Scene => _stage.Current;
    internal bool Drawing => _frames;
    internal bool Watching => _slow.IsEnabled;
    internal FrameworkElement Root => _root;

    public DesktopLyrics(MediaSource media, Settings settings, ColorFade colors)
    {
        (_media, _s, _colors) = (media, settings, colors);
        (Title, WindowStyle, ResizeMode, AllowsTransparency, Background) = ("Afterglow lyrics", WindowStyle.None, ResizeMode.NoResize, true, Brushes.Transparent);
        (Topmost, ShowInTaskbar, ShowActivated, Focusable, IsHitTestVisible) = (true, false, false, false, false);
        WindowStartupLocation = WindowStartupLocation.Manual;
        _stage = new LyricsStage { Layout_ = Layout, Bare = true, OnPicture = true };
        _hint = new Border
        {
            BorderBrush = new SolidColorBrush(Color.FromArgb(150, 255, 255, 255)), BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(16),
            Background = new SolidColorBrush(Color.FromArgb(130, 18, 17, 24)), Visibility = Visibility.Hidden,
            Child = new Viewbox { MaxHeight = 60, Margin = new Thickness(24), Child = new TextBlock { Text = "Lyrics appear here", Foreground = Brushes.White, FontWeight = FontWeights.SemiBold } },
        };
        _root.Children.Add(_stage);
        _root.Children.Add(_hint);
        Content = _root;
        SourceInitialized += (_, _) =>
        {
            Native.AddExStyle(this, true);
            HwndSource.FromHwnd(Native.Handle(this))!.AddHook((nint h, int msg, nint w, nint l, ref bool handled) =>
            {
                if (msg == Native.WM_DPICHANGED) Dispatcher.BeginInvoke(() => Place(true), DispatcherPriority.Loaded);
                return 0;
            });
        };
        _slow.Tick += (_, _) => Step();
        media.SteadyChanged += Wake;
        settings.Changed += OnSettings;
        Closed += (_, _) =>
        {
            _slow.Stop();
            Frames(false);
            media.SteadyChanged -= Wake;
            settings.Changed -= OnSettings;
        };
        (_look, _place) = (Look, Where);
    }

    /// <summary>Everything that changes how the words are laid out, and where the window is.</summary>
    object Look => (_s.Style, _s.Font, _s.TextSize, _s.DesktopSize);
    object Where => (_s.DesktopDisplay, _s.DesktopAcross, _s.DesktopDown, _s.DesktopSize, _s.Style, _s.DesktopOpacity);

    public void Open()
    {
        new WindowInteropHelper(this).EnsureHandle();
        Place(true);
        Show();
        Place(true);
        Wake();
    }

    public void SetLyrics(LyricsTimeline? lyrics)
    {
        _stage.SetLyrics(lyrics);
        Wake();
    }

    /// <summary>Set while the PC is locked or asleep.</summary>
    public bool Suspended { set { _suspended = value; Wake(); } }
    /// <summary>Set while the full-screen view covers the same display, which shows the lyrics itself.</summary>
    public IReadOnlyCollection<string> Covered { set { _covered = _display is not null && value.Contains(_display.Key); Wake(); } }
    internal Display? OnDisplay => _display;

    void OnSettings()
    {
        if (!Look.Equals(_look)) { _look = Look; _stage.Reset(); }
        if (!Where.Equals(_place)) { _place = Where; Place(false); _hintUntil = MediaSource.Now() + HintSeconds; }
        Wake();
    }

    // ---- place ----

    /// <summary>Share of the display each style needs, at normal size.</summary>
    static (double Wide, double High) Need(LyricsStyle style) => style switch
    {
        LyricsStyle.Fisheye => (0.46, 0.40),
        LyricsStyle.Chat => (0.42, 0.42),
        LyricsStyle.Constellation => (0.62, 0.50),
        LyricsStyle.Poster => (0.40, 0.42),
        _ => (0.62, 0.24),
    };

    public void Place(bool look)
    {
        var all = Display.All();
        if (all.Count == 0 || Native.Handle(this) == 0) return;
        _display = all.FirstOrDefault(d => d.Key == _s.DesktopDisplay) ?? all[0];
        if (look) _stage.Reset();
        var (x, y, w, h) = Area(_display, _s);
        Native.PlaceTopmost(this, x, y, w, h);
        _root.Opacity = _s.DesktopOpacity;
    }

    /// <summary>The window's place, always completely on the display.</summary>
    internal static (int X, int Y, int Width, int Height) Area(Display d, Settings s)
    {
        var (wide, high) = Need(s.Style);
        // On a tall screen the words need more of its width and less of its height.
        double shape = Math.Clamp((double)d.Width / d.Height / 1.6, 0.4, 1.6);
        int w = (int)(d.Width * Math.Clamp(wide / shape * s.DesktopSize, 0.2, 0.96)), h = (int)(d.Height * Math.Clamp(high * Math.Min(1, shape) * s.DesktopSize, 0.1, 0.9));
        int edge = (int)(14 * d.Scale);
        return (d.X + edge + (int)((d.Width - w - 2 * edge) * s.DesktopAcross), d.Y + edge + (int)((d.Height - h - 2 * edge) * s.DesktopDown), w, h);
    }

    StageLayout Layout()
    {
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX, w = ActualWidth, h = ActualHeight;
        double screen = _display is { } d ? Math.Max(0.4, Math.Min(d.Height / scale / 1080, d.Width / scale / 1700)) : 1;
        double u = screen * _s.DesktopSize * 0.62;
        return new StageLayout(w, h, u, new Rect(22 * u, 4 * u, Math.Max(10, w - 44 * u), Math.Max(10, h - 8 * u)), h / 2, [], TextFace.Find(_s.Font), _s.TextSize);
    }

    // ---- time ----

    void Wake()
    {
        if (!IsVisible) return;
        _emptySince = MediaSource.Now();
        if (_suspended) { _slow.Stop(); Frames(false); _stage.Clear(); return; }
        _slow.Stop();
        Frames(true);
    }

    void Frames(bool on)
    {
        if (on == _frames) return;
        _frames = on;
        _last = MediaSource.Now();
        if (on) CompositionTarget.Rendering += OnFrame; else CompositionTarget.Rendering -= OnFrame;
    }

    void OnFrame(object? s, EventArgs e) => Step();

    internal void Step()
    {
        double now = MediaSource.Now(), dt = Math.Clamp(now - _last, 0, 0.3);
        _last = now;
        bool playing = _media.SteadyPlaying && !_covered && !_suspended;
        _fade = Math.Clamp(_fade + (playing ? dt : -dt) / FadeTime, 0, 1);
        if (_fade == 0 && !playing) _stage.Clear();
        else if (ActualWidth > 0) _stage.Update(_media.Position - _s.OffsetFor(_media.Track), _media.Track, _s.Style, _colors, true, true);
        _stage.Opacity = _fade * _fade * (3 - 2 * _fade);
        bool empty = _stage.Current is null && !_stage.Leaving, hint = now < _hintUntil && empty;
        _hint.Visibility = hint ? Visibility.Visible : Visibility.Hidden;
        if (now - _raised > 2) { _raised = now; Native.RaiseTopmost(this); }
        if (!empty || hint) { _emptySince = now; if (!_frames) { _slow.Stop(); Frames(true); } return; }
        if (now - _emptySince < 0.5) return;
        // Nothing to show: look for the next line now and then, and not at all while the music is paused.
        Frames(false);
        if (playing) _slow.Start(); else _slow.Stop();
    }
}
