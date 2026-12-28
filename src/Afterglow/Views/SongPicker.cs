using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Afterglow.Services;

namespace Afterglow.Views;

/// <summary>For choosing a song without opening Spotify: a search box, the songs to come and the ones that have played. A click plays one and leads to its lyrics.</summary>
public sealed class SongPicker : Window
{
    /// <summary>One line of the list.</summary>
    internal sealed record Line(string Title, string Artist, BitmapSource? Cover, string? Uri, bool Ahead);

    static SongPicker? _open;
    internal static SongPicker? Current => _open;
    /// <summary>Shows the steps for connecting Spotify the first time. Set by the app.</summary>
    internal static Action? SetUp { get; set; }
    /// <summary>While the DJ plays, its own window has the songs. Returns true if that one has been shown.</summary>
    internal static Func<bool>? Instead { get; set; }
    /// <summary>How long the typing has to pause before Spotify is asked. Spotify counts every search.</summary>
    internal static TimeSpan Patience { get; set; } = TimeSpan.FromMilliseconds(500);

    /// <param name="message">Something that went wrong just now, to show at once.</param>
    public static void Open(SongList songs, MediaSource media, Window? near, string? message = null)
    {
        if (Instead?.Invoke() == true) return;
        if (_open is null)
        {
            _open = new SongPicker(songs, media);
            if (near is { IsVisible: true }) (_open.Owner, _open.WindowStartupLocation) = (near, WindowStartupLocation.CenterOwner);
            if (LyricsWindow.Quiet) (_open.ShowActivated, _open.WindowStartupLocation, _open.Left, _open.Top) = (false, WindowStartupLocation.Manual, -20000, -20000);
            _open.Closed += (_, _) => _open = null;
            _open.Show();
        }
        if (!_open.IsVisible) _open.Show();
        if (message is not null) _open.Tell(message);
        if (!LyricsWindow.Quiet) _open.Activate();
    }

    readonly SongList _songs;
    readonly MediaSource _media;
    readonly DispatcherTimer _typing = new() { Interval = Patience };
    readonly StackPanel _list = new() { Margin = new Thickness(0, 0, 4, 0) }, _setup = new() { Margin = new Thickness(4, 14, 4, 0) };
    readonly TextBlock _message, _setupText, _title, _artist, _hint;
    readonly Border _cover;
    readonly ScrollViewer _scroll;
    readonly Button _play;
    IReadOnlyList<Line> _found = [];
    string _asked = "";
    List<(string Head, IReadOnlyList<Line> Lines)> _shown = [];
    int _search;
    bool _busy, _searching;

    internal TextBox Box { get; }
    internal Button ConnectButton { get; }
    internal List<(string Head, Line Line, Button Row)> Rows { get; } = [];
    internal string Message => _message.Visibility == Visibility.Visible ? _message.Text : "";
    internal bool Ready => !_busy && !_searching && !_typing.IsEnabled;
    /// <summary>Null when songs can be chosen, otherwise what the user has to do first.</summary>
    internal string? Missing => _setup.Visibility == Visibility.Visible ? _setupText.Text : null;

