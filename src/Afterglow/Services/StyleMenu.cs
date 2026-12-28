using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using Afterglow.Core;
using Afterglow.Views;

namespace Afterglow.Services;

/// <summary>What the menu can do besides changing settings.</summary>
public sealed record MenuActions(Action Panel, Action Player, Action Glow, Action Lyrics, Action Cover, Action Settings, Action Quit, Func<Page?> Page, Action? Songs = null)
{
    public Action? Dj { get; init; }
    public Func<bool>? DjOn { get; init; }
}

/// <summary>
/// The menu of the tray icon. Every choice applies at once, and the menu stays open while styles are being tried out.
/// </summary>
public sealed class StyleMenu : ContextMenuStrip
{
    static readonly Color Back = Color.FromArgb(24, 23, 32), Lit = Color.FromArgb(52, 50, 68), Line = Color.FromArgb(58, 56, 74), Text_ = Color.FromArgb(236, 236, 242), Faint = Color.FromArgb(160, 160, 175);

    readonly Settings _s;
    readonly MenuActions _do;
    readonly List<Action> _ticks = [];
    readonly ToolStripMenuItem _displays, _swap;
    readonly TrackBar _size;
    readonly Label _sizeText;
    bool _loading;

    public StyleMenu(Settings settings, MenuActions actions)
    {
        (_s, _do) = (settings, actions);
        Renderer = new Look();
        (BackColor, ForeColor, ShowImageMargin, ShowCheckMargin) = (Back, Text_, false, true);

        // These lead somewhere else, so the menu goes away even if one of its lists is still open.
        ToolStripMenuItem Leave(string text, Action action) => Item(text, () => { Close(ToolStripDropDownCloseReason.CloseCalled); action(); });
        var open = Leave("Quick light panel", actions.Panel);
        open.Font = new Font(open.Font, FontStyle.Bold);
        Items.AddRange([open, Leave("Open player", actions.Player), .. actions.Songs is { } songs ? [Leave("Choose a song", songs)] : Array.Empty<ToolStripItem>(), .. actions.Dj is { } dj ? [View("AI DJ Mode", "Ctrl+Alt+J", dj, () => actions.DjOn?.Invoke() == true)] : Array.Empty<ToolStripItem>(), new ToolStripSeparator()]);

        var style = Group("Lyrics style", Enum.GetValues<LyricsStyle>().Select(v => (v.ToString(), v)), () => _s.Style, v => _s.Style = v);
        style.DropDownItems.Add(new ToolStripSeparator());
        style.DropDownItems.Add(Switch("Shuffle style", () => _s.Shuffle, v => _s.Shuffle = v, "A different style for each song"));
        style.ShortcutKeyDisplayString = "Ctrl+Alt+S";
        Items.Add(style);
        var background = Group("Background", [("Black", LyricsBackground.Black), ("Album art", LyricsBackground.AlbumArt), ("Blurred art", LyricsBackground.BlurredArt), ("Space", LyricsBackground.Space), ("My photo", LyricsBackground.Photo)], () => _s.Background, v => _s.Background = v);
        background.DropDownItems.OfType<ToolStripMenuItem>().First(i => i.Text == "Space").Click += (_, _) => { Close(ToolStripDropDownCloseReason.CloseCalled); SpacePicker.Open(_s, null); };
        background.DropDownItems.Add(new ToolStripSeparator());
        background.DropDownItems.Add(Group("Particles", Enum.GetValues<ParticleLevel>().Select(v => (v.ToString(), v)), () => _s.Particles, v => _s.Particles = v));
        background.DropDownItems.Add(Group("Space picture", Enum.GetValues<SpaceBody>().Select(v => (v.Name(), v)), () => _s.Space, v => (_s.Background, _s.Space, _s.SpaceFocus, _s.SpaceMatch) = (LyricsBackground.Space, v, null, false)));
        background.DropDownItems.Add(Switch("Match the song", () => _s.SpaceMatch && _s.Background == LyricsBackground.Space, v => { _s.SpaceMatch = v; if (v) _s.Background = LyricsBackground.Space; }, "Afterglow chooses the space background that suits each song"));
        Items.Add(background);
        Items.Add(Group("Icon style", [("Colour emoji", IconStyle.Emoji), ("Matching icons", IconStyle.Matching), ("Mixed", IconStyle.Mixed)], () => _s.Icons, v => _s.Icons = v));
        var fonts = Group("Font", TextFace.All.Select(f => (f.Name, f.Name)), () => TextFace.Find(_s.Font).Name, v => _s.Font = v);
        foreach (var (item, face) in fonts.DropDownItems.Cast<ToolStripMenuItem>().Zip(TextFace.All))
            item.Font = new Font(face.Family, Font.SizeInPoints * 1.25f, face.Weight.ToOpenTypeWeight() >= 600 ? FontStyle.Bold : FontStyle.Regular);
        Items.Add(fonts);

        _sizeText = new Label { ForeColor = Text_, BackColor = Back, TextAlign = ContentAlignment.MiddleLeft, Dock = DockStyle.Left, Width = LogicalToDeviceUnits(112) };
        _size = new TrackBar { Minimum = 60, Maximum = 140, SmallChange = 5, LargeChange = 10, TickStyle = TickStyle.None, AutoSize = false, BackColor = Back, Dock = DockStyle.Fill, AccessibleName = "Text size" };
        _size.ValueChanged += (_, _) => { if (!_loading) Apply(() => _s.TextSize = _size.Value / 100.0); };
        var bar = new Panel { BackColor = Back, Size = LogicalToDeviceUnits(new Size(250, 28)), Margin = Padding.Empty };
        bar.Controls.Add(_size);
        bar.Controls.Add(_sizeText);
        Items.Add(new ToolStripControlHost(bar) { AutoSize = false, Size = bar.Size, BackColor = Back, Margin = new Padding(0, 2, 0, 2) });

        _displays = new ToolStripMenuItem("Displays") { ForeColor = Text_ };
        Stay(_displays);
        Items.Add(_displays);
        Items.Add(Switch("Two screens", () => _s.TwoScreens, v => { _s.TwoScreens = v; Screens.SetTwo(_s, v); }, "The controls on one screen, the lyrics on the other"));
        _swap = Item("Swap screens", () => { Screens.Swap(_s); Load(); });
        _swap.ShortcutKeyDisplayString = "Ctrl+Alt+M";
        Items.Add(_swap);
        var desktop = Switch("Desktop lyrics", () => _s.Desktop, v => _s.Desktop = v, "The lyrics over your normal desktop");
        desktop.ShortcutKeyDisplayString = "Ctrl+Alt+D";
        Items.AddRange([new ToolStripSeparator(), desktop, Switch("Live wallpaper", () => _s.Wallpaper, v => _s.Wallpaper = v, "The lyrics screen behind your desktop icons"), Switch("Keep screen awake", () => _s.KeepAwake, v => _s.KeepAwake = v, "While music plays"), new ToolStripSeparator()]);

        ToolStripMenuItem View(string text, string key, Action action, Func<bool> on)
        {
            var i = Leave(text, action);
            i.ShortcutKeyDisplayString = key;
            _ticks.Add(() => i.Checked = on());
            return i;
        }
        Items.AddRange([
            View("Edge light", "Ctrl+Alt+G", actions.Glow, () => _s.Glow), View("Cover page", "Ctrl+Alt+C", actions.Cover, () => _do.Page() == Page.Cover), View("Lyrics view", "Ctrl+Alt+L", actions.Lyrics, () => _do.Page() == Page.Lyrics),
            new ToolStripSeparator(), Leave("Settings", actions.Settings), Leave("Quit", actions.Quit)]);

        // A click in one of the lists leaves everything open, so that the next style is one click away.
        Closing += (_, e) => { if (e.CloseReason == ToolStripDropDownCloseReason.ItemClicked && Items.OfType<ToolStripMenuItem>().Any(i => i.HasDropDownItems && i.DropDown.Visible)) e.Cancel = true; };
        Opening += (_, _) => Load();
        settings.Changed += OnChanged;
        Load();
    }

