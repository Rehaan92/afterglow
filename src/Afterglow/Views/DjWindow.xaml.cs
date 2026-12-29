using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Afterglow.Dj;
using Afterglow.Services;

namespace Afterglow.Views;

/// <summary>A song in a list. What it shows is only worked out for the lines that can be seen.</summary>
class SongLine(DjSong song, Library library) : INotifyPropertyChanged
{
    public DjSong Song => song;
    public string Label => song.Artist.Length > 0 ? $"{song.Title}  \u00B7  {song.Artist}" : song.Title;
    public BitmapSource? Cover => library.CoverOf(song);
    public string Info => song.Problem ?? (song.Facts is not { } f ? "Not measured yet" : $"{(f.HasBeat ? $"{f.Bpm:0} BPM" : "No beat")}  \u00B7  {f.Camelot}  \u00B7  energy {Math.Round(f.Energy * 10)}  \u00B7  {DeckView.Time(f.Duration)}");
    public event PropertyChangedEventHandler? PropertyChanged;
    public void Refresh() => PropertyChanged?.Invoke(this, new(null));
}

sealed class QueueLine(QueueItem item, Library library, int place) : SongLine(item.Song, library)
{
    public QueueItem Item => item;
    public string Reason => place < Picker.Ahead ? $"{place + 1}.  {(item.Locked && item.Reason.Length == 0 ? "your choice" : item.Reason)}" : Info;
    public string LockIcon => item.Locked ? "\uE72E" : "\uE785";
    public string LockTip => item.Locked ? "Stays at this place. Click to let the DJ move it" : "Keep it at this place";
}

/// <summary>The DJ's desk: two decks, the controls between them, the queue and the user's songs.</summary>
public partial class DjWindow : Window
{
    readonly DjMode _dj;
    readonly DjPlayer _player;
    readonly Library _library;
    readonly Settings _settings;
    readonly DeckView[] _decks;
    /// <summary>Volume, bass, middle and treble of deck A, then of deck B.</summary>
    readonly Slider[] _knobs = new Slider[8];
    readonly DispatcherTimer _slow = new() { Interval = TimeSpan.FromMilliseconds(200) }, _search = new() { Interval = TimeSpan.FromMilliseconds(180) };
    readonly List<Action> _ticks = [];
    double _last, _noteAt = double.NegativeInfinity, _libraryAt;
    bool _own, _libraryNew = true, _asking;
    string _note = "";
    List<SongLine> _songs = [];
    IReadOnlyList<DjSong>? _songsOf; string _songsFor = "";

    internal (DeckView A, DeckView B) Decks => (_decks[0], _decks[1]);
    internal Slider[] Knobs => _knobs;
    internal string Note => _note;
    internal int Frames { get; private set; }

    /// <summary>Everything about Spotify; not there without the app around it.</summary>
    internal SpotifyRoom? Room { get; }