    SongPicker(SongList songs, MediaSource media)
    {
        (_songs, _media) = (songs, media);
        (Title, Width, Height, ResizeMode, Topmost, ShowInTaskbar) = ("Afterglow: choose a song", 480, Math.Min(720, SystemParameters.WorkArea.Height), ResizeMode.NoResize, true, false);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = new SolidColorBrush(Color.FromRgb(0x13, 0x12, 0x19));
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Afterglow;component/Views/Theme.xaml") });
        Resources[typeof(ScrollBar)] = FindResource("ThinBar");
        FontFamily = (FontFamily)FindResource("TextFont");
        Foreground = Brushes.White;
        SourceInitialized += (_, _) => Native.DarkFrame(this);

        // What to look for
        Box = new TextBox { Style = (Style)FindResource("GlassBox"), Height = 42, FontSize = 16, MaxLength = 200, Padding = new Thickness(30, 0, 0, 0) };
        AutomationProperties.SetName(Box, "Search for a song or an artist");
        _hint = Words("Search for a song or an artist", 16, 0x80);
        (_hint.IsHitTestVisible, _hint.Margin, _hint.VerticalAlignment) = (false, new Thickness(41, 0, 0, 0), VerticalAlignment.Center);
        var glass = Symbol("\uE721", 15);
        (glass.IsHitTestVisible, glass.Margin, glass.HorizontalAlignment, glass.VerticalAlignment, glass.Opacity) = (false, new Thickness(14, 0, 0, 0), HorizontalAlignment.Left, VerticalAlignment.Center, 0.7);
        var search = new Grid { Margin = new Thickness(4, 0, 4, 0), Children = { Box, _hint, glass } };
        Box.TextChanged += (_, _) =>
        {
            _hint.Visibility = Box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            _typing.Stop();
            _search++;
            _searching = false;
            Tell(null);
            if (Box.Text.Trim().Length > 0) _typing.Start(); else { (_found, _asked) = ([], ""); Fill(); }
        };
        _typing.Tick += (_, _) => Search();
        Box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Enter or Key.Down)) return;
            e.Handled = true;
            if (_typing.IsEnabled && e.Key == Key.Enter) Search(); else if (Rows.Count > 0) Rows[0].Row.Focus();
        };

        _message = Words("", 13, 0xE6);
        (_message.TextWrapping, _message.TextTrimming, _message.Margin, _message.Visibility) = (TextWrapping.Wrap, TextTrimming.None, new Thickness(8, 10, 8, 0), Visibility.Collapsed);
        AutomationProperties.SetLiveSetting(_message, AutomationLiveSetting.Polite);

        // What is missing before a song can be chosen
        _setupText = Words("", 14, 0xE6);
        (_setupText.TextWrapping, _setupText.TextTrimming) = (TextWrapping.Wrap, TextTrimming.None);
        ConnectButton = new Button { Style = (Style)FindResource("GlassButton"), Height = 38, Padding = new Thickness(24, 0, 24, 0), Margin = new Thickness(0, 12, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        ConnectButton.Click += (_, _) =>
        {
            if (_songs.Spotify.ClientId is { Length: > 0 } id) _ = _songs.Spotify.ConnectAsync(id);
            else { Close(); SetUp?.Invoke(); }
        };
        _setup.Children.Add(_setupText);
        _setup.Children.Add(ConnectButton);

        // What plays now, with the usual buttons
        (_title, _artist) = (Words("", 14, 0xFF), Words("", 12.5, 0xB4));
        _title.FontWeight = FontWeights.SemiBold;
        _cover = Cover(null, 44);
        Button Round(string glyph, string name, double side, Action action)
        {
            var b = new Button { Style = (Style)FindResource("IconButton"), Content = glyph, Width = side, Height = side, FontSize = side * 0.36, Margin = new Thickness(6, 0, 0, 0), ToolTip = name, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(b, name);
            b.Click += (_, _) => action();
            return b;
        }
        _play = Round("\uE768", "Play or pause", 42, media.PlayPause);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Children = { Round("\uE892", "Previous", 36, () => songs.Skip(false)), _play, Round("\uE893", "Next", 36, () => songs.Skip(true)) } };
        var now = new DockPanel { Margin = new Thickness(18, 12, 18, 14) };
        DockPanel.SetDock(_cover, Dock.Left);
        DockPanel.SetDock(buttons, Dock.Right);
        foreach (var e in new UIElement[] { _cover, buttons, new StackPanel { Margin = new Thickness(12, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center, Children = { _title, _artist } } }) now.Children.Add(e);
        var foot = new Border { Child = now, BorderBrush = new SolidColorBrush(Color.FromArgb(0x1C, 255, 255, 255)), BorderThickness = new Thickness(0, 1, 0, 0) };

        _scroll = new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Margin = new Thickness(0, 6, 0, 0) };
        var top = new StackPanel { Children = { search, _message, _setup } };
        var middle = new DockPanel { Margin = new Thickness(14, 16, 10, 0) };
        DockPanel.SetDock(top, Dock.Top);
        middle.Children.Add(top);
        middle.Children.Add(_scroll);
        var all = new DockPanel { Background = Background };
        DockPanel.SetDock(foot, Dock.Bottom);
        all.Children.Add(foot);
        all.Children.Add(middle);
        Content = all;

        songs.Choosing = true;
        songs.Changed += Fill;
        songs.Spotify.Changed += Fill;
        foreach (var on in new[] { true, false })
        {
            // Both ways in one place, so that nothing is forgotten when the window closes.
            void Listen()
            {
                if (on) { media.TrackChanged += ShowNow; media.ArtChanged += ShowNow; media.StateChanged += ShowNow; }
                else { media.TrackChanged -= ShowNow; media.ArtChanged -= ShowNow; media.StateChanged -= ShowNow; songs.Changed -= Fill; songs.Spotify.Changed -= Fill; songs.Choosing = false; _typing.Stop(); }
            }
            if (on) Listen(); else Closed += (_, _) => Listen();
        }
        ShowNow();
        Fill();
        Loaded += (_, _) => Box.Focus();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            if (Box.Text.Length > 0) { Box.Clear(); Box.Focus(); } else Close();
        };
    }

    void Tell(string? text)
    {
        _message.Text = text ?? "";
        _message.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
    }

    void ShowNow()
    {
        _title.Text = _media.Track?.Title ?? "Nothing is playing";
        _artist.Text = _media.Track?.Artist ?? "";
        _artist.Visibility = _artist.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _play.Content = _media.IsPlaying ? "\uE769" : "\uE768";
        Paint(_cover, _media.Art?.Image, 44);
    }

    async void Search()
    {
        _typing.Stop();
        string words = Box.Text.Trim();
        if (words.Length == 0 || !_songs.Spotify.CanPlay) return;
        int mine = ++_search;
        _searching = true;
        var (found, problem) = await _songs.Spotify.SearchAsync(words);
        // The user has typed on, or closed the window.
        if (mine != _search || !IsLoaded) return;
        _searching = false;
        (_found, _asked) = (found.Select(s => new Line(s.Title, s.Artist, s.Cover, s.Uri, false)).ToList(), words);
        Tell(problem ?? (found.Count == 0 ? "Spotify found nothing. Try other words." : null));
        Fill();
        _scroll.ScrollToTop();
    }

    /// <summary>The lists: what was found, or without a search the songs to come and the ones that have played.</summary>
    void Fill()
    {
        var spotify = _songs.Spotify;
        // The page for the login opens in the browser, which must not be behind this window.
        Topmost = !spotify.Waiting;
        bool can = spotify.CanPlay;
        _setup.Visibility = can ? Visibility.Collapsed : Visibility.Visible;
        ConnectButton.Visibility = spotify.Waiting ? Visibility.Collapsed : Visibility.Visible;
        ConnectButton.Content = spotify.Connected ? "Connect once more" : "Show me how";
        _setupText.Text = spotify.Waiting ? "Waiting for you to press Agree on Spotify's page in your browser\u2026"
            : (spotify.Problem is { } p ? p + "\n\n" : "") + (spotify.Connected ? "Afterglow may only read what plays so far. To choose songs here, connect Spotify once more: your browser opens Spotify's page, and you press Agree." : "To choose songs here, connect Spotify first. You need Spotify Premium.");
        Box.IsEnabled = can;
        _hint.Opacity = can ? 1 : 0.4;

        var lists = new List<(string, IReadOnlyList<Line>)>();
        if (can && _asked.Length > 0) lists.Add(("Found on Spotify", _found));
        else if (can)
        {
            lists.Add(("Up next on Spotify", _songs.Next.Select(s => new Line(s.Title, s.Artist, s.Cover, s.Uri, true)).ToList()));
            lists.Add(("Played before", _songs.History.Songs.Skip(_media.Track is null ? 0 : 1).Select(s => new Line(s.Title, s.Artist, _songs.History.CoverOf(s), null, false)).ToList()));
        }
        lists.RemoveAll(l => l.Item2.Count == 0);
        // The list stays as it is, with the place and the keyboard where they are, unless something in it has changed.
        if (lists.Count == _shown.Count && lists.Zip(_shown).All(z => z.First.Item1 == z.Second.Head && z.First.Item2.SequenceEqual(z.Second.Lines))) return;
        _shown = lists;
        _list.Children.Clear();
        Rows.Clear();
        foreach (var (head, lines) in lists)
        {
            _list.Children.Add(new TextBlock { Text = head, FontFamily = (FontFamily)FindResource("DisplayFont"), FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Margin = new Thickness(8, 12, 0, 4) });
            foreach (var line in lines)
            {
                var row = Make(line);
                Rows.Add((head, line, row));
                _list.Children.Add(row);
            }
        }
    }

    Button Make(Line line)
    {
        var title = Words(line.Title, 14, 0xFF);
        title.FontWeight = FontWeights.SemiBold;
        var words = new StackPanel { Margin = new Thickness(12, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, Children = { title } };
        if (line.Artist.Length > 0) words.Children.Add(Words(line.Artist, 12.5, 0xB4));
        var cover = Cover(line.Cover, 44);
        DockPanel.SetDock(cover, Dock.Left);
        var row = new Button { Style = (Style)FindResource("SongRow"), Content = new DockPanel { Children = { cover, words } } };
        AutomationProperties.SetName(row, line.Artist.Length > 0 ? $"Play {line.Title} by {line.Artist}" : $"Play {line.Title}");
        row.Click += (_, _) => Choose(line);
        return row;
    }

    async void Choose(Line line)
    {
        if (_busy) return;
        _busy = true;
        _list.Opacity = 0.55;
        Tell($"Starting \u201C{line.Title}\u201D\u2026");
        try
        {
            var playing = _songs.PlayAsync(line.Title, line.Artist, line.Uri, line.Ahead, line.Cover);
            // The song is on the screen already, so the window only comes back if something goes wrong.
            if (_media.Guessing) Hide();
            string? problem = await playing;
            Tell(problem);
            if (problem is not null && !IsVisible) Show();
            // The song plays, and its lyrics are shown.
            if (problem is null) Close();
        }
        catch (Exception ex) { Log.Write("Choosing a song", ex); Tell("That did not work. Try again in a moment."); }
        finally { _busy = false; _list.Opacity = 1; }
    }

    static TextBlock Words(string text, double size, byte strength) => new() { Text = text, FontSize = size, Foreground = new SolidColorBrush(Color.FromArgb(strength, 255, 255, 255)), TextTrimming = TextTrimming.CharacterEllipsis };
    TextBlock Symbol(string glyph, double size) => new() { Text = glyph, FontFamily = (FontFamily)FindResource("IconFont"), FontSize = size, Foreground = Brushes.White };

    Border Cover(BitmapSource? picture, double side)
    {
        var b = new Border { Width = side, Height = side, CornerRadius = new CornerRadius(4) };
        RenderOptions.SetBitmapScalingMode(b, BitmapScalingMode.HighQuality);
        Paint(b, picture, side);
        return b;
    }

    void Paint(Border b, BitmapSource? picture, double side)
    {
        b.Background = picture is null ? new SolidColorBrush(Color.FromRgb(46, 44, 56)) : new ImageBrush(picture) { Stretch = Stretch.UniformToFill };
        if (picture is not null) { b.Child = null; return; }
        var note = Symbol("\uE8D6", side * 0.4);
        (note.Opacity, note.HorizontalAlignment, note.VerticalAlignment) = (0.6, HorizontalAlignment.Center, VerticalAlignment.Center);
        b.Child = note;
    }
}
