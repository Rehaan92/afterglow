using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Afterglow.Core;
using Afterglow.Services;

namespace Afterglow.Views;

public partial class SettingsWindow : Window
{
    readonly Settings _s;
    readonly MediaSource _media;
    bool _loading;

    public SettingsWindow(Settings settings, MediaSource media, string shortcuts)
    {
        InitializeComponent();
        (_s, _media) = (settings, media);
        ShortcutText.Text = shortcuts;
        MaxHeight = SystemParameters.WorkArea.Height;
        FontBox.ItemsSource = TextFace.All.Select(f => f.Name).ToList();
        ShowMonitors();
        Load();

        GlowBox.Click += (_, _) => Apply(() => _s.Glow = GlowBox.IsChecked == true);
        ThicknessSlider.ValueChanged += (_, e) => Apply(() => _s.Thickness = Math.Round(e.NewValue, 1));
        SpreadSlider.ValueChanged += (_, e) => Apply(() => _s.Spread = Math.Round(e.NewValue));
        IntensitySlider.ValueChanged += (_, e) => Apply(() => _s.Intensity = Math.Round(e.NewValue, 2));
        CoverSlider.ValueChanged += (_, e) => Apply(() => _s.CoverSeconds = Math.Round(e.NewValue, 1));
        EmojiBox.SelectionChanged += (_, _) => Apply(() => _s.Emojis = (EmojiLevel)Math.Max(0, EmojiBox.SelectedIndex));
        ShuffleBox.Click += (_, _) => Apply(() => _s.Shuffle = ShuffleBox.IsChecked == true);
        FontBox.SelectionChanged += (_, _) => Apply(() => _s.Font = FontBox.SelectedItem as string ?? "Rounded");
        TextSizeSlider.ValueChanged += (_, e) => Apply(() => _s.TextSize = Math.Round(e.NewValue) / 100);
        WallpaperBox.Click += (_, _) => Apply(() => _s.Wallpaper = WallpaperBox.IsChecked == true);
        WallpaperAllBox.Click += (_, _) => Apply(() => _s.WallpaperEverywhere = WallpaperAllBox.IsChecked == true);
        DesktopBox.Click += (_, _) => Apply(() => _s.Desktop = DesktopBox.IsChecked == true);
        DesktopOpacitySlider.ValueChanged += (_, e) => Apply(() => _s.DesktopOpacity = Math.Round(e.NewValue) / 100);
        DesktopSizeSlider.ValueChanged += (_, e) => Apply(() => _s.DesktopSize = Math.Round(e.NewValue) / 100);
        DesktopAcrossSlider.ValueChanged += (_, e) => Apply(() => _s.DesktopAcross = Math.Round(e.NewValue) / 100);
        DesktopDownSlider.ValueChanged += (_, e) => Apply(() => _s.DesktopDown = Math.Round(e.NewValue) / 100);
        DesktopDisplayBox.SelectionChanged += (_, _) => Apply(() => { if (DesktopDisplayBox.SelectedIndex is >= 0 and int i) _s.DesktopDisplay = i == 0 ? null : Display.All().ElementAtOrDefault(i)?.Key; });
        IconBox.SelectionChanged += (_, _) => Apply(() => _s.Icons = (IconStyle)Math.Max(0, IconBox.SelectedIndex));
        ParticleBox.SelectionChanged += (_, _) => Apply(() => _s.Particles = (ParticleLevel)Math.Max(0, ParticleBox.SelectedIndex));
        StyleBox.SelectionChanged += (_, _) => Apply(() => _s.Style = (LyricsStyle)Math.Max(0, StyleBox.SelectedIndex));
        BackgroundBox.SelectionChanged += (_, _) => Apply(() => _s.Background = (LyricsBackground)Math.Max(0, BackgroundBox.SelectedIndex));
        BackgroundBox.DropDownClosed += (_, _) => { if (_s.Background == LyricsBackground.Space) SpacePicker.Open(_s, this); };
        TwoBox.Click += (_, _) => { if (!_loading) Screens.SetTwo(_s, TwoBox.IsChecked == true); };
        AutoColors.Checked += (_, _) => Apply(() => _s.CustomColors = false);
        OwnColors.Checked += (_, _) => Apply(() => _s.CustomColors = true);
        StartupBox.Click += OnStartup;

        settings.Changed += Load;
        media.TrackChanged += Load;
        Closed += (_, _) => { settings.Changed -= Load; media.TrackChanged -= Load; };
    }