    public DjWindow(DjMode dj, Settings settings, Action showLyrics, Action? skipSpotify = null, Action? setUpSpotify = null)
    {
        (_dj, _player, _library, _settings, _showLyrics) = (dj, dj.Player!, dj.Library!, settings, showLyrics);
        InitializeComponent();
        Resources[typeof(ScrollBar)] = FindResource("ThinBar");
        _decks = [new DeckView(_player, 0, this), new DeckView(_player, 1, this)];
        (DeckA.Content, DeckB.Content) = (_decks[0], _decks[1]);
        foreach (var d in _decks) d.Correct += OpenBeat;
        MakeDesk();
        MakeChoices();
        if (dj.Deck is not null)
        {
            Room = new SpotifyRoom(this, dj, settings, () => skipSpotify?.Invoke(), () => setUpSpotify?.Invoke());
            SpotifyRow.Children.Add(Room);
            Choice(RoomBox, [("Spotify", true), ("My own files", false)], () => _spotify, ShowRoom, null);
            dj.Deck.Changed += ShowOther;
            if (dj.Spotify is { } random) random.Changed += ShowOther;
            Closed += (_, _) => { dj.Deck.Changed -= ShowOther; if (dj.Spotify is { } r) r.Changed -= ShowOther; };
        }
        ShowRoom(Room is not null);
        SpotifyText.Text = "Afterglow never records, downloads, mixes or changes the sound of Spotify, and sends nothing from Spotify to an AI. While Spotify plays, DJ Mode only does the pictures: when the song changes, the cover, colours, light and background glide over to the next one. The random DJ under Spotify plays songs and ready-made mashups one after another. For real mixing, add a folder with your own songs.";
        Cross.ValueChanged += (_, _) => { if (!_own) { _player.Mixer.SetCross(Cross.Value); Took(); } };
        VolumeSlider.ValueChanged += (_, _) => { if (!_own) { _player.Volume = VolumeSlider.Value / 100; _settings.Update(); } };
        AdventureSlider.ValueChanged += (_, _) => { if (!_own) Changed(() => _dj.Settings.Adventure = AdventureSlider.Value / 100); };
        SearchBox.TextChanged += (_, _) => { SearchHint.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; _search.Stop(); _search.Start(); };
        _search.Tick += (_, _) => { _search.Stop(); FillLibrary(true); };
        AskBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; OnAsk(this, e); } };
        SetName.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; OnSave(this, e); } };
        QueueList.PreviewMouseMove += OnDragMove;
        QueueList.PreviewMouseLeftButtonUp += OnDrop;
        QueueList.LostMouseCapture += (_, _) => EndDrag();
        DragOver += (_, e) => { e.Effects = Dropped(e).Count > 0 || Links(e) is not null ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
        Drop += (_, e) => { e.Handled = true; if (Links(e) is { } links) Room!.Add(links); foreach (string f in Dropped(e)) AddFolder(f); };
        PreviewKeyDown += OnKey;

        _player.QueueChanged += FillQueue;
        _player.QueueChanged += ShowRules;
        _player.StateChanged += ShowState;
        _player.StateChanged += FillQueue;
        _player.CurrentChanged += FillHistory;
        _library.Changed += LibraryChanged;
        _dj.Changed += ShowOther;
        _dj.Note += Tell;
        _slow.Tick += (_, _) => Slow();
        CompositionTarget.Rendering += Frame;
        Closed += (_, _) =>
        {
            _player.QueueChanged -= FillQueue;
            _player.QueueChanged -= ShowRules;
            _player.StateChanged -= ShowState;
            _player.StateChanged -= FillQueue;
            _player.CurrentChanged -= FillHistory;
            _library.Changed -= LibraryChanged;
            _dj.Changed -= ShowOther;
            _dj.Note -= Tell;
            _slow.Stop();
            _search.Stop();
            CompositionTarget.Rendering -= Frame;
            _player.StopPreview();
        };
        SourceInitialized += (_, _) => Native.DarkFrame(this);
        FillQueue();
        FillHistory();
        FillSets();
        FillLibrary(true);
        ShowOther();
        ShowAi();
        ShowChoices();
        ShowState();
        _slow.Start();
        Slow();
    }

    bool _spotify;
    /// <summary>Either everything about Spotify, or the desk for the user's own files.</summary>
    internal void ShowRoom(bool spotify)
    {
        _spotify = spotify;
        SpotifyRow.Visibility = StatusText.Visibility = Visibility.Visible;
        SpotifyRow.Visibility = spotify ? Visibility.Visible : Visibility.Collapsed;
        StatusText.Visibility = DeckRow.Visibility = ButtonRow.Visibility = ListRow.Visibility = spotify ? Visibility.Collapsed : Visibility.Visible;
        foreach (var t in _ticks) t();
        ShowOther();
    }

    /// <summary>Songs that are dragged here from Spotify come as links.</summary>
    string? Links(DragEventArgs e) => _spotify && e.Data.GetData(DataFormats.UnicodeText) is string text && SongBook.Read(text) is var found && found.Ids.Count + found.Lists > 0 ? text : null;

    static SpotifyCard CardOf(object s) => ((CardLine)((FrameworkElement)s).DataContext).Song;
    void OnCardPick(object s, MouseButtonEventArgs e) => Room!.Pick(CardOf(s));
    void OnCardNext(object s, RoutedEventArgs e) => Room!.PlayNext(CardOf(s));
    void OnCardGone(object s, RoutedEventArgs e) => Room!.Remove(CardOf(s));

    readonly Action _showLyrics;

    /// <summary>On the laptop, so that the lyrics keep the other screen.</summary>
    internal void Place(Settings s)
    {
        if (LyricsWindow.Quiet) { (ShowActivated, ShowInTaskbar, Left, Top) = (false, false, -20000, -20000); return; }
        var roles = Screens.Roles(s);
        var at = (roles.FirstOrDefault(r => r.Role is not (ScreenRole.Stage or ScreenRole.Lyrics) && r.Display.Internal).Display
            ?? roles.FirstOrDefault(r => r.Role is not (ScreenRole.Stage or ScreenRole.Lyrics)).Display) ?? roles.FirstOrDefault().Display;
        if (at is null) { WindowStartupLocation = WindowStartupLocation.CenterScreen; return; }
        SourceInitialized += (_, _) =>
        {
            // Leaves room for the taskbar.
            double w = Math.Min(Width * at.Scale, at.Width * 0.97), h = Math.Min(Height * at.Scale, at.Height - 70 * at.Scale);
            Native.PlaceNormal(this, (int)(at.X + (at.Width - w) / 2), (int)(at.Y + (at.Height - 48 * at.Scale - h) / 2), (int)w, (int)h);
        };
    }

    // ---- the desk ----

    void MakeDesk()
    {
        string[] names = ["Vol", "Low", "Mid", "High"], full = ["volume", "bass", "middle", "treble"];
        for (int i = 0; i < 8; i++)
        {
            int deck = i / 4, what = i % 4;
            var s = new Slider { Style = (Style)FindResource("GlassVolume"), Orientation = Orientation.Vertical, Maximum = 1, SmallChange = 0.05, LargeChange = 0.2, Value = 1, IsMoveToPointEnabled = true, Height = 128, HorizontalAlignment = HorizontalAlignment.Center, ToolTip = $"Deck {"AB"[deck]}: {full[what]}" };
            AutomationProperties.SetName(s, $"Deck {"AB"[deck]} {full[what]}");
            s.ValueChanged += (_, _) =>
            {
                if (_own) return;
                double v = s.Value;
                _player.Mixer.SetKnobs(deck, k => what switch { 0 => k with { Volume = v }, 1 => k with { Low = v }, 2 => k with { Mid = v }, _ => k with { High = v } });
                Took();
            };
            _knobs[i] = s;
            Desk.Children.Add(new StackPanel
            {
                Margin = deck == 0 ? new Thickness(0, 0, what == 3 ? 6 : 0, 0) : new Thickness(what == 0 ? 6 : 0, 0, 0, 0),
                Children = { s, new TextBlock { Text = names[what], FontSize = 11, Foreground = new SolidColorBrush(Color.FromArgb(0xB4, 255, 255, 255)), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) } },
            });
        }
    }

    void Took() { if (!AiButton.IsEnabled) ShowState(); }

    void Frame(object? s, EventArgs e)
    {
        double now = MediaSource.Now(), dt = Math.Clamp(now - _last, 0, 0.1);
        if (dt <= 0 || !IsVisible || _spotify || WindowState == WindowState.Minimized) return;
        _last = now;
        Frames++;
        var m = _player.Audible;
        foreach (var d in _decks) d.Frame(m, dt);
        _own = true;
        // What the user holds in the hand is left alone.
        if (!Cross.IsMouseCaptureWithin && Math.Abs(Cross.Value - m.Cross) > 0.002) Cross.Value = m.Cross;
        for (int i = 0; i < 8; i++)
        {
            var k = m.Of(i / 4);
            double v = (i % 4) switch { 0 => k.Volume, 1 => k.Low, 2 => k.Mid, _ => k.High };
            if (!_knobs[i].IsMouseCaptureWithin && Math.Abs(_knobs[i].Value - v) > 0.004) _knobs[i].Value = v;
        }
        _own = false;
    }

    void Slow()
    {
        if (!IsVisible && IsLoaded) return;
        if (_spotify) { Room!.Tick(); return; }
        var m = _player.Audible;
        foreach (var d in _decks) d.Words(m);
        ShowState();
        if (_libraryNew && MediaSource.Now() - _libraryAt > 0.4) FillLibrary(false);
    }

    void ShowState()
    {
        bool playing = _player.Playing, any = _player.Current is not null, manual = _player.Mixer.Manual;
        PlayButton.Content = playing ? "Pause" : "Play";
        MixButton.IsEnabled = SkipButton.IsEnabled = any;
        ChangeButton.IsEnabled = _player.Queue.Count > 1 || _player.Queue.Count == 1 && _dj.Settings.Mode == PickMode.Endless;
        UndoButton.IsEnabled = _player.CanUndo;
        PreviewButton.IsEnabled = any && (_player.Previewing || _player.NextUp is not null && !_player.Mixing);
        PreviewButton.Content = _player.Previewing ? "Stop preview" : "Preview";
        AiButton.Content = manual ? "AI On" : "AI is mixing";
        AiButton.IsEnabled = manual;
        (AiButton.Background, AiButton.Foreground) = manual ? (Brushes.White, new SolidColorBrush(Color.FromRgb(0x13, 0x12, 0x19))) : (new SolidColorBrush(Color.FromArgb(0x26, 255, 255, 255)), Brushes.White);
        _own = true;
        if (!VolumeSlider.IsMouseCaptureWithin) VolumeSlider.Value = _player.Volume * 100;
        _own = false;
        string text = MediaSource.Now() - _noteAt < 9 ? _note : _player.Trouble is { } trouble ? trouble : Status(manual);
        if (StatusText.Text != text) (StatusText.Text, StatusText.ToolTip) = (text, text);
    }

    string Status(bool manual)
    {
        if (_player.Previewing) return "Preview: only the transition. The set waits.";
        if (manual) return "You have the controls. Press AI On to give them back.";
        if (_player.Mixer.Running is { } r && !r.ByUser) return $"{r.Kind.Name()} into \u201C{r.To.Song.Title}\u201D";
        if (_player.Current is null) return _player.Loading ? "Getting the first song ready\u2026" : "";
        if (!_player.Playing) return "Paused";
        if (_player.Mixer.Armed is { ByUser: false } p)
        {
            var m = _player.Audible;
            double left = (p.StartA - m.Position(_player.CurrentDeck)) / Math.Max(0.5, m.Rate(_player.CurrentDeck));
            return $"{p.Kind.Name()} into \u201C{p.To.Song.Title}\u201D in {DeckView.Time(Math.Max(0, left))}";
        }
        return _player.Queue.Count == 0 ? "This is the last song. Add more to the queue." : "Getting the next song ready\u2026";
    }

    void Tell(string text) { (_note, _noteAt) = (text, MediaSource.Now()); ShowState(); }

    void ShowOther()
    {
        OnBox.IsChecked = _dj.On;
        OtherBar.Visibility = _dj.Other is not null && !_spotify ? Visibility.Visible : Visibility.Collapsed;
        OtherText.Text = _dj.Other is not { } who ? "" : who == "Spotify" && (_dj.Spotify is { On: true } || _dj.Deck is { On: true }) ? "The DJ is playing on Spotify. Press Play here to pause it and start a set with your own songs." : $"{who} is playing. Afterglow never records, mixes or changes its sound, so DJ Mode only shows the visual transition when the song changes. Press Play here to pause {(who == "Spotify" ? "Spotify" : "it")} and start your own set.";
    }

    void OnMode(object s, RoutedEventArgs e) => _dj.Turn(OnBox.IsChecked == true);
    void OnLyrics(object s, RoutedEventArgs e) => _showLyrics();
    void OnPlay(object s, RoutedEventArgs e) { _dj.Turn(true); _player.PlayPause(); }
    void OnMix(object s, RoutedEventArgs e) => _player.MixNow();
    void OnSkip(object s, RoutedEventArgs e) => _player.Skip();
    void OnChange(object s, RoutedEventArgs e) => _player.ChangeNext();
    void OnUndo(object s, RoutedEventArgs e) => _player.UndoPick();
    void OnMore(object s, RoutedEventArgs e) { _player.MoreEnergy(); Tell("The next songs get more energy."); }
    void OnLess(object s, RoutedEventArgs e) { _player.LessEnergy(); Tell("The next songs get calmer."); }
    void OnPreview(object s, RoutedEventArgs e) => _player.Preview();
    void OnAi(object s, RoutedEventArgs e) => _player.AiOn();

    void OnKey(object s, KeyEventArgs e)
    {
        if (BeatPanel.Visibility == Visibility.Visible)
        {
            if (e.Key == Key.Escape) { BeatPanel.Visibility = Visibility.Collapsed; e.Handled = true; }
            // The space bar is the easiest thing to tap on.
            else if (e.Key == Key.Space && !BeatBox.IsKeyboardFocused) { if (!e.IsRepeat) OnTap(this, e); e.Handled = true; }
            return;
        }
        if (_spotify && e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control && (Keyboard.FocusedElement is not TextBox || Room!.WouldTake())) { Room!.Paste(); e.Handled = true; return; }
        if (e.Key != Key.Space || Keyboard.FocusedElement is TextBox or PasswordBox or ButtonBase) return;
        if (_spotify) _dj.PlayPause(); else _player.PlayPause();
        e.Handled = true;
    }

    // ---- choices ----

    void MakeChoices()
    {
        var s = _dj.Settings;
        Choice(ModeBox, Enum.GetValues<PickMode>().Select(v => (v.Name(), v)), () => s.Mode, v => s.Mode = v, null, ["The DJ chooses the best order", "The DJ only does the transitions", "Adds songs from your library when the queue is nearly empty"]);
        Choice(MoodBox, new[] { Mood.Chill, Mood.Party, Mood.Workout, Mood.LateNight, Mood.Focus, Mood.Surprise }.Select(v => (v.Name(), v)), () => s.Mood, v => s.Mood = v);
        Choice(PlanBox, Enum.GetValues<EnergyPlan>().Select(v => (v.Name(), v)), () => s.Plan, v => s.Plan = v);
        Choice(KindBox, Enum.GetValues<TransitionKind>().Select(v => (v == TransitionKind.Auto ? "Auto (best fit)" : v.Name(), v)), () => s.Transition, v => s.Transition = v, false);
        Choice(BeatsBox, new[] { 4, 8, 16, 32 }.Select(v => (v.ToString(), v)), () => s.Beats, v => s.Beats = v, false);
        Choice(LengthBox, [("Full songs", false), ("Highlights", true)], () => s.Highlights, v => s.Highlights = v, false);
        Choice(Tabs, [("Library", 0), ("Sets", 1), ("History", 2), ("Ask", 3)], () => _tab, v => { _tab = v; ShowTab(); }, null);
        foreach (string idea in new[] { "Make it calmer", "Party songs, no slow songs", "Build up for 20 minutes, then slow down", "More like this song", "What can I say?" })
        {
            var b = new Button { Style = (Style)FindResource("GlassButton"), Content = idea, Height = 26, FontSize = 12, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(0, 0, 6, 6) };
            b.Click += (_, _) => { AskBox.Text = idea; OnAsk(this, new()); };
            AskIdeas.Children.Add(b);
        }
        if (!Voice.Available) { VoiceBox.IsEnabled = false; VoiceText.Text = "DJ voice: Windows has no voice installed on this PC"; }
    }
    int _tab;

    /// <param name="order">Whether the songs are put in a new order as well.</param>
    void Choice<T>(Panel box, IEnumerable<(string Name, T Value)> all, Func<T> get, Action<T> set, bool? order = true, string[]? tips = null)
    {
        int i = 0;
        foreach (var (name, value) in all)
        {
            var b = new RadioButton { Style = (Style)FindResource("Segment"), Content = name, GroupName = box.Name, FontSize = 12, ToolTip = tips?[i++] };
            b.Click += (_, _) => { if (order is null) set(value); else Changed(() => set(value), order.Value); };
            _ticks.Add(() => b.IsChecked = Equals(get(), value));
            box.Children.Add(b);
        }
    }

    void Changed(Action change, bool order = false)
    {
        change();
        _player.SettingsChanged(order);
        _settings.Update();
        ShowChoices();
    }

    void ShowChoices()
    {
        foreach (var t in _ticks) t();
        _own = true;
        AdventureSlider.Value = _dj.Settings.Adventure * 100;
        VoiceBox.IsChecked = _dj.Settings.Voice;
        AiBox.IsChecked = _dj.Settings.SmartAi;
        _own = false;
        HintQueue();
    }

    void OnVoice(object s, RoutedEventArgs e) => Changed(() => _dj.Settings.Voice = VoiceBox.IsChecked == true);

    void ShowTab()
    {
        foreach (var (page, n) in new (UIElement, int)[] { (LibraryPage, 0), (SetsPage, 1), (HistoryPage, 2), (AiPage, 3) }) page.Visibility = n == _tab ? Visibility.Visible : Visibility.Collapsed;
        if (_tab == 1) FillSets();
        ShowChoices();
    }
    internal void Go(int tab) { _tab = tab; ShowTab(); }

    // ---- the queue ----

    void FillQueue()
    {
        // While a song is being dragged the list stays as it is.
        if (_drag is not null) { _late = true; return; }
        var old = (QueueList.Template?.FindName("Scroll", QueueList) as ScrollViewer)?.VerticalOffset ?? 0;
        QueueList.ItemsSource = _player.Queue.Select((q, i) => new QueueLine(q, _library, i)).ToList();
        if (old > 0) (QueueList.Template!.FindName("Scroll", QueueList) as ScrollViewer)!.ScrollToVerticalOffset(old);
        QueueHead.Text = _player.Queue.Count switch { 0 => "Next up", 1 => "Next up: 1 song", var n => $"Next up: {n} songs" };
        ClearButton.IsEnabled = _player.Queue.Count > 0;

        HintQueue();
        ShowState();
    }

    void HintQueue()
    {
        QueueHint.Visibility = _player.Queue.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        QueueHint.Text = _library.Folders.Count == 0 && _library.Songs.Count == 0 ? "Songs that the DJ mixes come from your own folders (MP3, M4A, FLAC or WAV). Add one on the right, under Library." + (Room is null ? "" : " For Spotify, press Spotify at the top.")
            : _dj.Settings.Mode == PickMode.Endless ? "Press Play. The DJ takes songs from your library." : "Add songs with the + in your library, or choose Endless and let the DJ find them.";
    }

    static QueueItem ItemOf(object s) => ((QueueLine)((FrameworkElement)s).DataContext).Item;
    void OnQueueNext(object s, RoutedEventArgs e) => _player.PlayNext(ItemOf(s).Song);
    void OnQueueLock(object s, RoutedEventArgs e) { var q = ItemOf(s); _player.Lock(q, !q.Locked); }
    void OnQueueRemove(object s, RoutedEventArgs e) => _player.Remove(ItemOf(s));
    void OnClear(object s, RoutedEventArgs e) => _player.Clear();

    QueueItem? _drag;
    bool _late;
    int _to;

    void OnGrip(object s, MouseButtonEventArgs e)
    {
        e.Handled = true;
        StartDrag(ItemOf(s));
        QueueList.CaptureMouse();
    }
    internal void StartDrag(QueueItem item) => (_drag, _to) = (item, -1);

    void OnDragMove(object s, MouseEventArgs e) { if (_drag is not null) DragTo(e.GetPosition(QueueList).Y); }

    /// <summary>Finds the gap between two songs that is nearest.</summary>
    internal void DragTo(double y)
    {
        double line = 0;
        _to = 0;
        for (int i = 0; i < QueueList.Items.Count; i++)
        {
            if (QueueList.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement row || !row.IsVisible) continue;
            double top = row.TranslatePoint(default, QueueList).Y;
            if (y > top + row.ActualHeight / 2) (_to, line) = (i + 1, top + row.ActualHeight); else if (_to == i) { line = top; break; }
        }
        DropLine.Visibility = Visibility.Visible;
        DropLine.Margin = new Thickness(4, Math.Clamp(line - 1.5, 0, Math.Max(0, QueueList.ActualHeight - 3)), 12, 0);
        // Near an end the list moves on.
        if (QueueList.Template?.FindName("Scroll", QueueList) is ScrollViewer v) { if (y < 24) v.ScrollToVerticalOffset(v.VerticalOffset - 8); else if (y > QueueList.ActualHeight - 24) v.ScrollToVerticalOffset(v.VerticalOffset + 8); }
    }

    void OnDrop(object s, MouseButtonEventArgs e)
    {
        if (_drag is null) return;
        e.Handled = true;
        LetGo();
    }
    internal void LetGo()
    {
        var (item, to) = (_drag, _to);
        EndDrag();
        if (item is null || to < 0) return;
        int from = _player.Queue.ToList().IndexOf(item);
        if (from < 0) return;
        if (to > from) to--;
        if (to != from) _player.Move(item, to);
    }

    void EndDrag()
    {
        if (_drag is null) return;
        _drag = null;
        DropLine.Visibility = Visibility.Collapsed;
        if (QueueList.IsMouseCaptured) QueueList.ReleaseMouseCapture();
        if (_late) { _late = false; FillQueue(); }
    }

    // ---- the library ----

    void LibraryChanged() => _libraryNew = true;

    void FillLibrary(bool again)
    {
        (_libraryNew, _libraryAt) = (false, MediaSource.Now());
        string words = SearchBox.Text.Trim();
        if (again || _songsOf != _library.Songs || _songsFor != words)
        {
            (_songsOf, _songsFor) = (_library.Songs, words);
            var parts = words.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            bool Fits(DjSong s) => parts.All(p => s.Title.Contains(p, StringComparison.CurrentCultureIgnoreCase) || s.Artist.Contains(p, StringComparison.CurrentCultureIgnoreCase) || s.Album.Contains(p, StringComparison.CurrentCultureIgnoreCase));
            _songs = [.. _library.Songs.Where(Fits).Select(s => new SongLine(s, _library))];
            SongList.ItemsSource = _songs;
        }
        else foreach (var l in _songs) l.Refresh();
        foreach (var l in QueueList.Items.OfType<SongLine>()) l.Refresh();
        if (FolderList.ItemsSource is not IReadOnlyList<string> there || !there.SequenceEqual(_library.Folders)) { FolderList.ItemsSource = _library.Folders.ToList(); HintQueue(); }
        int all = _library.Songs.Count, waiting = _library.Waiting;
        LibraryText.Text = _library.Looking ? "Looking for songs\u2026" : all == 0 ? _library.Folders.Count == 0 ? "Your songs stay where they are. Afterglow only reads them." : "No MP3, M4A, FLAC or WAV songs in there."
            : waiting > 0 ? $"{all} songs. Measuring speed and key: {all - waiting} of {all} done" : words.Length > 0 ? $"{_songs.Count} of {all} songs" : $"{all} songs, all measured";
        AllButton.IsEnabled = _songs.Count > 0;
    }

    static DjSong SongOf(object s) => ((SongLine)((FrameworkElement)s).DataContext).Song;
    void OnSongNext(object s, RoutedEventArgs e) { _player.PlayNext(SongOf(s)); Tell($"\u201C{SongOf(s).Title}\u201D plays next."); }
    void OnSongAdd(object s, RoutedEventArgs e) => _player.Add([SongOf(s)]);
    void OnAll(object s, RoutedEventArgs e) => _player.Add(_songs.Select(l => l.Song).Where(x => x.Problem is null));

    void OnFolder(object s, RoutedEventArgs e)
    {
        var ask = new Microsoft.Win32.OpenFolderDialog { Title = "Choose a folder with your own songs", Multiselect = true };
        if (ask.ShowDialog(this) == true) foreach (string f in ask.FolderNames) AddFolder(f);
    }
    void OnFolderGone(object s, RoutedEventArgs e) => _library.RemoveFolder((string)((FrameworkElement)s).DataContext);

    async void AddFolder(string folder)
    {
        try { await _library.AddFolderAsync(folder); HintQueue(); }
        catch (Exception ex) { Log.Write("Music folder", ex); Tell("This folder can't be read."); }
    }

    static List<string> Dropped(DragEventArgs e) => e.Data.GetData(DataFormats.FileDrop) is string[] files ? [.. files.Where(Directory.Exists)] : [];

    // ---- sets and history ----

    void FillSets() => SetList.ItemsSource = _player.SavedSets();
    void OnSave(object s, RoutedEventArgs e)
    {
        if (_player.Queue.Count == 0 && _player.Current is null) { Tell("There is nothing to save yet."); return; }
        string name = SetName.Text.Trim();
        name = _player.SaveSet(name.Length > 0 ? name : $"Set of {DateTime.Now:d MMMM}");
        SetName.Clear();
        SetList.ItemsSource = _player.SavedSets().Prepend(name).Distinct().ToList();
        Tell($"Saved as \u201C{name}\u201D.");
    }
    void OnSetLoad(object s, RoutedEventArgs e)
    {
        string name = (string)((FrameworkElement)s).DataContext;
        if (_player.LoadSet(name)) { _settings.Update(); ShowChoices(); if (MediaSource.Now() - _noteAt > 1) Tell($"\u201C{name}\u201D is in the queue."); } else Tell("This set can't be read.");
    }
    void OnSetGone(object s, RoutedEventArgs e)
    {
        // The first click only asks.
        var b = (Button)s;
        if (b.Tag as string != "sure") { (b.Tag, b.Background, b.ToolTip) = ("sure", new SolidColorBrush(Color.FromRgb(0xC2, 0x3B, 0x3B)), "Click once more to delete it"); Tell("Click the bin once more to delete this set."); return; }
        _player.DeleteSet((string)b.DataContext);
        FillSets();
    }

    void FillHistory() => HistoryList.ItemsSource = _player.History.Reverse().Take(500).Select(h => new { Label = h.Artist.Length > 0 ? $"{h.Title}  \u00B7  {h.Artist}" : h.Title, Info = $"{h.When:g}  \u00B7  {h.How}" }).ToList();
    void OnHistoryClear(object s, RoutedEventArgs e) { _player.ClearHistory(); FillHistory(); }

    // ---- requests in words ----

    void ShowRules()
    {
        string text = _player.Rules.Text;
        RulesRow.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        RulesText.Text = "From now on: " + text;
    }
    void OnRulesGone(object s, RoutedEventArgs e) { _player.Forget(); AskText.Text = "The DJ chooses freely again."; }

    void OnAiBox(object s, RoutedEventArgs e) { _dj.Settings.SmartAi = AiBox.IsChecked == true; _settings.Update(); ShowAi(); }

    internal void ShowAi()
    {
        AiPart.Visibility = _dj.Settings.SmartAi ? Visibility.Visible : Visibility.Collapsed;
        KeyRow.Visibility = _dj.Ai.HasKey ? Visibility.Collapsed : Visibility.Visible;
        KeyThere.Visibility = _dj.Ai.HasKey ? Visibility.Visible : Visibility.Collapsed;
        KeyText.Text = _dj.Ai.HasKey ? "" : "You make a key at platform.claude.com, under API keys. Paste it only here.";
        AskButton.IsEnabled = !_asking;
    }

    void OnKeySave(object s, RoutedEventArgs e)
    {
        string? problem = _dj.Ai.SetKey(KeyBox.Password);
        if (_dj.Ai.HasKey) KeyBox.Clear();
        ShowAi();
        if (problem is not null) KeyText.Text = problem;
    }
    void OnKeyGone(object s, RoutedEventArgs e) { _dj.Ai.Forget(); ShowAi(); }

    internal async void OnAsk(object s, RoutedEventArgs e)
    {
        string wish = AskBox.Text.Trim();
        if (wish.Length == 0 || _asking) return;
        _asking = true;
        ShowAi();
        AskText.Text = _dj.Settings.SmartAi && _dj.Ai.HasKey ? "Thinking\u2026 the music goes on." : "";
        try
        {
            string said = await _dj.AskAsync(wish);
            AskText.Text = said;
            AskBox.Clear();
        }
        catch (Exception ex) { Log.Write("Smart AI", ex); AskText.Text = "That did not work. The DJ goes on by itself."; }
        _asking = false;
        ShowAi();
        ShowChoices();
    }

    // ---- a wrong speed ----

    DeckView? _beatDeck;
    LoadedSong? _beatSong;
    readonly List<double> _taps = [];
    double? _tapped;
    bool _tapHeard;

    internal void OpenBeat(DeckView deck)
    {
        if (deck.Song is not { } song) return;
        (_beatDeck, _beatSong, _tapped) = (deck, song, null);
        _taps.Clear();
        BeatSong.Text = song.Song.Label;
        BeatBox.Text = song.Facts.HasBeat ? song.Facts.Bpm.ToString("0.0") : "";
        TapText.Text = "Tap along at least 8 times, here or with the space bar. Begin on the first beat of a bar.";
        BeatPanel.Visibility = Visibility.Visible;
        TapButton.Focus();
    }

    static bool Number(string text, out double bpm) => double.TryParse(text.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture, out bpm) && bpm is >= 40 and <= 240;

    void Times(double by)
    {
        if (!Number(BeatBox.Text, out double bpm) || bpm * by is < 40 or > 240) return;
        BeatBox.Text = (bpm * by).ToString("0.0");
    }
    void OnHalf(object s, RoutedEventArgs e) => Times(0.5);
    void OnDouble(object s, RoutedEventArgs e) => Times(2);
    void OnBeatCancel(object s, RoutedEventArgs e) => BeatPanel.Visibility = Visibility.Collapsed;

    void OnTap(object s, RoutedEventArgs e)
    {
        var m = _player.Audible;
        int deck = _beatDeck == _decks[0] ? 0 : 1;
        // Times of the song while it is heard, otherwise only the speed can be tapped.
        bool heard = m.Playing(deck) && !m.Paused && _player.Mixer.Song(deck) == _beatSong;
        Tap(heard ? m.Position(deck) : MediaSource.Now(), heard);
    }

    internal void Tap(double at, bool heard)
    {
        if (_taps.Count > 0 && (at - _taps[^1] is < 0 or > 2.5 || heard != _tapHeard)) _taps.Clear();
        _tapHeard = heard;
        _taps.Add(at);
        int n = _taps.Count;
        if (n < 4) { TapText.Text = $"{n}\u2026"; return; }
        // The straight line that fits all taps best: its slope is the length of a beat.
        double x = (n - 1) / 2.0, y = _taps.Average(), up = 0, wide = 0;
        for (int i = 0; i < n; i++) { up += (i - x) * (_taps[i] - y); wide += (i - x) * (i - x); }
        double beat = up / wide, bpm = 60 / beat;
        if (bpm is < 40 or > 240) { TapText.Text = "Tap once for each beat."; return; }
        _tapped = heard ? y - x * beat : null;
        BeatBox.Text = bpm.ToString("0.0");
        TapText.Text = n < 8 ? $"{n} taps: {bpm:0.0} BPM. Go on\u2026" : $"{n} taps: {bpm:0.0} BPM. Press Save if that looks right.";
    }

    void OnBeatSave(object s, RoutedEventArgs e)
    {
        if (_beatSong is not { } song || !Number(BeatBox.Text, out double bpm)) { TapText.Text = "Enter a number between 40 and 240."; return; }
        var facts = song.Facts.Copy();
        double first = facts.Beats.Length > 0 ? facts.Beats[0] : facts.FirstBeat;
        if (_tapped is { } t)
        {
            // From the tapped beat back to the beginning, in whole bars of four phrases.
            double bar = 16 * 60 / bpm;
            first = t - Math.Floor((t - facts.Start) / bar) * bar;
        }
        facts.SetBeat(bpm, first);
        _library.SetFacts(song.Song, facts);
        BeatPanel.Visibility = Visibility.Collapsed;
        Tell($"\u201C{song.Song.Title}\u201D now has {bpm:0.0} BPM.");
    }

    void OnBeatAgain(object s, RoutedEventArgs e)
    {
        if (_beatSong is { } song) _library.TryAgain(song.Song);
        BeatPanel.Visibility = Visibility.Collapsed;
        Tell("Measuring this song again.");
    }
}
