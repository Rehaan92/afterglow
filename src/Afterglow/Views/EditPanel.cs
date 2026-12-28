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

    readonly SongList? _songs;
    readonly ScrollViewer _scroll;

    public EditPanel(Settings settings, MediaSource media, LookHistory? history, Func<LyricsWindow?> stage, SongList? songs = null)
    {
        (_s, _media, _history, _stage, _songs) = (settings, media, history, stage, songs);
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
        _scroll = new ScrollViewer { Content = _parts, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        var all = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        all.Children.Add(top);
        all.Children.Add(_scroll);
        Content = all;

        Load();
        settings.Changed += Load;
        media.TrackChanged += Load;
        if (history is not null) history.Changed += Load;
        if (songs is not null) songs.Spotify.Changed += Load;
    }

    /// <summary>The panel has been closed.</summary>
    public void Stop()
    {
        _s.Changed -= Load;
        _media.TrackChanged -= Load;
        if (_history is not null) _history.Changed -= Load;
        if (_songs is not null) _songs.Spotify.Changed -= Load;
        _preview.Detach();
    }

    internal LivePreview Preview => _preview;

    /// <summary>Opens a part and scrolls to it.</summary>
    internal void Go(string part)
    {
        if (_parts.Children.OfType<ToggleButton>().FirstOrDefault(h => part.Equals(h.Content)) is not { } head) return;
        if (head.IsChecked != true) { head.IsChecked = true; head.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }
        Dispatcher.BeginInvoke(() => _scroll.ScrollToVerticalOffset(head.TranslatePoint(default, _parts).Y), System.Windows.Threading.DispatcherPriority.Loaded);
    }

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
        new("Visualizer", () => _stage()?.RingPlace, (x, y) => Apply(() => (_s.RingX, _s.RingY) = (x, y)), () => Apply(() => (_s.RingX, _s.RingY) = (null, null))),
    ];

    /// <summary>A planet of the solar system: the camera flies there. Anywhere else, or the same planet again: back to all of them.</summary>
    bool Click(Point p)
    {
        if (_s.Background != LyricsBackground.Space || _s.Space != SpaceBody.SolarSystem || _stage()?.Space is not { } space) return false;
        var there = space.PlanetAt(p);
        if (there == _s.SpaceFocus) there = null;
        if (there == _s.SpaceFocus) return false;
        Apply(() => _s.SpaceFocus = there);
        return true;
    }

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
        Add(screens, "Live wallpaper", Toggle("Live wallpaper", () => _s.Wallpaper, v => _s.Wallpaper = v));
        screens.Children.Add(Note("Shows the lyrics screen behind your desktop icons."));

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
        var show = Choice(Backgrounds, () => _s.Background, v => _s.Background = v, 3);
        Add(back, "Show", show);
        show.Children.OfType<RadioButton>().First(b => (string)b.Content == "Space").Click += (_, _) => SpacePicker.Open(_s, Window.GetWindow(this));
        BuildSpace(back);
        Add(back, "Particles", Choice(Enum.GetValues<ParticleLevel>().Select(v => (v.ToString(), v)), () => _s.Particles, v => _s.Particles = v));

        BuildRing(Part("Visualizer"));
        var clock = Part("Clock");
        Add(clock, "Show", Choice(Clocks, () => _s.Clock, v => _s.Clock = v, 3));
        var away = Note("The song list is in the bottom left corner, so the clock is shown above, on the left.");
        clock.Children.Add(away);
        _loads.Add(() => away.Visibility = _s.Clock == ClockPlace.BottomLeft && _s.Orbit ? Visibility.Visible : Visibility.Collapsed);
        if (_songs is not null) BuildSongs(Part("Song list"), _songs);

        var edge = Part("Edge light");
        Add(edge, "Edge light", Toggle("Edge light", () => _s.Glow, v => _s.Glow = v));
        Add(edge, "Animation", Choice(GlowModes, () => _s.Mode, v => _s.Mode = v, 3));
        var flash = new StackPanel();
        Add(flash, "Flash", Toggle("Flash on strong beats", () => _s.FlashOn, v => _s.FlashOn = v));
        Add(flash, "Strength", Slide("Strength of the flash", 0, 100, 5, () => _s.FlashStrength * 100, v => _s.FlashStrength = v / 100, v => $"{v:0}%"));
        flash.Children.Add(Note("The border glows softly on strong beats, never more than twice a second."));
        edge.Children.Add(flash);
        _loads.Add(() => flash.Visibility = _s.Mode == GlowMode.Flash ? Visibility.Visible : Visibility.Collapsed);
        Add(edge, "Brightness", Slide("Brightness of the edge light", 20, 150, 5, () => _s.Intensity * 100, v => _s.Intensity = v / 100, v => $"{v:0}%"));
        Add(edge, "Thickness", Slide("Thickness of the edge light", 1, 10, 0.5, () => _s.Thickness, v => _s.Thickness = v, v => $"{v:0.#} px"));
        Add(edge, "Glow spread", Slide("Spread of the edge light", 20, 220, 5, () => _s.Spread, v => _s.Spread = v, v => $"{v:0} px"));
    }

    internal static readonly (string, LyricsStyle)[] LyricsStyles = [.. Enum.GetValues<LyricsStyle>().Select(v => (v.ToString(), v))];
    internal static readonly (string, LyricsBackground)[] Backgrounds = [("Black", LyricsBackground.Black), ("Album art", LyricsBackground.AlbumArt), ("Blurred art", LyricsBackground.BlurredArt), ("Space", LyricsBackground.Space), ("My photo", LyricsBackground.Photo)];
    internal static readonly (string, GlowMode)[] GlowModes = [.. Enum.GetValues<GlowMode>().Select(v => (v == GlowMode.Flash ? "Beat Flash" : v.ToString(), v))];
    static readonly (string, ClockPlace)[] Clocks = [("Large", ClockPlace.Large), ("Top left", ClockPlace.TopLeft), ("Top right", ClockPlace.TopRight), ("Off", ClockPlace.Off), ("Bottom left", ClockPlace.BottomLeft), ("Bottom right", ClockPlace.BottomRight)];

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
            var stack = first ? OneWheel("First colour", () => _s.Color1, v => _s.Color1 = v) : OneWheel("Second colour", () => _s.Color2, v => _s.Color2 = v);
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

    // ---- space and photos ----

    void BuildSpace(Panel part)
    {
        var space = new StackPanel();
        var photos = new WrapPanel { Margin = new Thickness(0, 4, 0, 4) };
        var both = new StackPanel();
        part.Children.Add(space);
        part.Children.Add(photos);
        part.Children.Add(both);
        _loads.Add(() =>
        {
            space.Visibility = _s.Background == LyricsBackground.Space ? Visibility.Visible : Visibility.Collapsed;
            photos.Visibility = _s.Background == LyricsBackground.Photo ? Visibility.Visible : Visibility.Collapsed;
            both.Visibility = _s.Background is LyricsBackground.Space or LyricsBackground.Photo ? Visibility.Visible : Visibility.Collapsed;
        });

        Add(space, "Match the song", Toggle("Match the song", () => _s.SpaceMatch, v => _s.SpaceMatch = v));
        var why = Note("");
        space.Children.Add(why);
        _loads.Add(() => why.Text = _s.SpaceMatch && _s.MatchNote is { } n ? "Now: " + n : "Chooses the best picture, view and colours for each song, from its cover and its words.");

        // The picture menu
        string group = Guid.NewGuid().ToString();
        foreach (var (title, choices) in SpaceChoice.All)
        {
            space.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, Margin = new Thickness(2, 6, 0, 0) });
            var tiles = new UniformGrid { Columns = 4, Margin = new Thickness(-2, 4, -2, 4) };
            foreach (var c in choices)
            {
                var b = Tile(group, c.Name, () => SpaceChoice.Picture(c.Thumb));
                b.Checked += (_, _) => Apply(() => c.Choose(_s));
                _loads.Add(() => b.IsChecked = c.Is(_s));
                tiles.Children.Add(b);
            }
            space.Children.Add(tiles);
        }
        var view = Add(space, "View", Choice(Enum.GetValues<SpaceAngle>().Select(v => (v.Name(), v)), () => _s.SpaceView, v => _s.SpaceView = v, 2));
        var fly = Note("Click a planet in the picture above to fly there. Click beside it to come back.");
        space.Children.Add(fly);
        _loads.Add(() =>
        {
            view.Visibility = _s.Space.IsPlanet() ? Visibility.Visible : Visibility.Collapsed;
            fly.Visibility = _s.Space == SpaceBody.SolarSystem ? Visibility.Visible : Visibility.Collapsed;
        });

        // Photos
        string? shown = null;
        string group2 = Guid.NewGuid().ToString();
        _loads.Add(() =>
        {
            string now = string.Join("|", _s.Photos);
            if (now != shown)
            {
                shown = now;
                photos.Children.Clear();
                foreach (var photo in _s.Photos.ToList())
                {
                    var b = Tile(group2, "", () => Small(photo));
                    (b.Width, b.Tag) = (84, photo);
                    AutomationProperties.SetName(b, "Photo " + (_s.Photos.IndexOf(photo) + 1));
                    b.Checked += (_, _) => Apply(() => _s.Photo = photo);
                    var menu = new MenuItem { Header = "Remove this photo" };
                    menu.Click += (_, _) => Apply(() => { _s.Photos.Remove(photo); if (_s.Photo == photo) _s.Photo = _s.Photos.FirstOrDefault(); Sky.DropPhoto(photo); });
                    b.ContextMenu = new ContextMenu { Items = { menu } };
                    b.ToolTip = "Right-click to remove it";
                    photos.Children.Add(b);
                }
                var add = Push("Add photos", AddPhotos, "Afterglow keeps a copy, so you can move the original");
                add.Margin = new Thickness(2, 6, 0, 6);
                photos.Children.Add(add);
            }
            foreach (var b in photos.Children.OfType<RadioButton>()) b.IsChecked = (string)b.Tag == _s.Photo;
        });

        Add(both, "Motion", Choice(Enum.GetValues<SpaceMotion>().Select(v => (v.Name(), v)), () => _s.SpaceMotion, v => _s.SpaceMotion = v, 2));
        Add(both, "Filter", Choice(Enum.GetValues<SpaceFilter>().Select(v => (v.Name(), v)), () => _s.SpaceFilter, v => _s.SpaceFilter = v, 2));
        var strength = Add(both, "Strength", Slide("Strength of the filter", 0, 100, 5, () => _s.FilterStrength * 100, v => _s.FilterStrength = v / 100, v => $"{v:0}%"));
        _loads.Add(() => strength.IsEnabled = _s.SpaceFilter != SpaceFilter.Natural);
        Add(both, "Brightness", Slide("Brightness of the background", 40, 160, 5, () => _s.SpaceBrightness * 100, v => _s.SpaceBrightness = v / 100, v => $"{v:0}%"));
        Add(both, "Blur", Slide("Blur of the background", 0, 100, 5, () => _s.SpaceBlur * 100, v => _s.SpaceBlur = v / 100, v => $"{v:0}%"));
        var shuffle = Add(both, "Shuffle", Choice([("Off", SpaceShuffle.Off), ("Every song", SpaceShuffle.EverySong), ("Few minutes", SpaceShuffle.EveryFewMinutes)], () => _s.SpaceShuffle, v => _s.SpaceShuffle = v));
        shuffle.ToolTip = "Another planet, or another of your photos";
        _loads.Add(() => shuffle.Visibility = _s.SpaceMatch && _s.Background == LyricsBackground.Space ? Visibility.Collapsed : Visibility.Visible);
        var credits = Push("Where the pictures come from", () => CreditsWindow.Open(Window.GetWindow(this)));
        credits.Margin = new Thickness(0, 6, 0, 8);
        space.Children.Add(credits);
    }

    void BuildRing(Panel part)
    {
        Add(part, "Visualizer", Toggle("Visualizer", () => _s.Ring, v => _s.Ring = v));
        var more = new StackPanel();
        part.Children.Add(more);
        _loads.Add(() => more.Visibility = _s.Ring ? Visibility.Visible : Visibility.Collapsed);
        var tiles = new UniformGrid { Columns = 4, Margin = new Thickness(-2, 6, -2, 6) };
        string group = Guid.NewGuid().ToString();
        var discs = Sky.Bodies.Keys.OrderBy(b => b == SpaceBody.Moon ? 0 : 1).Select(b => (SpaceBody?)b).ToList();
        discs.Insert(1, null);
        foreach (var disc in discs)
        {
            var b = Tile(group, disc?.Name() ?? "Album cover", () => disc is { } d ? new System.Windows.Media.Imaging.BitmapImage(new Uri($"pack://application:,,,/Afterglow;component/Assets/sky/thumb-{d.ToString().ToLowerInvariant()}.jpg")) : _media.Art?.Image);
            b.Checked += (_, _) => Apply(() => _s.RingDisc = disc);
            _loads.Add(() => { b.IsChecked = _s.RingDisc == disc; if (disc is null && _media.Art?.Image is { } art && (b.Background as ImageBrush)?.ImageSource != art) b.Background = new ImageBrush(art) { Stretch = Stretch.UniformToFill }; });
            tiles.Children.Add(b);
        }
        more.Children.Add(tiles);
        Add(more, "Spin slowly", Toggle("Spin slowly", () => _s.RingSpin, v => _s.RingSpin = v));
        Add(more, "Size", Slide("Size of the visualizer", 50, 200, 5, () => _s.RingSize * 100, v => _s.RingSize = v / 100, v => $"{v:0}%"));
        Point At() => _stage()?.RingPlace is { } r ? new Point(_s.RingX ?? r.X + r.Width / 2, _s.RingY ?? r.Y + r.Height / 2) : new Point(_s.RingX ?? 0.5, _s.RingY ?? 0.57);
        Add(more, "Left to right", Slide("Visualizer, left to right", 5, 95, 1, () => At().X * 100, v => { double y = At().Y; (_s.RingX, _s.RingY) = (v / 100, y); }, v => $"{v:0}%"));
        Add(more, "Top to bottom", Slide("Visualizer, top to bottom", 5, 95, 1, () => At().Y * 100, v => { double x = At().X; (_s.RingX, _s.RingY) = (x, v / 100); }, v => $"{v:0}%"));
        Add(more, "Bars", Slide("Number of bars", 40, 240, 4, () => _s.RingBars, v => _s.RingBars = (int)v, v => $"{v:0}"));
        Add(more, "Bar length", Slide("Length of the bars", 30, 200, 5, () => _s.RingLength * 100, v => _s.RingLength = v / 100, v => $"{v:0}%"));
        Add(more, "Glow", Slide("Glow of the visualizer", 0, 150, 5, () => _s.RingGlow * 100, v => _s.RingGlow = v / 100, v => $"{v:0}%"));
        Add(more, "Colour", Choice([("Album", RingColor.Album), ("White", RingColor.White), ("My colour", RingColor.MyColour)], () => _s.RingColor, v => _s.RingColor = v));
        var wheel = OneWheel("Colour of the bars", () => _s.RingOwn, v => _s.RingOwn = v);
        wheel.Margin = new Thickness(0, 8, 0, 8);
        more.Children.Add(wheel);
        _loads.Add(() => wheel.Visibility = _s.RingColor == RingColor.MyColour ? Visibility.Visible : Visibility.Collapsed);
    }

    void BuildSongs(Panel part, SongList songs)
    {
        Add(part, "Song list", Toggle("Song list", () => _s.Orbit, v => _s.Orbit = v));
        part.Children.Add(Note("Songs around a small moon in the bottom left corner. Afterglow keeps the songs you have played on this PC only."));
        var clear = Push("Clear the list", songs.History.Clear, "Forgets the songs you have played");
        clear.Margin = new Thickness(0, 6, 0, 10);
        part.Children.Add(clear);

        // Spotify, for the songs to come
        var state = Note("");
        var steps = new StackPanel();
        steps.Children.Add(Note("With Spotify Premium you can choose songs here, and the list shows the ones that come next. You need a free Client ID from Spotify:"));
        steps.Children.Add(Note("1. Open Spotify's dashboard, log in and choose \u201CCreate app\u201D.\n2. Any name will do. Tick \u201CWeb API\u201D.\n3. Paste this as the Redirect URI:"));
        var address = new TextBox { Style = (Style)Find("GlassBox"), Text = Spotify.RedirectUri, IsReadOnly = true, Margin = new Thickness(0, 4, 0, 4) };
        AutomationProperties.SetName(address, "Redirect URI");
        steps.Children.Add(address);
        steps.Children.Add(Note("4. Save, copy the Client ID and paste it here:"));
        var id = new TextBox { Style = (Style)Find("GlassBox"), MaxLength = 64, Margin = new Thickness(0, 4, 0, 8), Text = _s.SpotifyClientId };
        AutomationProperties.SetName(id, "Client ID");
        id.TextChanged += (_, _) => Apply(() => _s.SpotifyClientId = id.Text.Trim());
        steps.Children.Add(id);
        var open = Push("Open the dashboard", () => Browse("https://developer.spotify.com/dashboard"), "developer.spotify.com/dashboard");
        var connect = Push("Connect Spotify", () => _ = songs.Spotify.ConnectAsync(id.Text), "Opens Spotify's own login page in your browser");
        connect.Margin = new Thickness(8, 0, 0, 0);
        steps.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6), Children = { open, connect } });
        steps.Children.Add(Note("You log in on Spotify's page in your browser. Afterglow never asks for your password. It can read what plays and start the song you choose, nothing else in your account."));
        var again = Push("Connect once more", () => _ = songs.Spotify.ConnectAsync(songs.Spotify.ClientId ?? ""), "Opens Spotify's own page in your browser");
        again.Margin = new Thickness(0, 0, 8, 0);
        var off = Push("Disconnect Spotify", songs.Spotify.Disconnect);
        part.Children.Add(state);
        part.Children.Add(steps);
        part.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0), Children = { again, off } });
        _loads.Add(() =>
        {
            bool on = songs.Spotify.Connected;
            state.Text = songs.Spotify.Problem ?? (songs.Spotify.Waiting ? "Waiting for you to log in on Spotify's page in your browser\u2026" : !on ? "" : songs.Spotify.CanPlay ? "Connected to Spotify. Choose songs with the Songs button, or click one around the moon. The songs to come are shown while Spotify plays." : "Connected to Spotify. " + Spotify.Again);
            state.Visibility = state.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            steps.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
            off.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            again.Visibility = on && !songs.Spotify.CanPlay && !songs.Spotify.Waiting ? Visibility.Visible : Visibility.Collapsed;
            connect.IsEnabled = !songs.Spotify.Waiting && Spotify.IsClientId(id.Text.Trim());
        });
    }

    static void Browse(string url)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Write("Browser", ex); }
    }

    StackPanel OneWheel(string name, Func<string> get, Action<string> set)
    {
        var wheel = new ColorWheel { Width = 116, Height = 116 };
        var bright = new Slider { Style = (Style)Find("GlassSlider"), Width = 124, Margin = new Thickness(0, 8, 0, 0), Minimum = 10, Maximum = 100, IsMoveToPointEnabled = true, ToolTip = "Brightness" };
        AutomationProperties.SetName(wheel, name);
        AutomationProperties.SetName(bright, name + ", brightness");
        string Hex() { var c = Palette.FromHsv(wheel.Hue, wheel.Strength, bright.Value / 100); return $"#{c.R:X2}{c.G:X2}{c.B:X2}"; }
        wheel.Picked += () => Apply(() => set(Hex()));
        bright.ValueChanged += (_, _) => Apply(() => set(Hex()));
        _loads.Add(() =>
        {
            // A grey or black has no hue, so the wheel keeps its own idea of the colour unless it was changed elsewhere.
            if (Hex() == get()) return;
            var c = (Color)ColorConverter.ConvertFromString(get());
            var (h, s, v) = Palette.ToHsv(c.R, c.G, c.B);
            wheel.Show(h, s);
            bright.Value = v * 100;
        });
        return new StackPanel { Children = { wheel, bright } };
    }

    static System.Windows.Media.Imaging.BitmapSource? Small(string photo)
    {
        try
        {
            var b = new System.Windows.Media.Imaging.BitmapImage();
            b.BeginInit();
            (b.CacheOption, b.DecodePixelWidth, b.UriSource) = (System.Windows.Media.Imaging.BitmapCacheOption.OnLoad, 200, new Uri(photo));
            b.EndInit();
            b.Freeze();
            return b;
        }
        catch (Exception ex) { Log.Write("Photo", ex); return null; }
    }

    void AddPhotos()
    {
        var ask = new Microsoft.Win32.OpenFileDialog { Title = "Photos for the background", Filter = "Pictures|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff;*.webp;*.heic", Multiselect = true };
        if (ask.ShowDialog(Window.GetWindow(this)) == true) AddPhotos(ask.FileNames);
    }

    internal void AddPhotos(IEnumerable<string> files)
    {
        var added = files.Select(Sky.AddPhoto).OfType<string>().ToList();
        if (added.Count == 0) return;
        Apply(() => { _s.Photos.AddRange(added); (_s.Photo, _s.Background) = (added[0], LyricsBackground.Photo); });
    }

    /// <summary>A small picture with a name under it.</summary>
    RadioButton Tile(string group, string name, Func<ImageSource?> picture)
    {
        ImageSource? image = null;
        try { image = picture(); } catch (Exception ex) { Log.Write("Picture menu", ex); }
        var b = new RadioButton { Style = (Style)Find("Tile"), GroupName = group, Content = name, Background = image is null ? Faded(0x22) : new ImageBrush(image) { Stretch = Stretch.UniformToFill } };
        if (name.Length > 0) AutomationProperties.SetName(b, name);
        return b;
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