    void Apply(Action change)
    {
        if (_loading) return;
        change();
        _s.Update();
    }

    void Load()
    {
        _loading = true;
        GlowBox.IsChecked = _s.Glow;
        ThicknessSlider.Value = _s.Thickness;
        SpreadSlider.Value = _s.Spread;
        IntensitySlider.Value = _s.Intensity;
        ThicknessValue.Text = _s.Thickness.ToString("0.#", CultureInfo.CurrentCulture) + " px";
        SpreadValue.Text = _s.Spread.ToString("0", CultureInfo.CurrentCulture) + " px";
        IntensityValue.Text = (_s.Intensity * 100).ToString("0", CultureInfo.CurrentCulture) + "%";
        CoverSlider.Value = _s.CoverSeconds;
        CoverValue.Text = _s.CoverSeconds.ToString("0.0", CultureInfo.CurrentCulture) + " s";
        EmojiBox.SelectedIndex = (int)_s.Emojis;
        ShuffleBox.IsChecked = _s.Shuffle;
        FontBox.SelectedItem = TextFace.Find(_s.Font).Name;
        TextSizeSlider.Value = _s.TextSize * 100;
        TextSizeValue.Text = (_s.TextSize * 100).ToString("0", CultureInfo.CurrentCulture) + "%";
        WallpaperBox.IsChecked = _s.Wallpaper;
        WallpaperAllBox.IsChecked = _s.WallpaperEverywhere;
        WallpaperAllBox.IsEnabled = _s.Wallpaper;
        DesktopBox.IsChecked = _s.Desktop;
        foreach (var (slider, text, value) in new[] { (DesktopOpacitySlider, DesktopOpacityValue, _s.DesktopOpacity), (DesktopSizeSlider, DesktopSizeValue, _s.DesktopSize), (DesktopAcrossSlider, DesktopAcrossValue, _s.DesktopAcross), (DesktopDownSlider, DesktopDownValue, _s.DesktopDown) })
            (slider.Value, text.Text) = (value * 100, (value * 100).ToString("0", CultureInfo.CurrentCulture) + "%");
        DesktopDisplayBox.SelectedIndex = Math.Max(0, Display.All().FindIndex(d => d.Key == _s.DesktopDisplay));
        IconBox.SelectedIndex = (int)_s.Icons;
        ParticleBox.SelectedIndex = (int)_s.Particles;
        StyleBox.SelectedIndex = (int)_s.Style;
        BackgroundBox.SelectedIndex = (int)_s.Background;
        AutoColors.IsChecked = !_s.CustomColors;
        OwnColors.IsChecked = _s.CustomColors;
        Swatch1Fill.Background = new SolidColorBrush(_s.CustomPair.A);
        Swatch2Fill.Background = new SolidColorBrush(_s.CustomPair.B);
        var roles = Screens.Roles(_s);
        foreach (var (row, i) in ScreenRows.Children.OfType<Grid>().Select((r, i) => (r, i)))
            if (i < roles.Count) row.Children.OfType<ComboBox>().First().SelectedIndex = Shows(roles[i].Role);
        TwoBox.IsChecked = _s.TwoScreens;
        SwapButton.IsEnabled = Screens.Two(_s) is not null;
        string? missing = _s.TwoScreens ? Screens.TwoProblem() : null;
        TwoText.Text = missing ?? "";
        TwoText.Visibility = missing is null ? Visibility.Collapsed : Visibility.Visible;
        try { if (StartupBox.IsEnabled) StartupBox.IsChecked = AutoStart.Enabled; } catch (Exception ex) { Log.Write("Startup", ex); }

        var t = _media.Track;
        SongText.Text = t is null ? "Nothing playing" : t.Artist.Length > 0 ? $"{t.Title}, {t.Artist}" : t.Title;
        SoonerButton.IsEnabled = LaterButton.IsEnabled = t is not null;
        double o = _s.OffsetFor(t);
        ResetButton.IsEnabled = o != 0;
        OffsetText.Text = o.ToString("+0.0;\u22120.0;0.0", CultureInfo.CurrentCulture) + " s";
        _loading = false;
    }

