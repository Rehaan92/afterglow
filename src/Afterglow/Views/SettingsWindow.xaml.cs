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

    sealed record Choice(string Id, string Text);

    public SettingsWindow(Settings settings, MediaSource media, string shortcuts)
    {
        InitializeComponent();
        (_s, _media) = (settings, media);
        ShortcutText.Text = shortcuts;
        MaxHeight = SystemParameters.WorkArea.Height;
        ShowMonitors();
        Load();

        GlowBox.Click += (_, _) => Apply(() => _s.Glow = GlowBox.IsChecked == true);
        ThicknessSlider.ValueChanged += (_, e) => Apply(() => _s.Thickness = Math.Round(e.NewValue, 1));
        SpreadSlider.ValueChanged += (_, e) => Apply(() => _s.Spread = Math.Round(e.NewValue));
        IntensitySlider.ValueChanged += (_, e) => Apply(() => _s.Intensity = Math.Round(e.NewValue, 2));
        CoverSlider.ValueChanged += (_, e) => Apply(() => _s.CoverSeconds = Math.Round(e.NewValue, 1));
        EmojiBox.SelectionChanged += (_, _) => Apply(() => _s.Emojis = (EmojiLevel)Math.Max(0, EmojiBox.SelectedIndex));
        IconBox.SelectionChanged += (_, _) => Apply(() => _s.Icons = (IconStyle)Math.Max(0, IconBox.SelectedIndex));
        ParticleBox.SelectionChanged += (_, _) => Apply(() => _s.Particles = (ParticleLevel)Math.Max(0, ParticleBox.SelectedIndex));
        StyleBox.SelectionChanged += (_, _) => Apply(() => _s.Style = (LyricsStyle)Math.Max(0, StyleBox.SelectedIndex));
        BackgroundBox.SelectionChanged += (_, _) => Apply(() => _s.Background = (LyricsBackground)Math.Max(0, BackgroundBox.SelectedIndex));
        AutoColors.Checked += (_, _) => Apply(() => _s.CustomColors = false);
        OwnColors.Checked += (_, _) => Apply(() => _s.CustomColors = true);
        MonitorBox.SelectionChanged += (_, _) => Apply(() => { if (MonitorBox.SelectedValue is string id) _s.Monitor = id; });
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
        IconBox.SelectedIndex = (int)_s.Icons;
        ParticleBox.SelectedIndex = (int)_s.Particles;
        StyleBox.SelectedIndex = (int)_s.Style;
        BackgroundBox.SelectedIndex = (int)_s.Background;
        AutoColors.IsChecked = !_s.CustomColors;
        OwnColors.IsChecked = _s.CustomColors;
        Swatch1Fill.Background = new SolidColorBrush(_s.CustomPair.A);
        Swatch2Fill.Background = new SolidColorBrush(_s.CustomPair.B);
        MonitorBox.SelectedValue = _s.Monitor;
        if (MonitorBox.SelectedIndex < 0) MonitorBox.SelectedValue = Settings.PrimaryMonitor;
        try { StartupBox.IsChecked = AutoStart.Enabled; } catch (Exception ex) { Log.Write("Startup", ex); }

        var t = _media.Track;
        SongText.Text = t is null ? "Nothing playing" : t.Artist.Length > 0 ? $"{t.Title}, {t.Artist}" : t.Title;
        SoonerButton.IsEnabled = LaterButton.IsEnabled = t is not null;
        double o = _s.OffsetFor(t);
        ResetButton.IsEnabled = o != 0;
        OffsetText.Text = o.ToString("+0.0;\u22120.0;0.0", CultureInfo.CurrentCulture) + " s";
        _loading = false;
    }

    /// <summary>Also called when a monitor is plugged in or removed.</summary>
    public void ShowMonitors()
    {
        _loading = true;
        var all = Display.All();
        var items = new List<Choice> { new(Settings.PrimaryMonitor, "Main monitor") };
        if (all.Count > 1)
        {
            items.AddRange(all.Select((d, i) => new Choice(d.Id, $"{i + 1}: {d.Name} ({d.Width} × {d.Height})")));
            items.Add(new(Settings.AllMonitors, "All monitors (lyrics on the main one)"));
        }
        MonitorBox.ItemsSource = items;
        MonitorBox.SelectedValue = _s.Monitor;
        if (MonitorBox.SelectedIndex < 0) MonitorBox.SelectedIndex = 0;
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

    void OnStartup(object sender, RoutedEventArgs e)
    {
        try { AutoStart.Enabled = StartupBox.IsChecked == true; }
        catch (Exception ex)
        {
            Log.Write("Startup", ex);
            Load();
            MessageBox.Show(this, "This change was blocked, most likely by your security software. Allow Afterglow there and try again, or press Win+R, type shell:startup and put a shortcut to Afterglow in the folder that opens.", "Afterglow");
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
