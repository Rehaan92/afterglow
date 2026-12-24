using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Afterglow.Core;
using Afterglow.Services;

namespace Afterglow.Views;

/// <summary>The small panel beside the tray icon. Every change applies at once and is saved by itself.</summary>
public partial class LightPanel : Window
{
    readonly Settings _s;
    readonly Action _player, _settings, _quit;
    bool _loading;
    Display? _on;
    (int X, int Y) _corner;
    double _hidden = double.NegativeInfinity;

    public LightPanel(Settings settings, Action player, Action openSettings, Action quit)
    {
        InitializeComponent();
        (_s, _player, _settings, _quit) = (settings, player, openSettings, quit);

        GlowBox.Click += (_, _) => Apply(() => _s.Glow = GlowBox.IsChecked == true);
        OwnBox.Click += (_, _) => Apply(() => _s.CustomColors = OwnBox.IsChecked == true);
        AwakeBox.Click += (_, _) => Apply(() => _s.KeepAwake = AwakeBox.IsChecked == true);
        Segments(ModeRow, i => _s.Mode = (GlowMode)i);
        Segments(CountRow, i => _s.TwoColors = i == 1);
        Segments(StyleRow, i => _s.Style = (LyricsStyle)i);
        Segments(BackRow, i => _s.Background = (LyricsBackground)i);
        ThicknessSlider.ValueChanged += (_, e) => Apply(() => _s.Thickness = Math.Round(e.NewValue, 1));
        SpreadSlider.ValueChanged += (_, e) => Apply(() => _s.Spread = Math.Round(e.NewValue));
        BalanceSlider.ValueChanged += (_, e) => Apply(() => _s.Balance = Math.Round(e.NewValue / 100, 2));
        Wheel1.Picked += () => Apply(PickFirst);
        Wheel2.Picked += () => Apply(PickSecond);
        Bright1.ValueChanged += (_, _) => Apply(PickFirst);
        Bright2.ValueChanged += (_, _) => Apply(PickSecond);
        ShowDisplays();
        Load();
        settings.Changed += Load;
        Closed += (_, _) => settings.Changed -= Load;
        Card.SizeChanged += (_, _) => Place();
        SourceInitialized += (_, _) => Native.AddExStyle(this, false);       // keeps it out of Alt+Tab
        Deactivated += (_, _) => Close_();
        if (LyricsWindow.Quiet) ShowActivated = false;
    }

    void Segments(Panel row, Action<int> choose)
    {
        for (int i = 0; i < row.Children.Count; i++)
        {
            int index = i;
            ((RadioButton)row.Children[i]).Checked += (_, _) => Apply(() => choose(index));
        }
    }

    static void Check(Panel row, int index) => ((RadioButton)row.Children[index]).IsChecked = true;
    static string Hex(ColorWheel w, Slider bright) { var c = Palette.FromHsv(w.Hue, w.Strength, bright.Value / 100); return $"#{c.R:X2}{c.G:X2}{c.B:X2}"; }
    void PickFirst() => _s.Color1 = Hex(Wheel1, Bright1);
    void PickSecond() => _s.Color2 = Hex(Wheel2, Bright2);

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
        OwnBox.IsChecked = _s.CustomColors;
        AwakeBox.IsChecked = _s.KeepAwake;
        Check(ModeRow, (int)_s.Mode);
        Check(CountRow, _s.TwoColors ? 1 : 0);
        Check(StyleRow, (int)_s.Style);
        Check(BackRow, (int)_s.Background);
        ThicknessSlider.Value = _s.Thickness;
        SpreadSlider.Value = _s.Spread;
        BalanceSlider.Value = _s.Balance * 100;
        ThicknessValue.Text = _s.Thickness.ToString("0.#", CultureInfo.CurrentCulture) + " px";
        SpreadValue.Text = _s.Spread.ToString("0", CultureInfo.CurrentCulture) + " px";
        BalanceValue.Text = $"{_s.Balance * 100:0} / {100 - _s.Balance * 100:0}";
        BalanceRow.IsEnabled = _s.TwoColors;
        Wheels.Visibility = _s.CustomColors ? Visibility.Visible : Visibility.Collapsed;
        Second.Visibility = _s.TwoColors ? Visibility.Visible : Visibility.Collapsed;
        Wheels.Columns = _s.TwoColors ? 2 : 1;
        // A grey or black has no hue, so the wheel keeps its own idea of the colour unless it was changed elsewhere.
        if (Hex(Wheel1, Bright1) != _s.Color1) Show(Wheel1, Bright1, _s.CustomPair.A);
        if (Hex(Wheel2, Bright2) != _s.Color2) Show(Wheel2, Bright2, _s.CustomPair.B);
        foreach (RadioButton b in DisplayRow.Children) b.IsChecked = (string)b.CommandParameter == _s.Monitor;
        if (!DisplayRow.Children.OfType<RadioButton>().Any(b => b.IsChecked == true)) Check(DisplayRow, 0);
        _loading = false;

