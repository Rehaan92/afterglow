using System.Drawing;
using System.IO;
using System.Windows.Forms;
using Afterglow.Core;
using Afterglow.Services;
using Afterglow.Views;

/// <summary>The menu of the tray icon, without showing it.</summary>
static class MenuChecks
{
    sealed class Quiet : Form { protected override bool ShowWithoutActivation => true; }

    public static async Task RunAsync(Action<string, bool, string> check, string? dir)
    {
        var laptop = new Display("fake1", "Laptop", -20000, -20000, 1920, 1200, 1.5, true) { Key = "laptop" };
        var monitor = new Display("fake2", "Monitor", -26000, -20000, 2560, 1440, 1.0, false) { Key = "monitor" };
        Display.Pretend = [laptop, monitor];
        var s = new Settings { InMemoryOnly = true };
        int changes = 0; s.Changed += () => changes++;
        var called = new List<string>();
        Page? page = Page.Lyrics;
        MenuActions Actions() => new(() => called.Add("panel"), () => called.Add("player"), () => called.Add("glow"), () => called.Add("lyrics"), () => called.Add("cover"), () => called.Add("settings"), () => called.Add("quit"), () => page);
        using var menu = new StyleMenu(s, Actions());

        ToolStripMenuItem Find(ToolStripItemCollection items, string text) => items.OfType<ToolStripMenuItem>().First(i => i.Text == text);
        ToolStripMenuItem Path_(params string[] names) { var at = Find(menu.Items, names[0]); foreach (var n in names.Skip(1)) at = Find(at.DropDownItems, n); return at; }
        // Exactly one tick, on the one that was clicked, and the setting has changed at once
        bool Try<T>(string[] group, (string Name, T Value)[] all, Func<T> get)
        {
            bool ok = Path_(group).DropDownItems.OfType<ToolStripMenuItem>().Count(i => i.Checked) == 1;
            foreach (var (name, value) in all)
            {
                int before = changes;
                Path_([.. group, name]).PerformClick();
                ok &= changes == before + 1 && Equals(get(), value) && Path_(group).DropDownItems.OfType<ToolStripMenuItem>().Where(i => i.Checked).Select(i => i.Text).SequenceEqual([name]);
            }
            return ok;
        }
        check("lyrics style", Try(["Lyrics style"], [("Constellation", LyricsStyle.Constellation), ("Chat", LyricsStyle.Chat), ("Fisheye", LyricsStyle.Fisheye), ("Focus", LyricsStyle.Focus)], () => s.Style), "");
        check("background", Try(["Background"], [("Black", LyricsBackground.Black), ("Blurred art", LyricsBackground.BlurredArt), ("Album art", LyricsBackground.AlbumArt)], () => s.Background), "");
        check("particles", Try(["Background", "Particles"], [("Off", ParticleLevel.Off), ("Heavy", ParticleLevel.Heavy), ("Light", ParticleLevel.Light)], () => s.Particles), "");
        check("icon style", Try(["Icon style"], [("Colour emoji", IconStyle.Emoji), ("Matching icons", IconStyle.Matching), ("Mixed", IconStyle.Mixed)], () => s.Icons), "");
        check("six fonts, all of them on this PC", Try(["Font"], [.. TextFace.All.Reverse().Select(f => (f.Name, f.Name))], () => s.Font) && TextFace.All.Count == 6 && TextFace.All.All(f => new Font(f.Family, 10).Name == f.Family), string.Join(", ", TextFace.All.Select(f => f.Family)));
        check("each display", Try(["Displays", "Display 2 (main)".Replace("2 (main)", "2")], [("Album art", ScreenRole.AlbumArt), ("Edge light only", ScreenRole.EdgeOnly), ("Lyrics", ScreenRole.Lyrics)], () => Screens.Roles(s)[1].Role) && Screens.Roles(s)[0].Role == ScreenRole.Lyrics, "");
        Display.Pretend = [laptop]; menu.Load();
        check("one display: its choices come straight away", Try(["Displays"], [("Cover page", ScreenRole.CoverPage), ("Lyrics", ScreenRole.Lyrics)], () => Screens.Roles(s)[0].Role), "");
        Display.Pretend = [laptop, monitor]; menu.Load();

        bool ok = true;
        foreach (var (names, get) in new (string[], Func<bool>)[] { (["Lyrics style", "Shuffle style"], () => s.Shuffle), (["Desktop lyrics"], () => s.Desktop), (["Keep screen awake"], () => s.KeepAwake) })
        {
            ok &= !get() && !Path_(names).Checked; Path_(names).PerformClick();
            ok &= get() && Path_(names).Checked; Path_(names).PerformClick(); ok &= !get();
        }
        check("shuffle, desktop lyrics and keep awake switch on and off", ok, "");
        var bar = menu.Items.OfType<ToolStripControlHost>().Single().Control.Controls.OfType<TrackBar>().Single();
        bar.Value = 125;
        check("text size slider", s.TextSize == 1.25, "");
        bar.Value = 100;
        foreach (var name in new[] { "Quick light panel", "Open player", "Edge light", "Cover page", "Lyrics view", "Settings", "Quit" }) Path_(name).PerformClick();
        check("everything else still works", called.SequenceEqual(["panel", "player", "glow", "cover", "lyrics", "settings", "quit"]) && Path_("Lyrics view").Checked && !Path_("Cover page").Checked && Path_("Edge light").Checked, "");

        var random = new Random(5);
        var style = LyricsStyle.Focus; bool never = true; var seen = new HashSet<LyricsStyle>();
        for (int i = 0; i < 200; i++) { var next = Settings.Another(style, random); never &= next != style; seen.Add(style = next); }
        check("shuffle: never the same style twice in a row, and all of them come up", never && seen.Count == 4, "");

        if (dir is not null)
        {
            void Draw(ToolStripDropDown m, string name)
            {
                m.CreateControl(); m.PerformLayout();
                var size = m.GetPreferredSize(Size.Empty); m.Size = size;
                using var b = new Bitmap(size.Width, size.Height);
                m.DrawToBitmap(b, new Rectangle(Point.Empty, size));
                b.Save(Path.Combine(dir, name + ".png"));
            }
            var slider = menu.Items.OfType<ToolStripControlHost>().Single().Control;
            using (var form = new Quiet { FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, Location = new Point(-20000, -20000), ShowInTaskbar = false, Size = slider.Size })
            {
                using var copy = new StyleMenu(s, Actions());
                var bar2 = copy.Items.OfType<ToolStripControlHost>().Single().Control;
                bar2.Parent = form; bar2.Visible = true; form.Show(); await Task.Delay(200);
                Console.WriteLine($"       slider: {string.Join("; ", bar2.Controls.Cast<Control>().Select(c => $"{c.GetType().Name} '{c.Text}' {c.Bounds} visible {c.Visible}"))}");
                using var b = new Bitmap(bar2.Width, bar2.Height);
                bar2.DrawToBitmap(b, new Rectangle(Point.Empty, bar2.Size));
                b.Save(Path.Combine(dir, "menu-size.png"));
            }
            Draw(menu, "menu"); Draw(Path_("Lyrics style").DropDown, "menu-style"); Draw(Path_("Font").DropDown, "menu-font"); Draw(Path_("Displays", "Display 2").DropDown, "menu-display");
        }
        await Task.Yield();
    }
}
