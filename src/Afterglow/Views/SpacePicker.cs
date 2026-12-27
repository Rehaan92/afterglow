using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Afterglow.Services;

namespace Afterglow.Views;

/// <summary>One of the pictures of space that can be chosen.</summary>
/// <param name="Focus">In the solar system: the planet the camera stays beside.</param>
sealed record SpaceChoice(string Name, string Thumb, SpaceBody Body, SpaceBody? Focus = null)
{
    public static readonly IReadOnlyList<(string Group, SpaceChoice[] Choices)> All =
    [
        ("Planets", [.. Sky.Bodies.Keys.Select(b => new SpaceChoice(b.Name(), b.ToString().ToLowerInvariant(), b))]),
        ("Solar system",
        [
            new("All planets", "solarsystem", SpaceBody.SolarSystem), new("Beside Earth", "solar-earth", SpaceBody.SolarSystem, SpaceBody.Earth),
            new("Beside Jupiter", "solar-jupiter", SpaceBody.SolarSystem, SpaceBody.Jupiter), new("Beside Saturn", "solar-saturn", SpaceBody.SolarSystem, SpaceBody.Saturn),
        ]),
        ("Stars",
        [
            new("Starry sky", "stars", SpaceBody.Stars), new("Shooting stars", "shootingstars", SpaceBody.ShootingStars),
            new("Milky Way", "milkyway", SpaceBody.MilkyWay), new("Nebula", "nebula", SpaceBody.Nebula),
        ]),
    ];

    public bool Is(Settings s) => s.Space == Body && (Body != SpaceBody.SolarSystem || s.SpaceFocus == Focus);

    public void Choose(Settings s)
    {
        // Who chooses a picture wants to keep it.
        (s.Background, s.Space, s.SpaceFocus, s.SpaceMatch) = (LyricsBackground.Space, Body, Focus, false);
        // Shooting stars that stand still would be no shooting stars.
        if (Body == SpaceBody.ShootingStars && s.SpaceMotion == SpaceMotion.Still) s.SpaceMotion = SpaceMotion.SlowSpin;
    }

    public static ImageSource Picture(string thumb) => new BitmapImage(new Uri($"pack://application:,,,/Afterglow;component/Assets/sky/thumb-{thumb}.jpg"));
}

/// <summary>Opens when Space is chosen as the background: all pictures of space, in groups. A click shows one at once.</summary>
public sealed class SpacePicker : Window
{
    static SpacePicker? _open;
    /// <summary>Whether the lyrics screen can be seen now, and how to show it. Set by the app.</summary>
    internal static Func<bool>? Showing { get; set; }
    internal static Action? Reveal { get; set; }
    internal static SpacePicker? Current => _open;

    public static void Open(Settings settings, Window? near)
    {
        if (_open is null)
        {
            _open = new SpacePicker(settings);
            if (near is { IsVisible: true }) (_open.Owner, _open.WindowStartupLocation) = (near, WindowStartupLocation.CenterOwner);
            if (LyricsWindow.Quiet) (_open.ShowActivated, _open.WindowStartupLocation, _open.Left, _open.Top) = (false, WindowStartupLocation.Manual, -20000, -20000);
            _open.Closed += (_, _) => _open = null;
            _open.Show();
        }
        if (!LyricsWindow.Quiet) _open.Activate();
    }

    readonly Settings _s;
    readonly List<Action> _loads = [];
    bool _loading;
    internal Button DoneButton { get; }
    internal CheckBox MatchBox { get; }
    internal List<(SpaceChoice Choice, RadioButton Tile)> Tiles { get; } = [];