        static void Show(ColorWheel wheel, Slider bright, Color c)
        {
            var (h, s, v) = Palette.ToHsv(c.R, c.G, c.B);
            wheel.Show(h, s);
            bright.Value = v * 100;
        }
    }

    /// <summary>Also called when a monitor is plugged in or removed.</summary>
    public void ShowDisplays()
    {
        _loading = true;
        var all = Display.All();
        DisplayRow.Children.Clear();
        void Add(string id, string text, string tip)
        {
            var b = new RadioButton { Style = (Style)FindResource("Segment"), GroupName = "Display", Content = text, ToolTip = tip, CommandParameter = id };
            b.Checked += (_, _) => Apply(() => _s.Monitor = id);
            DisplayRow.Children.Add(b);
        }
        Add(Settings.PrimaryMonitor, "Main", "Main monitor");
        if (all.Count > 1)
        {
            for (int i = 0; i < all.Count; i++) Add(all[i].Id, (i + 1).ToString(CultureInfo.CurrentCulture), $"{all[i].Name} ({all[i].Width} × {all[i].Height})");
            Add(Settings.AllMonitors, "All", "All monitors (lyrics on the main one)");
        }
        _loading = false;
        Load();
    }

    // ---- window ----

    /// <summary>Opens beside the tray, or closes. The point is the mouse position, in physical pixels.</summary>
    public void Toggle(int x, int y)
    {
        // The press on the tray icon has already closed an open panel; its release must not open it again.
        if (IsVisible) { Close_(); return; }
        if (MediaSource.Now() - _hidden < 0.35) return;
        var all = Display.All();
        _on = all.FirstOrDefault(d => x >= d.X && x < d.X + d.Width && y >= d.Y && y < d.Y + d.Height) ?? all[0];
        _corner = (x, y);
        new WindowInteropHelper(this).EnsureHandle();
        Native.PlaceTopmost(this, _on.X + _on.Width / 2, _on.Y + _on.Height / 2, 10, 10);     // takes on that monitor's scaling first
        Scroll.MaxHeight = Math.Max(200, Area(_on).Height / VisualTreeHelper.GetDpi(this).DpiScaleX - 26);
        Show();
        UpdateLayout();
        Place();
        if (ShowActivated) Activate();
    }

    static (int X, int Y, int Width, int Height) Area(Display d)
    {
        if (Display.Pretend is not null) return (d.X, d.Y, d.Width, d.Height - (int)(48 * d.Scale));
        var a = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(d.X + d.Width / 2, d.Y + d.Height / 2)).WorkingArea;
        return (a.X, a.Y, a.Width, a.Height);
    }

    /// <summary>Next to the mouse but fully inside the desktop, whichever side the taskbar is on.</summary>
    void Place()
    {
        if (_on is not { } d || !IsVisible) return;
        var a = Area(d);
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        int w = (int)Math.Ceiling(Card.ActualWidth * scale), h = (int)Math.Ceiling(Card.ActualHeight * scale), gap = (int)(12 * scale);
        int x = Math.Clamp(_corner.X - w / 2, a.X + gap, Math.Max(a.X + gap, a.X + a.Width - w - gap));
        int y = Math.Clamp(_corner.Y - h / 2, a.Y + gap, Math.Max(a.Y + gap, a.Y + a.Height - h - gap));
        Native.PlaceTopmost(this, x, y, w, h);
    }

    void Close_()
    {
        if (!IsVisible) return;
        _hidden = MediaSource.Now();
        Hide();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { Close_(); e.Handled = true; }
        base.OnKeyDown(e);
    }

    void OnPlayer(object s, RoutedEventArgs e) { Close_(); _player(); }
    void OnSettings(object s, RoutedEventArgs e) { Close_(); _settings(); }
    void OnQuit(object s, RoutedEventArgs e) => _quit();
}
