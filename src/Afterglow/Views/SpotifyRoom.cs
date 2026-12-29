using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Afterglow.Dj;
using Afterglow.Services;

namespace Afterglow.Views;

/// <summary>A song of a set in the list.</summary>
sealed class CardLine(SpotifyCard song, SongBook book, int place)
{
    public SpotifyCard Song => song;
    public string Label => song.Known ? $"{song.Title}  \u00B7  {song.Artist}" : $"Song {place}";
    public BitmapSource? Cover => book.CoverOf(song);
    public string Info => string.Join("  \u00B7  ", Facts(song).DefaultIfEmpty(song.Known ? "Not rated yet" : "Gets its name when it first plays"));
    internal static IEnumerable<string> Facts(SpotifyCard s)
    {
        if (s.Rating > 0) yield return new string('\u2605', s.Rating);
        foreach (var t in SpotifyBrain.All) if ((s.Vibes & t) != 0) yield return t.Name();
        if (s.Energy > 0) yield return $"energy {s.Energy}";
    }
}

/// <summary>Stars, mood and energy of one song.</summary>
sealed class SongMarks : StackPanel
{
    readonly Func<SpotifyCard?> _song;
    internal Button[] Stars { get; } = new Button[5];
    internal Dictionary<Vibe, ToggleButton> Moods { get; } = [];
    internal ToggleButton[] Energy { get; } = new ToggleButton[5];

    /// <param name="changed">After every click.</param>
    public SongMarks(Window from, Func<SpotifyCard?> song, Action changed)
    {
        _song = song;
        void Do(Action<SpotifyCard> what) { if (_song() is { } s) { what(s); changed(); } Show(); }
        TextBlock Name(string text) => new() { Style = (Style)from.FindResource("Small"), Text = text, Width = 52, VerticalAlignment = VerticalAlignment.Center };
        var stars = new StackPanel { Orientation = Orientation.Horizontal, Height = 32, Children = { Name("Stars") } };
        for (int i = 0; i < 5; i++)
        {
            int n = i + 1;
            var b = Stars[i] = new Button { Style = (Style)from.FindResource("Tiny"), Width = 30, Height = 30, FontSize = 14, Margin = new Thickness(0, 0, 4, 0), ToolTip = n == 1 ? "1 star: the DJ leaves it out" : $"{n} stars" };
            AutomationProperties.SetName(b, $"{n} stars");
            // The same star again takes the stars away.
            b.Click += (_, _) => Do(s => s.Rating = s.Rating == n ? 0 : n);
            stars.Children.Add(b);
        }
        ToggleButton Chip(string text, Action<SpotifyCard> act, double wide = double.NaN)
        {
            var b = new ToggleButton { Style = (Style)from.FindResource("Chip"), Content = text, Width = wide, Margin = new Thickness(0, 0, 5, 0) };
            b.Click += (_, _) => Do(act);
            return b;
        }
        var moods = new StackPanel { Orientation = Orientation.Horizontal, Height = 34, Children = { Name("Mood") } };
        foreach (var t in SpotifyBrain.All) moods.Children.Add(Moods[t] = Chip(t.Name(), s => s.Vibes ^= t));
        var energy = new StackPanel { Orientation = Orientation.Horizontal, Height = 34, Children = { Name("Energy") } };
        for (int i = 0; i < 5; i++)
        {
            int n = i + 1;
            energy.Children.Add(Energy[i] = Chip(n.ToString(), s => s.Energy = s.Energy == n ? 0 : n, 38));
            AutomationProperties.SetName(Energy[i], $"Energy {n}");
        }
        energy.Children.Add(new TextBlock { Style = (Style)from.FindResource("Small"), Text = "1 calm, 5 wild", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) });
        Children.Add(stars); Children.Add(moods); Children.Add(energy);
    }

    public void Show()
    {
        var s = _song();
        IsEnabled = s is not null;
        Opacity = s is null ? 0.4 : 1;
        for (int i = 0; i < 5; i++)
        {
            Stars[i].Content = s?.Rating > i ? "\uE735" : "\uE734";
            Energy[i].IsChecked = s?.Energy == i + 1;
        }
        foreach (var (t, b) in Moods) b.IsChecked = s is not null && (s.Vibes & t) != 0;
    }
}