    void OnChanged() { if (Visible) Load(); }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _s.Changed -= OnChanged;
        base.Dispose(disposing);
    }

    static ToolStripMenuItem Item(string text, Action action) => new(text, null, (_, _) => action()) { ForeColor = Text_ };

    void Apply(Action change)
    {
        change();
        _s.Update();
        Load();
    }

    static void Stay(ToolStripMenuItem group)
    {
        group.DropDown.Closing += (_, e) => { if (e.CloseReason == ToolStripDropDownCloseReason.ItemClicked) e.Cancel = true; };
        (group.DropDown.BackColor, group.DropDown.Renderer) = (Back, new Look());
        if (group.DropDown is ToolStripDropDownMenu menu) (menu.ShowImageMargin, menu.ShowCheckMargin) = (false, true);
    }

    ToolStripMenuItem Switch(string text, Func<bool> get, Action<bool> set, string tip)
    {
        var item = Item(text, () => Apply(() => set(!get())));
        item.ToolTipText = tip;
        _ticks.Add(() => item.Checked = get());
        return item;
    }

    /// <summary>A list of which one is ticked.</summary>
    ToolStripMenuItem Group<T>(string text, IEnumerable<(string Name, T Value)> choices, Func<T> get, Action<T> set)
    {
        var group = new ToolStripMenuItem(text) { ForeColor = Text_ };
        foreach (var (name, value) in choices)
        {
            var item = Item(name, () => Apply(() => set(value)));
            _ticks.Add(() => item.Checked = Equals(get(), value));
            group.DropDownItems.Add(item);
        }
        Stay(group);
        return group;
    }

    /// <summary>Puts the ticks where they belong and lists the displays that are connected now.</summary>
    internal void Load()
    {
        _loading = true;
        foreach (var t in _ticks) t();
        _size.Value = (int)Math.Clamp(Math.Round(_s.TextSize * 100), 60, 140);
        _sizeText.Text = "  Text size  " + (_s.TextSize * 100).ToString("0", CultureInfo.CurrentCulture) + "%";
        var roles = Screens.Roles(_s);
        _swap.Enabled = Screens.Two(_s) is not null;
        string now = string.Join("|", roles.Select(r => r.Display));
        if (now != (string?)_displays.Tag)
        {
            _displays.Tag = now;
            _displays.DropDownItems.Clear();
            for (int i = 0; i < roles.Count; i++)
            {
                // With one display its choices come straight away.
                var list = _displays;
                if (roles.Count > 1)
                {
                    list = new ToolStripMenuItem(Screens.Label(i, roles.Count)) { ForeColor = Text_, ToolTipText = Screens.Details(roles[i].Display) };
                    Stay(list);
                    _displays.DropDownItems.Add(list);
                }
                var display = roles[i].Display;
                foreach (var (role, name, _) in Screens.Names) list.DropDownItems.Add(Item(name, () => { Screens.Choose(_s, display, role); Load(); }));
            }
        }
        for (int i = 0; i < roles.Count; i++)
        {
            var list = roles.Count > 1 ? (ToolStripMenuItem)_displays.DropDownItems[i] : _displays;
            for (int k = 0; k < Screens.Names.Length; k++) ((ToolStripMenuItem)list.DropDownItems[k]).Checked = Screens.Names[k].Role == roles[i].Role;
        }
        _loading = false;
    }

    sealed class Tones : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Back;
        public override Color ImageMarginGradientBegin => Back;
        public override Color ImageMarginGradientMiddle => Back;
        public override Color ImageMarginGradientEnd => Back;
        public override Color MenuBorder => Line;
        public override Color MenuItemBorder => Lit;
        public override Color MenuItemSelected => Lit;
        public override Color SeparatorDark => Line;
        public override Color SeparatorLight => Back;
    }

    sealed class Look() : ToolStripProfessionalRenderer(new Tones())
    {
        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e) { e.ArrowColor = Faint; base.OnRenderArrow(e); }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var r = e.ImageRectangle;
            float s = r.Height;
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var pen = new Pen(Color.FromArgb(255, 150, 205), Math.Max(1.6f, s * 0.13f)) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round, LineJoin = System.Drawing.Drawing2D.LineJoin.Round };
            e.Graphics.DrawLines(pen, [new PointF(r.X + s * .18f, r.Y + s * .52f), new PointF(r.X + s * .42f, r.Y + s * .76f), new PointF(r.X + s * .84f, r.Y + s * .26f)]);
        }
    }
}
