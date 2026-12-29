using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Afterglow.Dj;
using Afterglow.Services;

namespace Afterglow.Views;

/// <summary>The random DJ for Spotify in the DJ window: which languages, songs or mashups, and what comes next.</summary>
sealed class SpotifyPage : DockPanel
{
    readonly SpotifyDj _dj;
    readonly Settings _settings;
    readonly Window _from;
    readonly TextBlock _say = new() { TextWrapping = TextWrapping.Wrap, FontSize = 13, Margin = new Thickness(0, 8, 0, 0) };
    readonly StackPanel _next = new() { Margin = new Thickness(0, 2, 0, 0) };
    /// <summary>The songs to come. The window shows them in the place of the queue.</summary>
    public ScrollViewer Upcoming { get; }
    readonly List<Action> _ticks = [];
    /// <summary>A song is only painted once.</summary>
    IReadOnlyList<DjPick> _shown = [];

    internal Button Start { get; }
    internal Button Skip { get; }
    internal Button Stop { get; }
    internal Dictionary<string, ToggleButton> Languages { get; } = [];
    internal Dictionary<SpotifyMix, RadioButton> Mixes { get; } = [];
    internal string Said => _say.Text;
    internal string Plays => _plays.Text;
    readonly TextBlock _plays;
    internal int Rows => _next.Children.Count;

