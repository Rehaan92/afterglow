using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Forms;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Afterglow.Core;
using Afterglow.Services;
using Afterglow.Views;
using Application = System.Windows.Application;
using RadioButton = System.Windows.Controls.RadioButton;
using ButtonBase = System.Windows.Controls.Primitives.ButtonBase;

/// <summary>The window with the pictures of space, and the drawn starry skies.</summary>
static class PickerChecks
{
    public static async Task RunAsync(Action<string, bool, string> check, string? dir)
    {
        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LyricsWindow.Quiet = true;
        var s = new Settings { InMemoryOnly = true, Background = LyricsBackground.Black, Space = SpaceBody.Mars };
        bool showing = false; int revealed = 0;
        (SpacePicker.Showing, SpacePicker.Reveal) = (() => showing, () => revealed++);
        static void Click(ButtonBase b) { if (b is RadioButton r) r.IsChecked = true; b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }

        // Every place where Space can be chosen opens it.
        using (var menu = new StyleMenu(s, new(() => { }, () => { }, () => { }, () => { }, () => { }, () => { }, () => { }, () => null)))
        {
            var background = menu.Items.OfType<ToolStripMenuItem>().First(i => i.Text == "Background");
            background.DropDownItems.OfType<ToolStripMenuItem>().First(i => i.Text == "Space").PerformClick();
        }
        check("Space in the tray menu opens the pictures", SpacePicker.Current is not null && s.Background == LyricsBackground.Space, "");
        var first = SpacePicker.Current;
        SpacePicker.Current?.Close();
        s.Background = LyricsBackground.Black;
        var light = new LightPanel(s, () => { }, () => { }, () => { });
        Click((RadioButton)((System.Windows.Controls.Panel)light.FindName("BackRow")).Children[(int)LyricsBackground.Space]);
        check("so does the quick light panel", SpacePicker.Current is { } second && second != first && s.Background == LyricsBackground.Space, "");
        SpacePicker.Current?.Close();
        light.Close();
        var media = new DemoMedia();
        var panel = new EditPanel(s, media, null, () => null);
        var host = new Window { Content = panel, Left = -20000, Top = -20000, Width = 384, Height = 900, ShowActivated = false, ShowInTaskbar = false };
        host.Show();
        static IEnumerable<T> All<T>(DependencyObject o) where T : DependencyObject => LogicalTreeHelper.GetChildren(o).OfType<DependencyObject>().SelectMany(c => (c is T t ? [t] : Array.Empty<T>()).Concat(All<T>(c)));
        var space = All<RadioButton>(panel).First(b => b.Content is "Space");
        Click(space);
        check("and the Edit panel, also when Space was chosen already", SpacePicker.Current is not null, "");
        check("the Edit panel has the same pictures", SpaceChoice.All.SelectMany(g => g.Choices).All(c => All<RadioButton>(panel).Any(b => c.Name.Equals(b.Content))), "");

        var picker = SpacePicker.Current!;
        SpacePicker.Open(s, null);
        check("a second click brings the same window", SpacePicker.Current == picker, "");
        bool each = true;
        int changes = 0; s.Changed += () => changes++;
        foreach (var (choice, tile) in picker.Tiles)
        {
            int before = changes;
            if (tile.IsChecked == true) { s.Space = SpaceBody.Nebula; s.SpaceFocus = null; s.Update(); if (choice.Body == SpaceBody.Nebula) s.Space = SpaceBody.Sun; s.Update(); }
            before = changes;
            Click(tile);
            each &= changes == before + 1 && s.Background == LyricsBackground.Space && s.Space == choice.Body && s.SpaceFocus == choice.Focus && picker.Tiles.Where(t => t.Tile.IsChecked == true).Select(t => t.Choice).SequenceEqual([choice]);
        }
        check($"each of the {picker.Tiles.Count} pictures is chosen with one click", each && picker.Tiles.Count == 19, "");
        (s.Space, s.SpaceMotion) = (SpaceBody.Earth, SpaceMotion.Still); s.Update();
        Click(picker.Tiles.First(t => t.Choice.Body == SpaceBody.ShootingStars).Tile);
        check("shooting stars move", s.SpaceMotion != SpaceMotion.Still, "");
        (s.Space, s.SpaceView) = (SpaceBody.Earth, SpaceAngle.Horizon); s.Update();
        await Task.Delay(300);
        var root = (FrameworkElement)picker.Content;
        var area = SystemParameters.WorkArea;
        check("it fits on the screen", picker.ActualHeight <= area.Height && picker.ActualWidth <= area.Width, $"{picker.ActualWidth:0}x{picker.ActualHeight:0} of {area.Width:0}x{area.Height:0}");
        var names = All<RadioButton>(picker).Where(b => b.Content is string).ToList();
        check("no name is cut off", names.All(b => { var t = new TextBlock { Text = (string)b.Content, FontFamily = b.FontFamily, FontSize = b.FontSize }; t.Measure(new Size(999, 99)); return t.DesiredSize.Width <= b.ActualWidth; }), "");
        if (dir is not null) { Save(picker, dir, "picker.png"); foreach (var h in panel.Heads) if (h.IsChecked != (string)h.Content is "Background") { h.IsChecked = (string)h.Content == "Background"; h.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); } await Task.Delay(200); Save(host, dir, "picker-panel.png"); }