/// <summary>The whole song as a line, with its key part and the place where it plays.</summary>
sealed class PartBar : FrameworkElement
{
    double _from, _to, _at;
    public PartBar() => Height = 8;
    public void Show(double from, double to, double at) { if ((from, to, at) == (_from, _to, _at)) return; (_from, _to, _at) = (from, to, at); InvalidateVisual(); }
    protected override void OnRender(DrawingContext dc)
    {
        void Part(double a, double b, byte strength) { double w = ActualWidth; if (b > a) dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(strength, 255, 255, 255)), null, new Rect(a * w, 0, Math.Max(4, (b - a) * w), ActualHeight), 4, 4); }
        Part(0, 1, 0x20); Part(_from, _to, 0x50); Part(_from, Math.Clamp(_at, _from, _to), 0xF0);
    }
}

/// <summary>Everything about Spotify in the DJ window: sets of links, the user's own queue, and the random mix.</summary>
sealed class SpotifyRoom : Grid
{
    readonly Window _from;
    readonly DjMode _dj;
    readonly SpotifyDeck _deck;
    readonly SongBook _book;
    readonly Settings _settings;
    readonly List<Action> _ticks = [];
    readonly Border _cover = new() { Width = 116, Height = 116, CornerRadius = new CornerRadius(12) };
    readonly TextBlock _title = new() { FontSize = 22, FontWeight = FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis }, _artist = new() { FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 0) };
    readonly TextBlock _say, _why, _nextHead, _nextHint, _result, _count, _picked, _steps;
    /// <summary>The last paste brought no songs, so the steps are shown again.</summary>
    bool _lost;
    readonly StackPanel _next = new(), _pickPart, _tools;
    readonly WrapPanel _sets = new();
    readonly ListBox _list;
    readonly PartBar _bar = new() { Margin = new Thickness(0, 10, 0, 0) };
    readonly Grid _lower = new(), _random = new() { Visibility = Visibility.Collapsed };
    readonly Border _now;
    SpotifyCard? _pick;
    (SpotifySet?, int, int) _listed;
    IReadOnlyList<SpotifyPick>? _shown;
    double _deleteAt = double.NegativeInfinity;
    int _version;

    /// <summary>0 my sets, 1 my queue, 2 the random mix.</summary>
    internal int Kind { get; private set; } = 1;
    internal Button Start { get; }
    internal Button Skip { get; }
    internal Button Other { get; }
    internal Button Here { get; }
    internal Button PasteButton { get; }
    internal Button NewSet { get; }
    internal Button DeleteSet { get; }
    internal TextBox SetName { get; }
    internal SongMarks NowMarks { get; }
    internal SongMarks PickMarks { get; }
    internal SpotifyPage? Radio { get; }
    internal Dictionary<string, RadioButton> Choices { get; } = [];
    internal ListBox List => _list;
    internal string Said => _say.Text;
    internal string Result => _result.Text;
    internal string Title_ => _title.Text;
    internal int Rows => _next.Children.Count;
    /// <summary>The set that is open here.</summary>
    internal SpotifySet? Set { get; private set; }
    /// <summary>What is on the clipboard. Only read when the user presses Paste.</summary>
    internal Func<string> Clip { get; set; } = () =>
    {
        // Another program can hold it for a moment.
        for (int i = 0; ; i++) try { return Clipboard.ContainsText() ? Clipboard.GetText() : ""; } catch (COMException) when (i < 4) { Thread.Sleep(40); }
    };

    public SpotifyRoom(Window from, DjMode dj, Settings settings, Action skipRandom, Action setUp)
    {
        (_from, _dj, _deck, _book, _settings) = (from, dj, dj.Deck!, dj.Deck!.Book, settings);
        Set = _book.Set(settings.Dj.SpotifySet) ?? _book.Sets.FirstOrDefault();
        RowDefinitions.Add(new() { Height = GridLength.Auto }); RowDefinitions.Add(new() { Height = GridLength.Auto }); RowDefinitions.Add(new());

        // ---- what to play from ----
        var kinds = new UniformGrid { Rows = 1, Width = dj.Spotify is null ? 340 : 510, HorizontalAlignment = HorizontalAlignment.Left };
        Pick3(kinds, "Kind", [("Follow my Spotify queue", 1), ("My sets", 0), .. dj.Spotify is null ? Array.Empty<(string, int)>() : [("Random mix", 2)]], () => Kind, Go);
        kinds.Margin = new Thickness(0, 0, 0, 12);
        Children.Add(kinds);

        // ---- now ----
        _say = Text("Small", ""); _say.FontSize = 13; _say.Margin = new Thickness(0, 8, 0, 0);
        AutomationProperties.SetLiveSetting(_say, AutomationLiveSetting.Polite);
        _why = Text("Small", ""); _why.Margin = new Thickness(0, 3, 0, 0);
        NowMarks = new SongMarks(from, () => _deck.Current?.Song, Marked) { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(24, 0, 8, 0) };
        DockPanel.SetDock(_cover, Dock.Left); DockPanel.SetDock(NowMarks, Dock.Right);
        RenderOptions.SetBitmapScalingMode(_cover, BitmapScalingMode.HighQuality);
        Start = Push("Start", OnStart); Skip = Push("Skip", _deck.Skip); Other = Push("Change next song", _deck.ChangeNext); Here = Push("Key part starts here", () => { _deck.KeyHere(); Say("Saved. From now on the DJ starts this song here."); });
        (Start.MinWidth, Start.Background, Start.Foreground) = (120, new SolidColorBrush(Color.FromArgb(0xF0, 255, 255, 255)), new SolidColorBrush(Color.FromRgb(0x13, 0x12, 0x19)));
        Skip.ToolTip = "To the next song now (Ctrl+Alt+N)";
        Here.ToolTip = "When the best part of this song begins, press this. The DJ remembers it.";
        _now = Card(new StackPanel
        {
            Children =
            {
                new DockPanel { Children = { _cover, NowMarks, new StackPanel { Margin = new Thickness(18, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Children = { _title, _artist, _why, _bar, _say } } } },
                new WrapPanel { Margin = new Thickness(0, 12, 0, 0), Children = { Start, Skip, Other, Here } },
            },
        });
        _now.Padding = new Thickness(14, 14, 10, 12); _now.Margin = new Thickness(0, 0, 0, 12);
        SetRow(_now, 1);
        Children.Add(_now);

        // ---- below ----
        SetRow(_lower, 2); SetRow(_random, 1); SetRowSpan(_random, 2);
        foreach (double w in new[] { 1.0, 0, 1.25 }) _lower.ColumnDefinitions.Add(new() { Width = w == 0 ? new GridLength(330) : new GridLength(w, GridUnitType.Star) });
        _nextHead = Text("Head", "Next up"); _nextHead.Margin = new Thickness(0, 0, 0, 6);
        _nextHint = Text("Small", ""); _nextHint.FontSize = 13;
        Put(_lower, Card(Scroll(new StackPanel { Margin = new Thickness(0, 0, 8, 0), Children = { _nextHead, _nextHint, _next } })), 0);

        var length = new UniformGrid { Columns = 4 };
        Pick3(length, "Length", [("30 s", 30), ("45 s", 45), ("75 s", 75), ("All", 0)], () => settings.Dj.KeySeconds, v => Change(() => settings.Dj.KeySeconds = v, _deck.LengthChanged));
        var mood = new UniformGrid { Columns = 3 };
        Pick3(mood, "Mood", [("Time of day", Vibe.None), .. SpotifyBrain.All.Select(t => (t.Name(), t))], () => settings.Dj.SpotifyMood, v => Change(() => settings.Dj.SpotifyMood = v, _deck.Rethink));
        var hops = new UniformGrid { Columns = 2 };
        Pick3(hops, "Hop", [(HopKind.Auto.Name(), HopKind.Auto), .. Hops.Real.Select(k => (k.Name(), k))], () => settings.Dj.Hop, v => Change(() => settings.Dj.Hop = v, null));
        var middle = Card(Scroll(new StackPanel
        {
            Margin = new Thickness(0, 0, 8, 0),
            Children =
            {
                Text("Head", "How the DJ works"), Text("Part", "How much of each song"), length, Text("Part", "What kind of songs"), mood, Text("Part", "Transition"), hops,
                Text("Small", "Spotify plays all the music itself. The DJ only presses play, pause, next and jump, and never records or mixes a song, so there is a short silence between two songs. Your ratings stay on this PC.", 16),
            },
        }));
        middle.Margin = new Thickness(12, 0, 12, 0);
        Put(_lower, middle, 1);

        // ---- the set ----
        SetName = new TextBox { Style = (Style)from.FindResource("GlassBox"), Height = 32, MaxLength = 40 };
        AutomationProperties.SetName(SetName, "Name of a new set");
        var hint = new TextBlock { Text = "Name of a new set, such as Party", Foreground = new SolidColorBrush(Color.FromArgb(0x80, 255, 255, 255)), FontSize = 13, Margin = new Thickness(11, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        SetName.TextChanged += (_, _) => { hint.Visibility = SetName.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; NewSet!.IsEnabled = SetName.Text.Trim().Length > 0; };
        SetName.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; OnNew(); } };
        NewSet = Push("Make set", OnNew, "GlassButton", 32); NewSet.IsEnabled = false; NewSet.Margin = new Thickness(8, 0, 0, 0);
        PasteButton = Push("Paste songs", Paste, "GlassButton", 34);
        DeleteSet = Push("Delete set", OnDelete, "GlassButton", 28); DeleteSet.FontSize = 12;
        _result = Text("Small", ""); _result.FontSize = 13;
        _count = Text("Small", ""); _count.VerticalAlignment = VerticalAlignment.Center;
        _picked = new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        PickMarks = new SongMarks(from, () => _pick, Marked);
        var done = Push("Done", () => Pick(_pick!), "GlassButton", 26); done.FontSize = 12;
        _picked.VerticalAlignment = VerticalAlignment.Center;
        _pickPart = new StackPanel { Margin = new Thickness(2, 8, 8, 0), Visibility = Visibility.Collapsed, Children = { Dock_(done, _picked, new Thickness(0, 0, 0, 4)), PickMarks } };
        _list = new ListBox { Style = (Style)from.FindResource("Rows"), ItemTemplate = (DataTemplate)from.FindResource("CardRow") };
        AutomationProperties.SetName(_list, "Songs in this set");
        _steps = Text("Small", "1.  Open a playlist in Spotify and click one of its songs.\n2.  Press Ctrl+A to select all songs, then Ctrl+C to copy.\n3.  Come back here and press Paste songs, or Ctrl+V.", 8);
        _steps.LineHeight = 18;
        PasteButton.ToolTip = _steps.Text;
        _tools = new StackPanel
        {
            Children =
            {
                Dock_(NewSet, new Grid { Children = { SetName, hint } }, new Thickness(0, 8, 0, 8)),
                _sets, _steps,
                Dock_(PasteButton, _result, new Thickness(0, 8, 0, 6), Dock.Left, new Thickness(0, 0, 10, 0)),
                Dock_(DeleteSet, _count, new Thickness(2, 2, 0, 0)),
            },
        };
        var top = new StackPanel { Margin = new Thickness(0, 0, 8, 6), Children = { Text("Head", "My sets"), _tools } };
        _result.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(top, Dock.Top); DockPanel.SetDock(_pickPart, Dock.Bottom);
        Put(_lower, Card(new DockPanel { Children = { top, _pickPart, _list } }), 2);
        Children.Add(_lower);

        // ---- the random mix ----
        if (dj.Spotify is { } random)
        {
            Radio = new SpotifyPage(from, random, settings, () => { _deck.Leave(); _dj.Turn(true); }, skipRandom, setUp);
            _random.ColumnDefinitions.Add(new() { Width = new GridLength(1.3, GridUnitType.Star) }); _random.ColumnDefinitions.Add(new());
            var left = Card(Radio); left.Margin = new Thickness(0, 0, 12, 0);
            Put(_random, left, 0);
            var head = Text("Head", "Next on Spotify"); DockPanel.SetDock(head, Dock.Top);
            Put(_random, Card(new DockPanel { Children = { head, Radio.Upcoming } }), 1);
            Children.Add(_random);
        }
        if (_deck.Mode == DeckMode.Set) Kind = 0; else if (!_deck.On && dj.Spotify is { On: true }) Kind = 2;
        Loaded += (_, _) => { _deck.Changed += Show; _book.Changed += Late; Show(); };
        Unloaded += (_, _) => { _deck.Changed -= Show; _book.Changed -= Late; };
        Show();
    }

    // ---- parts ----

    TextBlock Text(string style, string text, double above = double.NaN)
    {
        var t = new TextBlock { Style = (Style)_from.FindResource(style), Text = text };
        if (!double.IsNaN(above)) t.Margin = new Thickness(0, above, 0, 0);
        return t;
    }
    Border Card(UIElement what) => new() { Style = (Style)_from.FindResource("Card"), Child = what };
    static ScrollViewer Scroll(UIElement what) => new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Content = what };
    static void Put(Grid grid, UIElement what, int column) { SetColumn(what, column); grid.Children.Add(what); }
    static DockPanel Dock_(FrameworkElement side, UIElement rest, Thickness margin, Dock where = Dock.Right, Thickness? between = null)
    {
        DockPanel.SetDock(side, where);
        if (between is { } b) side.Margin = b;
        return new DockPanel { Margin = margin, Children = { side, rest } };
    }
    Button Push(string text, Action act, string style = "Do", double height = 36)
    {
        var b = new Button { Style = (Style)_from.FindResource(style), Height = height, Content = text };
        if (style != "Do") b.Padding = new Thickness(16, 0, 16, 0);
        b.Click += (_, _) => act();
        return b;
    }
    void Pick3<T>(Panel box, string group, IEnumerable<(string Name, T Value)> all, Func<T> get, Action<T> set)
    {
        foreach (var (name, value) in all)
        {
            var b = Choices[group + " " + name] = new RadioButton { Style = (Style)_from.FindResource("Segment"), Content = name, GroupName = "Spotify" + group, FontSize = 12 };
            b.Click += (_, _) => { set(value); Ticks(); };
            _ticks.Add(() => b.IsChecked = Equals(get(), value));
            box.Children.Add(b);
        }
    }
    void Ticks() { foreach (var t in _ticks) t(); }
    void Change(Action what, Action? then) { what(); _settings.Update(); then?.Invoke(); }

    // ---- actions ----

    internal void Go(int kind) { Kind = kind; Show(); }

    async void OnStart()
    {
        if (_deck.On && (int)_deck.Mode - 1 == Kind) { await _deck.StopAsync(); return; }
        if (Kind == 0 && (Set is null || Set.Songs.Count == 0)) { Say("First copy songs in Spotify and paste them here. The three steps are at the bottom right."); return; }
        _dj.Turn(true);
        _dj.Player?.Pause();
        _dj.Spotify?.Leave();
        _said = "";
        if (Kind == 0) await _deck.StartSetAsync(Set!); else await _deck.StartQueueAsync();
        _settings.Update();
    }

    /// <summary>Whether what is on the clipboard is meant for the set, also while the name is being typed.</summary>
    internal bool WouldTake() => SongBook.Read(Clip()) is var r && r.Ids.Count + r.Lists > 0;
    internal void Paste() { try { Add(Clip()); } catch (COMException) { _result.Text = "Another program is using the clipboard. Try once more."; } }

    internal void Add(string text)
    {
        if (Kind != 0) Go(0);
        var found = SongBook.Read(text);
        if (_lost = found.Ids.Count == 0)
        {
            Show();
            _result.Text = found.Lists > 0 ? "That is a link to a whole playlist or album. Open it in Spotify, click one song, press Ctrl+A and Ctrl+C, then paste again." : "There are no Spotify songs on the clipboard yet. Follow the three steps above.";
            return;
        }
        if (Set is null || SetName.Text.Trim().Length > 0) { Set = _book.Make(SetName.Text); SetName.Clear(); }
        int added = _book.Add(Set, found.Ids), twice = found.Repeated + found.Ids.Count - added;
        _result.Text = (added switch { 0 => "No new songs", 1 => "1 song added", _ => $"{added} songs added" }) + (twice > 0 ? $", {twice} left out because {(twice == 1 ? "it was" : "they were")} there already." : ".");
        if (_deck.Set == Set) _deck.Rethink();
        Show();
    }

    void OnNew()
    {
        if (SetName.Text.Trim().Length == 0) return;
        Set = _book.Make(SetName.Text);
        SetName.Clear();
        (_pick, _result.Text) = (null, Set.Songs.Count == 0 ? "Now copy songs in Spotify and paste them here." : "");
        Show();
    }

    void OnDelete()
    {
        if (Set is null) return;
        if (MediaSource.Now() - _deleteAt > 5) { _deleteAt = MediaSource.Now(); DeleteSet.Content = "Really delete it?"; return; }
        _deleteAt = double.NegativeInfinity;
        var gone = Set;
        if (_deck.Set == gone) _deck.Leave();
        (Set, _pick) = (_book.Sets.FirstOrDefault(s => s != gone), null);
        _book.Delete(gone);
        _result.Text = $"\u201C{gone.Name}\u201D is deleted.";
        Show();
    }

    void Marked() { _version++; _book.Save(); _deck.Rethink(); Show(); }
    internal void Pick(SpotifyCard song) { _pick = _pick == song ? null : song; Show(); }
    internal void PlayNext(SpotifyCard song)
    {
        if (_deck.Mode == DeckMode.Set && _deck.Set == Set) _deck.PlayNext(song); else _result.Text = "Press Start first. Then this chooses the next song.";
    }
    internal void Remove(SpotifyCard song)
    {
        if (Set is null) return;
        if (_pick == song) _pick = null;
        _book.Remove(Set, song);
        if (_deck.Set == Set) _deck.Rethink();
        Show();
    }

    // ---- showing ----

    double _saidAt; string _said = "";
    void Say(string text) { (_said, _saidAt) = (text, MediaSource.Now()); Tick(); }

    bool _late;
    /// <summary>The song memory changes a few times in a row, so the lists follow once.</summary>
    void Late() { if (_late) return; _late = true; Dispatcher.BeginInvoke(() => { _late = false; _version++; if (IsLoaded) Show(); }); }

    void Show()
    {
        Ticks();
        _lower.Visibility = _now.Visibility = Kind < 2 ? Visibility.Visible : Visibility.Collapsed;
        _random.Visibility = Kind == 2 ? Visibility.Visible : Visibility.Collapsed;
        if (Kind == 2) return;
        var now = _deck.Current?.Song;
        bool mine = _deck.On && (int)_deck.Mode - 1 == Kind;
        Start.Content = mine ? "Stop" : Kind == 0 ? Set is { } s ? $"Start {s.Name}" : "Start" : "Start";
        Skip.IsEnabled = mine && !_deck.Changing;
        Other.Visibility = Kind == 0 ? Visibility.Visible : Visibility.Collapsed;
        Other.IsEnabled = mine && _deck.Next.Count > 0 && _deck.Set!.Songs.Count > 2;
        Here.IsEnabled = mine && now is not null && !_deck.Changing && _settings.Dj.KeySeconds > 0;
        _title.Text = now?.Title ?? (_deck.Changing ? "Starting\u2026" : Kind == 0 ? "Your DJ set on Spotify" : "Your own Spotify queue");
        _artist.Text = now?.Artist ?? (Kind == 0 ? "The DJ picks the next song, plays its best part and moves on." : "The song that plays goes on, then the DJ takes your queue song by song. It changes nothing in it.");
        _why.Text = _deck.Current is { } c ? $"Chosen because: {c.Why}" : "";
        _why.Visibility = now is null || Kind == 1 ? Visibility.Collapsed : Visibility.Visible;
        _cover.Background = now is not null && _book.CoverOf(now) is { } art ? new ImageBrush(art) { Stretch = System.Windows.Media.Stretch.UniformToFill } : new SolidColorBrush(Color.FromRgb(46, 44, 56));
        NowMarks.Show();
        ShowNext();
        ShowSet();
        Tick();
    }

    void ShowNext()
    {
        _nextHint.Text = _deck.Mode == DeckMode.Queue || !_deck.On && Kind == 1 ? "The order is the one in your Spotify queue, which only Spotify knows. Songs with 1 star are skipped."
            : _deck.Mode == DeckMode.Set ? "" : "Press Start. The DJ shows here what it has chosen and why.";
        _nextHint.Visibility = _nextHint.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        var next = Kind == 0 ? _deck.Next.ToList() : [];
        if (_shown is not null && next.SequenceEqual(_shown) && _shownFor == _version) return;
        (_shown, _shownFor) = (next, _version);
        _next.Children.Clear();
        foreach (var p in next) _next.Children.Add(Row(p));
    }
    int _shownFor = -1;

    FrameworkElement Row(SpotifyPick p)
    {
        var box = new Border { Width = 42, Height = 42, CornerRadius = new CornerRadius(6), Background = _book.CoverOf(p.Song) is { } art ? new ImageBrush(art) { Stretch = System.Windows.Media.Stretch.UniformToFill } : new SolidColorBrush(Color.FromRgb(46, 44, 56)) };
        var gone = Push("\uE711", () => _deck.Drop(p), "Tiny", 28);
        (gone.Padding, gone.ToolTip) = (default, "Not this one now");
        AutomationProperties.SetName(gone, "Not this one now");
        DockPanel.SetDock(box, Dock.Left); DockPanel.SetDock(gone, Dock.Right);
        return new DockPanel
        {
            Height = 50,
            Children =
            {
                box, gone,
                new StackPanel
                {
                    Margin = new Thickness(10, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        new TextBlock { Text = p.Song.Known ? $"{p.Song.Title}  \u00B7  {p.Song.Artist}" : $"Song {(_deck.Set?.Songs.IndexOf(p.Song.Id!) ?? 0) + 1} of the set", FontSize = 13.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
                        new TextBlock { Text = p.Why, FontSize = 12, Foreground = new SolidColorBrush(Color.FromArgb(0xB4, 255, 255, 255)), TextTrimming = TextTrimming.CharacterEllipsis },
                    },
                },
            },
        };
    }

    void ShowSet()
    {
        if (_listed != (Set, Set?.Songs.Count ?? 0, _version))
        {
            var scroll = _list.Template?.FindName("Scroll", _list) as ScrollViewer;
            double at = _listed.Item1 == Set ? scroll?.VerticalOffset ?? 0 : 0;
            _listed = (Set, Set?.Songs.Count ?? 0, _version);
            _list.ItemsSource = _book.In(Set).Select((c, i) => new CardLine(c, _book, i + 1)).ToList();
            if (at > 0) scroll?.ScrollToVerticalOffset(at);
            _sets.Children.Clear();
            foreach (var s in _book.Sets)
            {
                var chip = new ToggleButton { Style = (Style)_from.FindResource("Chip"), Content = $"{s.Name}  {s.Songs.Count}", IsChecked = s == Set };
                chip.Click += (_, _) => { (Set, _pick, _result.Text, _lost) = (s, null, "", false); _version++; Show(); };
                _sets.Children.Add(chip);
            }
        }
        _count.Text = Set is null ? "" : Set.Songs.Count switch { 0 => $"\u201C{Set.Name}\u201D is still empty", 1 => $"1 song in \u201C{Set.Name}\u201D", var n => $"{n} songs in \u201C{Set.Name}\u201D. Click one to rate it." };
        _steps.Visibility = _lost || Set is not { Songs.Count: > 0 } ? Visibility.Visible : Visibility.Collapsed;
        DeleteSet.Visibility = Set is null ? Visibility.Collapsed : Visibility.Visible;
        // While a song is being rated, its list gets the room.
        (_pickPart.Visibility, _tools.Visibility) = _pick is null ? (Visibility.Collapsed, Visibility.Visible) : (Visibility.Visible, Visibility.Collapsed);
        if (_pick is { } p) _picked.Text = p.Known ? $"{p.Title}  \u00B7  {p.Artist}" : $"Song {Set?.Songs.IndexOf(p.Id!) + 1}, not played yet";
        PickMarks.Show();
    }

    /// <summary>What moves with the time.</summary>
    public void Tick()
    {
        if (MediaSource.Now() - _deleteAt > 5 && DeleteSet.Content is not "Delete set") DeleteSet.Content = "Delete set";
        if (Kind == 2) return;
        var now = _deck.Current?.Song;
        double whole = now?.Duration ?? 0, at = _deck.Position;
        bool on = now is not null && whole > 0 && !_deck.Changing;
        _bar.Opacity = now is null ? 0 : 1;
        if (on) _bar.Show(_deck.Starts / whole, Math.Min(1, _deck.Ends / whole), Math.Min(1, at / whole));
        string text = MediaSource.Now() - _saidAt < 7 && _said.Length > 0 ? _said
            : _deck.Note ?? (!_deck.On ? Kind == 0 ? "Spotify plays the music. Open it first." : "Put on a playlist in Spotify first, then press Start."
            : _deck.Changing ? now is null ? "Asking Spotify for the first song\u2026" : "On the way to the next song\u2026"
            : !on ? "" : !_dj.System.IsPlaying ? "Paused. Press the space bar or play in Spotify to go on."
            : double.IsFinite(_deck.Ends) ? $"{(_settings.Dj.KeySeconds == 0 ? "Whole song" : now!.KeyFrom switch { KeyFrom.Hand => "Your key part", KeyFrom.Lyrics => "Key part, found by its chorus", _ => "Key part, a first guess" })}: {DeckView.Time(_deck.Starts)} to {DeckView.Time(_deck.Ends)}. Next song in {DeckView.Time(Math.Max(0, _deck.Ends - at))}." : "");
        if (_say.Text != text) _say.Text = text;
    }
}