    /// <summary>The place of a role in the lists. What two-screen mode shows is not in them.</summary>
    static int Shows(ScreenRole role) => (int)role < Screens.Names.Length ? (int)role : -1;
    void OnSwap(object s, RoutedEventArgs e) => Screens.Swap(_s);

    /// <summary>Also called when a monitor is plugged in or removed.</summary>
    public void ShowMonitors()
    {
        _loading = true;
        ScreenRows.Children.Clear();
        var roles = Screens.Roles(_s);
        for (int i = 0; i < roles.Count; i++)
        {
            var (display, role) = roles[i];
            string name = Screens.Label(i, roles.Count);
            var row = new Grid { Style = (Style)FindResource("Row"), ToolTip = Screens.Details(display) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.Children.Add(new TextBlock { Style = (Style)FindResource("Label"), Text = name });
            var box = new ComboBox { ItemsSource = Screens.Names.Select(n => n.Name).ToList(), SelectedIndex = Shows(role) };
            System.Windows.Automation.AutomationProperties.SetName(box, name + " shows");
            box.SelectionChanged += (_, _) => { if (!_loading && box.SelectedIndex >= 0) Screens.Choose(_s, display, (ScreenRole)box.SelectedIndex); };
            Grid.SetColumn(box, 1);
            row.Children.Add(box);
            ScreenRows.Children.Add(row);
        }
        DesktopDisplayBox.ItemsSource = roles.Select((_, i) => Screens.Label(i, roles.Count)).ToList();
        DesktopDisplayBox.SelectedIndex = Math.Max(0, roles.FindIndex(r => r.Display.Key == _s.DesktopDisplay));
        DesktopDisplayRow.Visibility = roles.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        _loading = false;
    }

    void OnPick(object sender, RoutedEventArgs e)
    {
        bool first = sender == Swatch1;
        var now = first ? _s.CustomPair.A : _s.CustomPair.B;
        using var dialog = new System.Windows.Forms.ColorDialog { FullOpen = true, Color = System.Drawing.Color.FromArgb(now.R, now.G, now.B) };
        var owner = new System.Windows.Forms.NativeWindow();
        owner.AssignHandle(new WindowInteropHelper(this).Handle);
        try
        {
            if (dialog.ShowDialog(owner) != System.Windows.Forms.DialogResult.OK) return;
        }
        finally { owner.ReleaseHandle(); }
        string hex = $"#{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}";
        Apply(() => { if (first) _s.Color1 = hex; else _s.Color2 = hex; _s.CustomColors = true; });
    }

    async void OnStartup(object sender, RoutedEventArgs e)
    {
        StartupBox.IsEnabled = false;
        Exception? problem = null;
        try { await AutoStart.SetAsync(StartupBox.IsChecked == true); }
        catch (Exception ex) { problem = ex; }
        StartupBox.IsEnabled = true;
        if (problem is not null)
        {
            Log.Write("Startup", problem);
            if (!IsLoaded) return;
            Load();
            MessageBox.Show(this, StoreApp.Installed ? "Windows has this switched off. Open Windows Settings, choose Apps, then Startup, and switch on Afterglow." : "This change was blocked, most likely by your security software. Allow Afterglow there and try again, or press Win+R, type shell:startup and put a shortcut to Afterglow in the folder that opens.", "Afterglow");
        }
    }

    void OnEditEmojis(object s, RoutedEventArgs e)
    {
        try
        {
            EmojiArt.EnsureUserFile();
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("notepad.exe", $"\"{EmojiArt.UserFile}\"") { UseShellExecute = true });
        }
        catch (Exception ex) { Log.Write("Emoji list", ex); MessageBox.Show(this, "The list couldn't be opened. It is here:\n" + EmojiArt.UserFile, "Afterglow"); }
    }

    void OnSooner(object s, RoutedEventArgs e) => _s.SetOffset(_media.Track, _s.OffsetFor(_media.Track) - 0.1);
    void OnLater(object s, RoutedEventArgs e) => _s.SetOffset(_media.Track, _s.OffsetFor(_media.Track) + 0.1);
    void OnReset(object s, RoutedEventArgs e) => _s.SetOffset(_media.Track, 0);
}