    /// <param name="begin">Before the music starts.</param>
    /// <param name="setUp">Opens the page where Spotify is connected.</param>
    public SpotifyPage(Window from, SpotifyDj dj, Settings settings, Action begin, Action skip, Action setUp)
    {
        (_from, _dj, _settings) = (from, dj, settings);
        Start = Push("", async () =>
        {
            if (!_dj.Spotify.Connected || !_dj.Spotify.CanPlay) { setUp(); return; }
            begin();
            await _dj.StartAsync();
        }, "Do");
        (Start.Background, Start.Foreground) = (new SolidColorBrush(Color.FromArgb(0xF0, 255, 255, 255)), new SolidColorBrush(Color.FromRgb(0x13, 0x12, 0x19)));
        Skip = Push("Skip", skip, "Do");
        Stop = Push("Stop", _dj.Stop, "Do");
        var top = new StackPanel
        {
            Margin = new Thickness(2, 0, 10, 8),
            Children =
            {
                Text("Head", "Random DJ on Spotify"),
                Text("Small", "Random songs and ready-made mashups in your languages, one after another. This starts a new list in Spotify in place of your queue. To keep your queue, use Follow my Spotify queue.", 6),
                new WrapPanel { Margin = new Thickness(0, 10, 0, 0), Children = { Start, Skip, Stop } }, _say,
            },
        };
        SetDock(top, Dock.Top);
        Children.Add(top);

        var mix = new UniformGrid { Columns = 3 };
        foreach (var (name, value) in new[] { ("Both", SpotifyMix.Both), ("Songs", SpotifyMix.Songs), ("Mashups", SpotifyMix.Mashups) })
        {
            var b = Mixes[value] = new RadioButton { Style = (Style)from.FindResource("Segment"), Content = name, GroupName = "SpotifyMix", FontSize = 12 };
            b.Click += (_, _) => Change(() => _settings.Dj.SpotifyMix = value);
            _ticks.Add(() => b.IsChecked = _settings.Dj.SpotifyMix == value);
            mix.Children.Add(b);
        }
        _plays = Text("Small", "", 0);
        _plays.Margin = new Thickness(0, 0, 0, 6);
        _ticks.Add(() => _plays.Text = _settings.Dj.Languages switch { { Count: 0 } => "It plays songs in all languages.", { Count: 1 } l => $"It plays only {l[0]} songs.", var l => $"It plays {string.Join(", ", l.Take(l.Count - 1))} and {l[^1]} songs. Click one again to leave it out." });
        var chips = new WrapPanel();
        chips.Children.Add(Chip("All languages", () => _settings.Dj.Languages.Count == 0, _ => _settings.Dj.Languages.Clear()));
        foreach (var l in DjLanguage.All)
            chips.Children.Add(Chip(l.Name, () => _settings.Dj.Languages.Contains(l.Name), on => { _settings.Dj.Languages.Remove(l.Name); if (on) _settings.Dj.Languages.Add(l.Name); }));
        Upcoming = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Content = _next };
        Children.Add(new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false,
            Content = new StackPanel
            {
                Margin = new Thickness(2, 0, 10, 0),
                Children =
                {
                    Text("Part", "What it plays", 0), mix, Text("Part", "Languages"), _plays, chips,
                    Text("Small", "This mix searches Spotify through its web service, so it needs a free connection. My sets and My Spotify queue work without one. Spotify lets no app mix its songs, so the mashups are ones that others have made.", 16),
                },
            },
        });
        Loaded += (_, _) => { _dj.Changed += Show; _dj.Spotify.Changed += Show; Show(); };
        Unloaded += (_, _) => { _dj.Changed -= Show; _dj.Spotify.Changed -= Show; };
        Show();
    }

    TextBlock Text(string style, string text, double above = double.NaN)
    {
        var t = new TextBlock { Style = (Style)_from.FindResource(style), Text = text };
        if (!double.IsNaN(above)) t.Margin = new Thickness(0, above, 0, style == "Part" ? 4 : 0);
        return t;
    }

    Button Push(string text, Action act, string style)
    {
        var b = new Button { Style = (Style)_from.FindResource(style), Height = 34, Content = text };
        b.Click += (_, _) => act();
        return b;
    }

    ToggleButton Chip(string name, Func<bool> get, Action<bool> set)
    {
        var b = new ToggleButton { Style = (Style)_from.FindResource("Chip"), Content = name };
        AutomationProperties.SetName(b, name);
        b.Click += (_, _) => Change(() => set(b.IsChecked == true));
        _ticks.Add(() => b.IsChecked = get());
        return Languages[name] = b;
    }

    void Change(Action what)
    {
        what();
        _settings.Update();
        Show();
        if (_dj.Rechoose()) _say.Text = "A new mix with your choice comes in a moment\u2026";
        else if (_dj.On) _say.Text = "The new songs have it too. Press New mix to hear it at once.";
    }

    void Show()
    {
        foreach (var t in _ticks) t();
        bool ready = _dj.Spotify is { Connected: true, CanPlay: true };
        Start.Content = !_dj.Spotify.Connected ? "Connect Spotify" : !ready ? "Connect once more" : _dj.Busy ? "Choosing\u2026" : _dj.On ? "New mix" : "Start the DJ";
        Start.IsEnabled = !_dj.Busy;
        Skip.Visibility = Stop.Visibility = _dj.On ? Visibility.Visible : Visibility.Collapsed;
        _say.Text = _dj.Problem ?? (!ready ? "Needs Spotify Premium and a free connection, which you make once." : _dj.Busy ? "Looking for songs and starting Spotify. This can take a few seconds\u2026" : _dj.Current is { } c ? $"Now: {c.Song.Title}  \u00B7  {c.Song.Artist}  \u00B7  {c.Reason}" : "Spotify plays the music. If it is closed, it opens by itself.");
        var next = _dj.Next.Take(20).ToList();
        if (next.SequenceEqual(_shown)) return;
        _shown = next;
        _next.Children.Clear();
        foreach (var p in next) _next.Children.Add(Row(p));
    }

    FrameworkElement Row(DjPick p)
    {
        var cover = new ImageBrush { Stretch = System.Windows.Media.Stretch.UniformToFill };
        async void Paint() { try { cover.ImageSource = await _dj.Spotify.PaintAsync(p.Song); } catch (Exception ex) { Log.Write("Spotify cover", ex); } }
        Paint();
        var box = new Border { Width = 36, Height = 36, CornerRadius = new CornerRadius(5), Background = new SolidColorBrush(Color.FromRgb(0x2E, 0x2C, 0x38)), Child = new Border { CornerRadius = new CornerRadius(5), Background = cover } };
        SetDock(box, Dock.Left);
        return new DockPanel
        {
            Height = 42,
            Children =
            {
                box,
                new StackPanel
                {
                    Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        new TextBlock { Text = p.Song.Title, ToolTip = p.Song.Title, FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
                        new TextBlock { Text = $"{p.Song.Artist}  \u00B7  {p.Reason}", FontSize = 12, Foreground = new SolidColorBrush(Color.FromArgb(0xB4, 255, 255, 255)), TextTrimming = TextTrimming.CharacterEllipsis },
                    },
                },
            },
        };
    }
}