    SpacePicker(Settings settings)
    {
        _s = settings;
        (Title, Width, SizeToContent, ResizeMode, Topmost, ShowInTaskbar) = ("Afterglow: choose a space background", 760, SizeToContent.Height, ResizeMode.NoResize, true, false);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        MaxHeight = SystemParameters.WorkArea.Height;
        Background = new SolidColorBrush(Color.FromRgb(0x13, 0x12, 0x19));
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Afterglow;component/Views/Theme.xaml") });
        Resources[typeof(ScrollBar)] = FindResource("ThinBar");
        FontFamily = (FontFamily)FindResource("TextFont");
        SourceInitialized += (_, _) => Native.DarkFrame(this);

        var all = new StackPanel { Margin = new Thickness(22, 8, 22, 18) };
        MatchBox = new CheckBox { Style = (Style)FindResource("Switch"), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(MatchBox, "Match the song");
        MatchBox.Click += (_, _) => Apply(() => { _s.SpaceMatch = MatchBox.IsChecked == true; if (_s.SpaceMatch) _s.Background = LyricsBackground.Space; });
        DockPanel.SetDock(MatchBox, Dock.Right);
        var note = new TextBlock { FontSize = 12, Opacity = 0.62, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis };
        _loads.Add(() => { MatchBox.IsChecked = _s.SpaceMatch; note.Text = _s.SpaceMatch && _s.MatchNote is { } n ? "Now: " + n : "Chooses the best picture, view and colours for each song, from its cover and its words."; });
        all.Children.Add(new DockPanel
        {
            Margin = new Thickness(4, 8, 4, 4),
            Children = { MatchBox, new StackPanel { Children = { new TextBlock { Text = "Match the song", FontFamily = (FontFamily)FindResource("DisplayFont"), FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White }, note } } },
        });
        string group = Guid.NewGuid().ToString();
        foreach (var (name, choices) in SpaceChoice.All)
        {
            all.Children.Add(new TextBlock { Text = name, FontFamily = (FontFamily)FindResource("DisplayFont"), FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Margin = new Thickness(4, 10, 0, 4) });
            var grid = new UniformGrid { Columns = 6 };
            foreach (var c in choices)
            {
                var b = new RadioButton { Style = (Style)FindResource("Tile"), GroupName = group, Content = c.Name, MinHeight = 66, FontSize = 12, Background = new ImageBrush(SpaceChoice.Picture(c.Thumb)) { Stretch = Stretch.UniformToFill } };
                AutomationProperties.SetName(b, c.Name);
                b.Checked += (_, _) => Apply(() => c.Choose(_s));
                _loads.Add(() => b.IsChecked = _s.Background == LyricsBackground.Space && c.Is(_s));
                Tiles.Add((c, b));
                grid.Children.Add(b);
            }
            all.Children.Add(grid);
        }

        var view = Row(all, "View", Enum.GetValues<SpaceAngle>(), () => _s.SpaceView, v => _s.SpaceView = v);
        _loads.Add(() => { view.IsEnabled = _s.Space.IsPlanet(); view.Opacity = view.IsEnabled ? 1 : 0.35; });
        Row(all, "Motion", Enum.GetValues<SpaceMotion>(), () => _s.SpaceMotion, v => _s.SpaceMotion = v);

        DoneButton = new Button { Style = (Style)FindResource("GlassButton"), Height = 36, Padding = new Thickness(24, 0, 24, 0), IsDefault = true };
        DoneButton.Click += (_, _) => { if (Showing?.Invoke() == false) Reveal?.Invoke(); Close(); };
        _loads.Add(() => DoneButton.Content = Showing?.Invoke() == false ? "Show it" : "Done");
        DockPanel.SetDock(DoneButton, Dock.Right);
        var foot = new DockPanel { Margin = new Thickness(4, 14, 0, 0) };
        foot.Children.Add(DoneButton);
        foot.Children.Add(new TextBlock { Text = "The picture is behind the lyrics. Colours, brightness and blur are in Edit, under Background.", FontSize = 12, Opacity = 0.62, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) });
        all.Children.Add(foot);
        Content = new ScrollViewer { Content = all, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };

        Load();
        settings.Changed += Load;
        Activated += (_, _) => Load();
        Closed += (_, _) => settings.Changed -= Load;
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Close(); } };
    }

    DockPanel Row<T>(Panel to, string label, T[] values, Func<T> get, Action<T> set) where T : struct, Enum
    {
        var row = new DockPanel { Margin = new Thickness(4, 12, 0, 0) };
        row.Children.Add(new TextBlock { Text = label, Width = 70, FontSize = 13, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center });
        var grid = new UniformGrid { Rows = 1 };
        string group = Guid.NewGuid().ToString();
        foreach (var v in values)
        {
            var b = new RadioButton { Style = (Style)FindResource("Segment"), GroupName = group, Content = v.Name() };
            b.Checked += (_, _) => Apply(() => set(v));
            _loads.Add(() => b.IsChecked = Equals(get(), v));
            grid.Children.Add(b);
        }
        row.Children.Add(grid);
        to.Children.Add(row);
        return row;
    }

    void Load()
    {
        if (_loading) return;
        _loading = true;
        foreach (var l in _loads) l();
        _loading = false;
    }

    void Apply(Action change)
    {
        if (_loading) return;
        change();
        _s.Update();
    }
}