        check("while the lyrics can't be seen, the button shows them", (string)picker.DoneButton.Content == "Show it", "");
        Click(picker.DoneButton);
        check("and closes the window", revealed == 1 && SpacePicker.Current is null, "");
        showing = true;
        SpacePicker.Open(s, null);
        check("otherwise it says Done", (string)SpacePicker.Current!.DoneButton.Content == "Done", "");
        Click(SpacePicker.Current.DoneButton);
        check("and only closes it", revealed == 1 && SpacePicker.Current is null, "");
        panel.Stop();
        host.Close();

        // The drawn skies
        foreach (var body in new[] { SpaceBody.Stars, SpaceBody.ShootingStars })
        {
            var r = new SpaceChecks.Rig(1280, 800);
            (r.S.Space, r.S.SpaceMotion) = (body, SpaceMotion.Still);
            await r.Settle();
            var scene = (StarScene)r.View.Scene!;
            double before = scene.Angle; int trails = scene.Trails;
            r.Step(0.5);
            check($"{body}: stands still when asked to", scene.Angle == before && scene.Trails == trails, "");
            r.S.SpaceMotion = SpaceMotion.SlowSpin;
            int most = 0, seen = 0;
            for (int i = 0; i < 1200; i++) { r.Step(1 / 30.0); most = Math.Max(most, scene.Trails); if (scene.Trails > 0) seen++; }
            check($"{body}: turns slowly{(body == SpaceBody.Stars ? "" : ", with a shooting star now and then")}", scene.Angle is > 5 and < 12 && (body == SpaceBody.Stars ? most == 0 : most is >= 1 and <= 3 && seen is > 150 and < 700), $"{scene.Angle:0.0} degrees, {seen / 12.0:0}% of the time");
            for (int i = 0; i < 400 && body == SpaceBody.ShootingStars && scene.Trails == 0; i++) r.Step(0.03);
            for (int i = 0; i < 8; i++) if (body == SpaceBody.ShootingStars) r.Step(0.03);
            var shot = r.Shot();
            var px = new byte[shot.PixelWidth * shot.PixelHeight * 4];
            shot.CopyPixels(px, shot.PixelWidth * 4, 0);
            int bright = 0, black = 0;
            for (int i = 0; i < px.Length; i += 4) { if (px[i + 1] > 90) bright++; if (px[i] + px[i + 1] + px[i + 2] < 6) black++; }
            check($"{body}: stars on a dark sky, up to every corner", bright is > 300 and < 40000 && black < px.Length / 4 / 50, $"{bright} bright, {black} black of {px.Length / 4}");
            if (dir is not null) SaveBits(shot, dir, $"sky-{body}.png");
        }
    }

    internal static void Save(Window w, string dir, string name)
    {
        var root = (FrameworkElement)w.Content;
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen()) { var all = new Rect(0, 0, root.ActualWidth, root.ActualHeight); dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x13, 0x12, 0x19)), null, all); dc.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None }, null, all); }
        var b = new RenderTargetBitmap((int)(root.ActualWidth * 1.5), (int)(root.ActualHeight * 1.5), 144, 144, PixelFormats.Pbgra32);
        b.Render(v);
        SaveBits(b, dir, name);
    }

    internal static void SaveBits(BitmapSource b, string dir, string name)
    {
        Directory.CreateDirectory(dir);
        var e = new PngBitmapEncoder();
        e.Frames.Add(BitmapFrame.Create(b));
        using var f = File.Create(Path.Combine(dir, name));
        e.Save(f);
    }
}
