using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Afterglow.Core;
using Afterglow.Services;

namespace Afterglow.Views;

/// <summary>The full-screen clock and lyrics display.</summary>
public partial class LyricsWindow : Window
{
    /// <summary>Words start moving slightly early so they have arrived when they are sung.</summary>
    const double Lead = 0.10, EnterTime = 0.42, ExitTime = 0.28, IdleSeconds = 2.5;
    /// <summary>Gaps longer than this show the song title (intro) or a resting note.</summary>
    const double LongGap = 4;

    readonly MediaSource _media;
    readonly Settings _settings;
    readonly ColorFade _colors;
    readonly DispatcherTimer _clock = new(DispatcherPriority.Background), _idle = new(DispatcherPriority.Background);
    readonly List<WordVisual> _words = [];
    readonly List<WordVisual> _card = [];
    Canvas? _current, _leaving;
    double _leaveStart, _sceneStart, _colorTime;
    Color _color;
    Scene _scene;
    LyricsTimeline? _lyrics;
    bool _rendering, _suspended;
    Point _lastMouse = new(double.NaN, 0);
    Display? _display;

    /// <summary>What is on the stage: nothing, a phrase (Index), the title card or the resting note.</summary>
    readonly record struct Scene(char Kind, int Index);
    static readonly Scene Empty = new(' ', 0), Title_ = new('T', 0), Rest = new('R', 0);

    public LyricsWindow(MediaSource media, Settings settings, ColorFade colors)
    {
        InitializeComponent();
        (_media, _settings, _colors) = (media, settings, colors);
        _clock.Tick += (_, _) => ShowClock();
        _idle.Interval = TimeSpan.FromSeconds(IdleSeconds);
        _idle.Tick += (_, _) => GoIdle();
        media.StateChanged += OnState;
        media.TrackChanged += OnTrack;
        settings.Changed += ShowOffset;
        Root.SizeChanged += (_, _) => Resize();
        SourceInitialized += (_, _) =>
        {
            Native.DarkFrame(this);
            HwndSource.FromHwnd(Native.Handle(this))!.AddHook(Hook);
        };
        Loaded += (_, _) => { Place(); ShowClock(); OnState(); ShowOffset(); Wake(); if (ShowActivated) { Activate(); Focus(); } };
        Closed += (_, _) => Cleanup();
    }

    void Cleanup()
    {
        _clock.Stop();
        _idle.Stop();
        _media.StateChanged -= OnState;
        _media.TrackChanged -= OnTrack;
        _settings.Changed -= ShowOffset;
        Render(false);
        Native.KeepAwake(false);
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

    public void SetLyrics(LyricsTimeline? lyrics)
    {
        _lyrics = lyrics;
        Swap(Empty);
        Update();
    }

    void OnTrack()
    {
        _lyrics = null;
        ShowOffset();
        Swap(Empty);
        Update();
    }

    void OnState()
    {
        bool playing = _media.IsPlaying && !_suspended;
        PlayButton.Content = _media.IsPlaying ? "\uE769" : "\uE768";
        Render(playing);
        Native.KeepAwake(playing);
        Update();
    }

    /// <summary>Per-frame drawing only happens while music plays.</summary>
    void Render(bool on)
    {
        if (on == _rendering) return;
        _rendering = on;
        if (on) CompositionTarget.Rendering += OnFrame; else CompositionTarget.Rendering -= OnFrame;
    }

    void OnFrame(object? s, EventArgs e) => Update();

    void Resize()
    {
        double u = Unit;
        ClockPanel.Margin = new Thickness(0, 62 * u, 0, 0);
        DateText.FontSize = 26 * u;
        TimeText.FontSize = 138 * u;
        TimeText.LineHeight = 146 * u;
        _scene = new Scene('?', 0);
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

    // ---- stage ----

    void Update()
    {
        if (Root.ActualWidth <= 0) return;
        double t = _media.Position - _settings.OffsetFor(_media.Track) + Lead, now = MediaSource.Now();
        var next = Choose(t);
        if (next != _scene) Swap(next);
        // The time since the last swap drives the fade-out, so finish it at once if nothing will redraw.
        AnimateLeaving(_rendering ? (now - _leaveStart) / ExitTime : 1);

        // A new colour means redrawing the letters, so take a dozen steps per fade rather than sixty.
        if (!_colors.Active || now - _colorTime > 0.08) (_color, _colorTime) = (Palette.ForText(_colors.Current.A), now);
        var color = _color;
        switch (_scene.Kind)
        {
            case 'P': AnimateWords(_lyrics!.Phrases[_scene.Index], t, color); break;
            case 'T' or 'R': AnimateCard(now, color); break;
        }
    }

    Scene Choose(double t)
    {
        if (_media.Track is null || _lyrics is null) return Title_;
        int i = _lyrics.Find(t);
        if (i >= 0) return new Scene('P', i);
        double next = _lyrics.NextStart(t);
        if (t < _lyrics.Phrases[0].Start) return next > 1.5 && next - t > 0.5 ? Title_ : Empty;
        if (double.IsInfinity(next)) return Title_;
        // Short gaps stay dark; long instrumental parts get a resting note.
        int before = -1;
        for (int k = 0; k < _lyrics.Phrases.Count && _lyrics.Phrases[k].Start <= t; k++) before = k;
        double end = _lyrics.Phrases[before].End;
        return next - end > LongGap && next - t > 0.5 ? Rest : Empty;
    }

    void Swap(Scene next)
    {
        if (_leaving is not null) Stage.Children.Remove(_leaving);
        _leaving = _current;
        _leaveStart = _sceneStart = MediaSource.Now();
        _words.Clear();
        _card.Clear();
        _current = null;
        _scene = next;
        if (Root.ActualWidth <= 0 || next.Kind is ' ' or '?') return;
        _current = new Canvas();
        Stage.Children.Add(_current);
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
        double max = Root.ActualWidth * 0.84, size = 150 * Unit;
        void Measure()
        {
            _words.Clear();
            foreach (var w in phrase.Words) _words.Add(new WordVisual(w.Text, size, w.Icon));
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

    void Nudge(double by)
    {
        _settings.SetOffset(_media.Track, _settings.OffsetFor(_media.Track) + by);
        Wake();
    }

    void Wake()
    {
        Cursor = Cursors.Arrow;
        Controls.IsHitTestVisible = true;
        Controls.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromSeconds(0.15)));
        _idle.Stop();
        _idle.Start();
    }

    void GoIdle()
    {
        if (Controls.IsMouseOver) return;
        _idle.Stop();
        Cursor = Cursors.None;
        Controls.IsHitTestVisible = false;
        Controls.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromSeconds(0.5)));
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
            case Key.Left: Nudge(-0.1); break;
            case Key.Right: Nudge(0.1); break;
            case Key.Space when !Controls.IsKeyboardFocusWithin: _media.PlayPause(); break;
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
    void OnSooner(object s, RoutedEventArgs e) => Nudge(-0.1);
    void OnLater(object s, RoutedEventArgs e) => Nudge(0.1);
    void OnExit(object s, RoutedEventArgs e) => Close();
}
