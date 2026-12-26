using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Afterglow.Core;
using Afterglow.Services;

namespace Afterglow.Views;

/// <summary>
/// Changes how the lyrics screen looks while it plays. Every control writes to the settings at once, and the lyrics screen follows them.
/// </summary>
public sealed partial class EditPanel : UserControl
{
    readonly Settings _s;
    readonly MediaSource _media;
    readonly LookHistory? _history;
    readonly LivePreview _preview;
    readonly StackPanel _parts = new() { Margin = new Thickness(20, 2, 14, 24) };
    readonly List<Action> _loads = [];
    readonly Func<LyricsWindow?> _stage;
    bool _loading;
    /// <summary>Which parts are open, kept while the app runs.</summary>
    static readonly HashSet<string> Open = ["Lyrics"];

    public event Action? CloseAsked;

    public EditPanel(Settings settings, MediaSource media, LookHistory? history, Func<LyricsWindow?> stage)
    {
        (_s, _media, _history, _stage) = (settings, media, history, stage);
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Afterglow;component/Views/Theme.xaml") });
        Resources[typeof(ScrollBar)] = Find("ThinBar");
        var text = new Style(typeof(TextBlock));
        text.Setters.Add(new Setter(TextBlock.FontFamilyProperty, FindResource("TextFont")));
        text.Setters.Add(new Setter(TextBlock.ForegroundProperty, Faded(0xE6)));
        Resources[typeof(TextBlock)] = text;
        FontSize = 13;
        // Moving the mouse here is not moving it over the player.
        Background = new SolidColorBrush(Color.FromArgb(0xF4, 0x12, 0x11, 0x18));

        _preview = new LivePreview(stage, Grips()) { Clicked = p => Click(p) };
        var undo = Glyph("\uE7A7", "Undo", () => _history?.Undo());
        _loads.Add(() => undo.IsEnabled = _history?.CanUndo == true);
        var head = new DockPanel { Height = 40, LastChildFill = false };
        head.Children.Add(new TextBlock { Text = "Edit", FontSize = 20, FontWeight = FontWeights.SemiBold, FontFamily = (FontFamily)FindResource("DisplayFont"), VerticalAlignment = VerticalAlignment.Center });
        foreach (var b in new[] { Glyph("\uE8BB", "Close the panel (Esc)", () => CloseAsked?.Invoke()), Glyph("\uE777", "Reset: everything back to the standard look", () => { Looks.Reset(_s); _s.Update(); }), undo })
        {
            DockPanel.SetDock(b, Dock.Right);
            b.Margin = new Thickness(8, 0, 0, 0);
            head.Children.Add(b);
        }
        var top = new StackPanel { Margin = new Thickness(20, 16, 20, 8) };
        top.Children.Add(head);
        top.Children.Add(new Border { Child = _preview, Margin = new Thickness(0, 10, 0, 6), HorizontalAlignment = HorizontalAlignment.Center });
        top.Children.Add(Note("Drag things in the picture to move them. Double-click puts them back."));

        BuildParts();
        var scroll = new ScrollViewer { Content = _parts, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        var all = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        all.Children.Add(top);
        all.Children.Add(scroll);
        Content = all;

        Load();
        settings.Changed += Load;
        media.TrackChanged += Load;
        if (history is not null) history.Changed += Load;
    }

    /// <summary>The panel has been closed.</summary>
    public void Stop()
    {
        _s.Changed -= Load;
        _media.TrackChanged -= Load;
        if (_history is not null) _history.Changed -= Load;
        _preview.Detach();
    }

    internal LivePreview Preview => _preview;

    void Load()
    {
        if (_loading) return;
        _loading = true;
        foreach (var l in _loads) l();
        _preview.Attach();
        _loading = false;
    }

    void Apply(Action change)
    {
        if (_loading) return;
        change();
        _s.Update();
    }

    List<Grip> Grips() =>
    [
        new("Lyrics", () => _stage()?.LyricsPlace, (x, y) => Apply(() => (_s.LyricsX, _s.LyricsY) = (x, y)), () => Apply(() => (_s.LyricsX, _s.LyricsY) = (null, null))),
    ];

    static bool Click(Point p) => false;

    // ---- the parts ----

    void BuildParts()
    {
        var screens = Part("Screens");
        Add(screens, "Show on", Choice([("One screen", false), ("Two screens", true)], () => _s.TwoScreens, v => Screens.SetTwo(_s, v)));
        var swap = Push("Swap screens", () => Screens.Swap(_s), "Ctrl+Alt+M");
        var problem = Note("");
        _loads.Add(() =>
        {
            string? why = _s.TwoScreens ? Screens.TwoProblem() : null;
            swap.IsEnabled = Screens.Two(_s) is not null;
            problem.Text = why ?? (swap.IsEnabled ? "Controls on one screen, lyrics on the other. Afterglow remembers this when you unplug the monitor." : "Two screens puts the controls here and the lyrics on your other screen.");
        });
        screens.Children.Add(swap);
        screens.Children.Add(problem);

        BuildPresets(Part("My looks"));

        var lyrics = Part("Lyrics");
        Add(lyrics, "Style", Choice(LyricsStyles, () => _s.Style, v => _s.Style = v, 2));
        Add(lyrics, "Font", FontChoice());
        Add(lyrics, "Text size", Slide("Text size", 60, 140, 5, () => _s.TextSize * 100, v => _s.TextSize = v / 100, v => $"{v:0}%"));
        Add(lyrics, "Left to right", Slide("Lyrics, left to right", 10, 90, 1, () => Place().X * 100, v => { double y = Place().Y; (_s.LyricsX, _s.LyricsY) = (v / 100, y); }, v => $"{v:0}%"));
        Add(lyrics, "Top to bottom", Slide("Lyrics, top to bottom", 10, 90, 1, () => Place().Y * 100, v => { double x = Place().X; (_s.LyricsX, _s.LyricsY) = (x, v / 100); }, v => $"{v:0}%"));
        Add(lyrics, "Icon style", Choice([("Emoji", IconStyle.Emoji), ("Icons", IconStyle.Matching), ("Mixed", IconStyle.Mixed)], () => _s.Icons, v => _s.Icons = v));
        Add(lyrics, "How many", Choice(Enum.GetValues<EmojiLevel>().Select(v => (v.ToString(), v)), () => _s.Emojis, v => _s.Emojis = v));
        BuildTiming(lyrics);

        var colors = Part("Colours");
        Add(colors, "Taken from", Choice([("The album", false), ("My choice", true)], () => _s.CustomColors, v => _s.CustomColors = v));
        Add(colors, "Edge light", Choice([("One colour", false), ("Two colours", true)], () => _s.TwoColors, v => _s.TwoColors = v));
        colors.Children.Add(Wheels());

        var back = Part("Background");
        Add(back, "Show", Choice(Backgrounds, () => _s.Background, v => _s.Background = v, 3));
        Add(back, "Particles", Choice(Enum.GetValues<ParticleLevel>().Select(v => (v.ToString(), v)), () => _s.Particles, v => _s.Particles = v));

        var edge = Part("Edge light");
        Add(edge, "Edge light", Toggle("Edge light", () => _s.Glow, v => _s.Glow = v));
        Add(edge, "Animation", Choice(GlowModes, () => _s.Mode, v => _s.Mode = v, 3));
        Add(edge, "Brightness", Slide("Brightness of the edge light", 20, 150, 5, () => _s.Intensity * 100, v => _s.Intensity = v / 100, v => $"{v:0}%"));
        Add(edge, "Thickness", Slide("Thickness of the edge light", 1, 10, 0.5, () => _s.Thickness, v => _s.Thickness = v, v => $"{v:0.#} px"));
        Add(edge, "Glow spread", Slide("Spread of the edge light", 20, 220, 5, () => _s.Spread, v => _s.Spread = v, v => $"{v:0} px"));
    }

    internal static readonly (string, LyricsStyle)[] LyricsStyles = [.. Enum.GetValues<LyricsStyle>().Select(v => (v.ToString(), v))];
    internal static readonly (string, LyricsBackground)[] Backgrounds = [("Black", LyricsBackground.Black), ("Album art", LyricsBackground.AlbumArt), ("Blurred art", LyricsBackground.BlurredArt)];
    internal static readonly (string, GlowMode)[] GlowModes = [.. Enum.GetValues<GlowMode>().Select(v => (v.ToString(), v))];

    /// <summary>The middle of the lyrics now, whether chosen or given by the style.</summary>
    Point Place() => _stage()?.LyricsPlace is { } r ? new Point(_s.LyricsX ?? r.X + r.Width / 2, _s.LyricsY ?? r.Y + r.Height / 2) : new Point(_s.LyricsX ?? 0.5, _s.LyricsY ?? 0.57);

    void BuildPresets(Panel part)
    {
        var list = new WrapPanel();
        var name = new TextBox { Style = (Style)Find("GlassBox"), MaxLength = 40 };
        AutomationProperties.SetName(name, "Name for this look");
        var hint = new TextBlock { Text = "Name this look", Foreground = Faded(0x66), IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(11, 0, 0, 0) };
        name.TextChanged += (_, _) => hint.Visibility = name.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
        void Save()
        {
            if (name.Text.Trim().Length == 0) { name.Focus(); return; }
            Looks.Save(_s, name.Text);
            name.Text = "";
        }
        name.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Save(); e.Handled = true; } };
        var save = Push("Save", Save, "Keeps the look as it is now");
        save.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(save, Dock.Right);
        var box = new Grid { Children = { name, hint } };
        part.Children.Add(new DockPanel { Margin = new Thickness(0, 0, 0, 8), Children = { save, box } });
        part.Children.Add(list);
        string? shown = null;
        _loads.Add(() =>
        {
            string now = string.Join("\n", _s.Presets.Select(p => p.Name));
            if (now == shown) return;
            shown = now;
            list.Children.Clear();
            if (_s.Presets.Count == 0) list.Children.Add(Note("Looks you save appear here. A click loads one."));
            foreach (var p in _s.Presets.ToList())
            {
                var load = Push(p.Name, () => { Looks.Put(_s, p.Look); _s.Update(); }, "Load this look");
                load.MaxWidth = 250;
                var drop = Glyph("\uE711", $"Delete {p.Name}", () => { _s.Presets.Remove(p); _s.Update(); }, 24);
                drop.FontSize = 9;
                drop.VerticalAlignment = VerticalAlignment.Center;
                drop.Margin = new Thickness(3, 0, 0, 0);
                list.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 10, 8), Children = { load, drop } });
            }
        });
    }

    void BuildTiming(Panel part)
    {
        var value = new TextBlock { Width = 62, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        void By(double seconds) => _s.SetOffset(_media.Track, _s.OffsetFor(_media.Track) + seconds);
        row.Children.Add(Push("Sooner", () => By(-0.1), "0.1 s sooner"));
        row.Children.Add(value);
        row.Children.Add(Push("Later", () => By(0.1), "0.1 s later"));
        var zero = Glyph("\uE777", "Back to 0", () => _s.SetOffset(_media.Track, 0), 28);
        zero.Margin = new Thickness(10, 0, 0, 0);
        row.Children.Add(zero);
        Add(part, "Timing", row).ToolTip = "For this song. Afterglow remembers it.";
        _loads.Add(() =>
        {
            double o = _s.OffsetFor(_media.Track);
            value.Text = o.ToString("+0.0;\u22120.0;0.0", CultureInfo.CurrentCulture) + " s";
            row.IsEnabled = _media.Track is not null;
            zero.IsEnabled = o != 0;
        });
    }

    FrameworkElement FontChoice()
    {
        var grid = Choice(TextFace.All.Select(f => (f.Name, f.Name)), () => TextFace.Find(_s.Font).Name, v => _s.Font = v, 2);
        foreach (var (b, f) in grid.Children.Cast<RadioButton>().Zip(TextFace.All)) (b.FontFamily, b.FontSize) = (new FontFamily(f.Family), 13);
        return grid;
    }

    FrameworkElement Wheels()
    {
        var both = new UniformGrid { Margin = new Thickness(0, 8, 0, 8) };
        var stacks = new List<StackPanel>();
        foreach (bool first in new[] { true, false })
        {
            var wheel = new ColorWheel { Width = 116, Height = 116 };
            var bright = new Slider { Style = (Style)Find("GlassSlider"), Width = 124, Margin = new Thickness(0, 8, 0, 0), Minimum = 10, Maximum = 100, IsMoveToPointEnabled = true, ToolTip = "Brightness" };
            AutomationProperties.SetName(wheel, first ? "First colour" : "Second colour");
            AutomationProperties.SetName(bright, first ? "Brightness of the first colour" : "Brightness of the second colour");
            string Hex() { var c = Palette.FromHsv(wheel.Hue, wheel.Strength, bright.Value / 100); return $"#{c.R:X2}{c.G:X2}{c.B:X2}"; }
            void Pick() => Apply(() => { if (first) _s.Color1 = Hex(); else _s.Color2 = Hex(); });
            wheel.Picked += Pick;
            bright.ValueChanged += (_, _) => Pick();
            _loads.Add(() =>
            {
                // A grey or black has no hue, so the wheel keeps its own idea of the colour unless it was changed elsewhere.
                if (Hex() == (first ? _s.Color1 : _s.Color2)) return;
                var c = first ? _s.CustomPair.A : _s.CustomPair.B;
                var (h, s, v) = Palette.ToHsv(c.R, c.G, c.B);
                wheel.Show(h, s);
                bright.Value = v * 100;
            });
            var stack = new StackPanel { Children = { wheel, bright } };
            stacks.Add(stack);
            both.Children.Add(stack);
        }
        _loads.Add(() =>
        {
            both.Visibility = _s.CustomColors ? Visibility.Visible : Visibility.Collapsed;
            stacks[1].Visibility = _s.TwoColors ? Visibility.Visible : Visibility.Collapsed;
            both.Columns = _s.TwoColors ? 2 : 1;
        });
        return both;
    }

    // ---- building blocks ----

    static SolidColorBrush Faded(byte alpha) { var b = new SolidColorBrush(Color.FromArgb(alpha, 255, 255, 255)); b.Freeze(); return b; }
    object Find(string key) => FindResource(key);

    /// <summary>A part with a name that opens and closes it.</summary>
    StackPanel Part(string name)
    {
        var body = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        var head = new ToggleButton { Style = (Style)Find("PartHead"), Content = name, IsChecked = Open.Contains(name) };
        void Show() { bool on = head.IsChecked == true; body.Visibility = on ? Visibility.Visible : Visibility.Collapsed; if (on) Open.Add(name); else Open.Remove(name); }
        head.Click += (_, _) => Show();
        Show();
        _parts.Children.Add(head);
        _parts.Children.Add(body);
        _parts.Children.Add(new Border { Height = 1, Background = Faded(0x1C) });
        return body;
    }

    internal IEnumerable<ToggleButton> Heads => _parts.Children.OfType<ToggleButton>();

    FrameworkElement Add(Panel part, string label, FrameworkElement what)
    {
        var row = new DockPanel { MinHeight = 36, Margin = new Thickness(0, 1, 0, 1) };
        row.Children.Add(new TextBlock { Text = label, Width = 92, VerticalAlignment = VerticalAlignment.Center });
        what.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(what);
        part.Children.Add(row);
        return row;
    }

    /// <summary>One of a few choices.</summary>
    UniformGrid Choice<T>(IEnumerable<(string Name, T Value)> choices, Func<T> get, Action<T> set, int columns = 0)
    {
        var grid = new UniformGrid { Columns = columns };
        if (columns == 0) grid.Rows = 1;
        string group = Guid.NewGuid().ToString();
        foreach (var (name, value) in choices)
        {
            var b = new RadioButton { Style = (Style)Find("Segment"), GroupName = group, Content = name };
            b.Checked += (_, _) => Apply(() => set(value));
            _loads.Add(() => b.IsChecked = Equals(get(), value));
            grid.Children.Add(b);
        }
        return grid;
    }

    FrameworkElement Slide(string name, double from, double to, double step, Func<double> get, Action<double> set, Func<double, string> show)
    {
        var value = new TextBlock { Width = 52, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Foreground = Faded(0x99) };
        var slider = new Slider { Style = (Style)Find("GlassSlider"), Minimum = from, Maximum = to, TickFrequency = step, IsSnapToTickEnabled = true, SmallChange = step, LargeChange = step * 4, IsMoveToPointEnabled = true };
        AutomationProperties.SetName(slider, name);
        slider.ValueChanged += (_, e) => Apply(() => set(Math.Round(e.NewValue / step) * step));
        _loads.Add(() => { double v = get(); slider.Value = v; value.Text = show(v); });
        DockPanel.SetDock(value, Dock.Right);
        return new DockPanel { Children = { value, slider } };
    }

    FrameworkElement Toggle(string name, Func<bool> get, Action<bool> set)
    {
        var box = new CheckBox { Style = (Style)Find("Switch"), HorizontalAlignment = HorizontalAlignment.Right };
        AutomationProperties.SetName(box, name);
        box.Click += (_, _) => Apply(() => set(box.IsChecked == true));
        _loads.Add(() => box.IsChecked = get());
        return box;
    }

    Button Push(string text, Action action, string? tip = null)
    {
        var b = new Button { Style = (Style)Find("GlassButton"), Content = new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = Brushes.White }, Height = 30, Padding = new Thickness(14, 0, 14, 0), FontSize = 12.5, HorizontalAlignment = HorizontalAlignment.Left, ToolTip = tip };
        AutomationProperties.SetName(b, text);
        b.Click += (_, _) => action();
        return b;
    }

    Button Glyph(string glyph, string name, Action action, double size = 34)
    {
        var b = new Button { Style = (Style)Find("IconButton"), Content = glyph, Width = size, Height = size, FontSize = size * 0.38, ToolTip = name };
        AutomationProperties.SetName(b, name);
        b.Click += (_, _) => action();
        return b;
    }

    static TextBlock Note(string text) => new() { Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap, Opacity = 0.62, Margin = new Thickness(0, 4, 0, 4) };
}
