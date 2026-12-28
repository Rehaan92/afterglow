using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Afterglow.Services;

namespace Afterglow.Views;

public partial class PlayerWindow : Window
{
    readonly MediaSource _media;
    readonly Action _lyrics, _settings;
    /// <summary>Opens the window for choosing a song.</summary>
    public Action? Songs { get; init; }
    bool _expanded;

    static readonly DependencyProperty ExpandProperty = DependencyProperty.Register("Expand", typeof(double), typeof(PlayerWindow),
        new PropertyMetadata(0.0, (d, _) => ((PlayerWindow)d).Arrange()));

    public PlayerWindow(MediaSource media, Action lyrics, Action settings)
    {
        InitializeComponent();
        (_media, _lyrics, _settings) = (media, lyrics, settings);
        media.TrackChanged += ShowTrack;
        media.StateChanged += ShowState;
        media.ArtChanged += ShowArt;
        SizeChanged += (_, _) => Arrange();
        Panel.SizeChanged += (_, _) => Arrange();
        SourceInitialized += (_, _) => Native.DarkFrame(this);
        MouseEnter += (_, _) => Fade(Corner, 1);
        MouseLeave += (_, _) => Fade(Corner, 0);
        Corner.IsKeyboardFocusWithinChanged += (_, _) => { if (Corner.IsKeyboardFocusWithin) Fade(Corner, 1); };
        ShowTrack();
        ShowState();
        ShowArt();
    }

    static void Fade(UIElement e, double to) =>
        e.BeginAnimation(OpacityProperty, new DoubleAnimation(to, TimeSpan.FromSeconds(0.2)));

    void ShowTrack()
    {
        var t = _media.Track;
        SongTitle.Text = t?.Title ?? "Nothing playing";
        SongArtist.Text = t is null ? "Start a song in any music app" : t.Artist;
        SongTitle.ToolTip = t?.Title;
        PrevButton.IsEnabled = PlayButton.IsEnabled = NextButton.IsEnabled = t is not null;
        if (_late) ShowArt();
    }
    /// <summary>A cover came before its song.</summary>
    bool _late;

    void ShowState() => PlayButton.Content = _media.IsPlaying ? "\uE769" : "\uE768";

    void ShowArt()
    {
        if (_late = _media.Coming is not null) return;
        var art = _media.Art;
        NoArt.Visibility = art is null ? Visibility.Visible : Visibility.Collapsed;
        Art.Background = art is null ? new SolidColorBrush(Color.FromRgb(0x1B, 0x1A, 0x24)) : Fill(art.Image);
        Halo.Fill = art is null ? null : Fill(art.Blurred);
        EdgeBlur.Fill = art is null ? null : Fill(art.Blurred);
    }

    static ImageBrush Fill(ImageSource image)
    {
        var brush = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
        RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
        brush.Freeze();
        return brush;
    }

    /// <summary>Places the art between its small (0) and window-filling (1) position.</summary>
    void Arrange()
    {
        double w = Root.ActualWidth, h = Root.ActualHeight;
        if (w <= 0 || h <= 0) return;
        double e = (double)GetValue(ExpandProperty);
        double room = h - Panel.ActualHeight - Panel.Margin.Bottom;
        double size = Math.Max(80, Math.Min(w - 96, room - 96));
        double x = (w - size) / 2, y = 24 + (room - size) / 2 - 8;

        Art.Width = size + (w - size) * e;
        Art.Height = size + (h - size) * e;
        Canvas.SetLeft(Art, x * (1 - e));
        Canvas.SetTop(Art, y * (1 - e));
        Art.CornerRadius = new CornerRadius(18 * (1 - e));

        Halo.Width = Halo.Height = size * 1.55;
        Halo.HorizontalAlignment = HorizontalAlignment.Left;
        Halo.VerticalAlignment = VerticalAlignment.Top;
        Halo.Margin = new Thickness(x - size * 0.275, y - size * 0.275, -size, -size);
        EdgeBlur.Opacity = Shade.Opacity = e;

        if (!Native.IsWindows11)
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            Native.RoundRegion(this, (int)(ActualWidth * dpi.DpiScaleX), (int)(ActualHeight * dpi.DpiScaleY), (int)(12 * dpi.DpiScaleX));
        }
    }

    public void ToggleExpand()
    {
        _expanded = !_expanded;
        BeginAnimation(ExpandProperty, new DoubleAnimation(_expanded ? 1 : 0, TimeSpan.FromSeconds(0.42))
        { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut } });
    }

    void OnDrag(object sender, MouseButtonEventArgs e)
    {
        bool onArt = Art.IsMouseOver;
        try { DragMove(); } catch (InvalidOperationException) { }
        // DragMove swallows the button-up, so a press on the art that did not move is a click.
        if (onArt && _dragStart == new Point(Left, Top)) ToggleExpand();
    }

    Point _dragStart;
    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        _dragStart = new Point(Left, Top);
        base.OnPreviewMouseLeftButtonDown(e);
    }

    void OnArtKey(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) { ToggleExpand(); e.Handled = true; } }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled) return;
        if (e.Key == Key.Escape && _expanded) ToggleExpand();
    }

    void OnPrevious(object s, RoutedEventArgs e) { if (Skip is null) _media.Previous(); else Skip(false); }
    void OnPlayPause(object s, RoutedEventArgs e) => _media.PlayPause();
    void OnNext(object s, RoutedEventArgs e) { if (Skip is null) _media.Next(); else Skip(true); }
    /// <summary>One song forward or back.</summary>
    public Action<bool>? Skip { get; init; }
    void OnLyrics(object s, RoutedEventArgs e) => _lyrics();
    void OnSongs(object s, RoutedEventArgs e) => Songs?.Invoke();
    void OnSettings(object s, RoutedEventArgs e) => _settings();
    void OnMinimise(object s, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void OnClose(object s, RoutedEventArgs e) => Close();

    public bool AllowClose { get; set; }

    /// <summary>Closing only hides the window; the tray icon keeps the app alive.</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (AllowClose) return;
        e.Cancel = true;
        Hide();
    }

    public void Reveal()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }
}
