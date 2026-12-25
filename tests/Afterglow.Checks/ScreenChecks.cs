using System.IO;
using System.Text.Json;
using System.Windows;
using Afterglow.Core;
using Afterglow.Services;
using Afterglow.Views;

/// <summary>Several displays, all of them pretend and far off screen.</summary>
static class ScreenChecks
{
    static readonly Display Laptop = new("fake1", "Laptop", -20000, -20000, 1920, 1200, 1.5, true) { Key = "laptop" }, Monitor = new("fake2", "Monitor", -26000, -20000, 2560, 1440, 1.0, false) { Key = "monitor" };

    public static async Task RunAsync(Action<string, bool, string> check, string? dir)
    {
        if (Application.Current is null) _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LyricsWindow.Quiet = true;
        Display.Pretend = [Laptop, Monitor];
        var s = new Settings { InMemoryOnly = true };
        var media = new SideControls.Script(true);
        await media.StartAsync();
        media.Paint(SideControls.Covers[3].Image);
        await Task.Delay(700);
        var view = new ScreenSet(media, s, new ColorFade(MediaSource.Now, media.Art!.Colors), () => { }, null);
        s.Changed += view.SettingsChanged;
        s.ScreenChosen += view.Show;
        int opened = 0; view.OpenChanged += () => opened++;
        view.SetLyrics(await Views.Words(DemoMedia.Lyrics), LyricsState.Found);
        LyricsWindow? On(Display d) => view.Windows.FirstOrDefault(w => w.Where?.Key == d.Key);
        async Task<bool> Until(Func<bool> f, double seconds = 5) { for (int i = 0; i < seconds * 50 && !f(); i++) await Task.Delay(20); return f(); }

        view.AskLyrics();
        await Task.Delay(300);
        check("at first only the main display shows the view", view.Windows.Count() == 1 && On(Laptop) is not null && opened == 1, "");
        view.Close();
        check("closing it", !view.IsOpen && view.Page is null && opened == 2, "");

        Screens.Choose(s, Laptop, ScreenRole.AlbumArt);
        Screens.Choose(s, Monitor, ScreenRole.Lyrics);
        await Task.Delay(300);
        check("choosing what a display shows opens it at once", view.Windows.Count() == 2 && On(Laptop)!.Role == ScreenRole.AlbumArt && On(Monitor)!.Role == ScreenRole.Lyrics, "");
        view.AskLyrics();
        await Until(() => view.Windows.All(w => w.Shift == 1));
        media.At(8.5);
        await Task.Delay(300);
        check("album art on one, lyrics on the other", On(Laptop)!.Scene is null && On(Monitor)!.Scene is not null, "");
        async Task Shot(string name)
        {
            if (dir is null) return;
            foreach (var (d, n) in new[] { (Laptop, "laptop"), (Monitor, "monitor") }) if (On(d) is { } w) Views.Save((FrameworkElement)w.Content, Path.Combine(dir, $"displays-{name}-{n}.png"), 0.4);
            await Task.Yield();
        }
        await Shot("art-lyrics");

        Screens.Choose(s, Laptop, ScreenRole.Lyrics);
        await Until(() => view.Windows.All(w => w.Scene is not null && w.Shift == 1));
        bool same = true; int moments = 0;
        for (double t = 6.8; t < 21; t += 0.37, moments++)
        {
            media.At(t);
            foreach (var w in view.Windows) w.Redraw();
            var a = On(Laptop)!; var b = On(Monitor)!;
            same &= a.PhraseStart == b.PhraseStart && a.Scene!.Shown.Select(x => x.Index).SequenceEqual(b.Scene!.Shown.Select(x => x.Index));
        }
        check("lyrics on both: the same words at the same moment", same, $"{moments} moments");
        On(Monitor)!.AskCover();
        await Task.Delay(1500);
        check("a button on one display turns both", view.Windows.All(w => w.Page == Page.Cover), "");
        view.AskLyrics();
        Screens.Choose(s, Laptop, ScreenRole.CoverPage);
        await Until(() => On(Monitor)!.Shift == 1 && On(Laptop)!.Shift == 0);
        check("cover page on one, lyrics on the other", On(Laptop)!.Page == Page.Cover && On(Monitor)!.Page == Page.Lyrics, "");
        await Shot("cover-lyrics");

        media.PlayPause();
        bool settled = await Until(() => view.Windows.All(w => w.Page == Page.Cover && !w.Drawing));
        media.PlayPause();
        check("pausing brings the cover on every display, then nothing is drawn", settled, "");
        await Until(() => On(Monitor)!.Page == Page.Lyrics);

        // Unplugging
        Display.Pretend = [Laptop]; view.DisplaysChanged(); await Task.Delay(200);
        check("monitor unplugged: its window goes, the laptop carries on", view.Windows.Count() == 1 && On(Laptop)!.Role == ScreenRole.CoverPage, "");
        Display.Pretend = [Laptop, Monitor with { Id = "fake7", X = 30000 }]; view.DisplaysChanged(); await Task.Delay(300);
        check("plugged in again, with another number and place: lyrics again", view.Windows.Count() == 2 && On(Monitor)!.Role == ScreenRole.Lyrics, "");
        Display.Pretend = [Laptop, Monitor]; view.DisplaysChanged();
        Screens.Choose(s, Laptop, ScreenRole.Off); await Task.Delay(200);
        check("off: only the monitor is left", view.Windows.Count() == 1 && On(Monitor) is not null, "");
        Display.Pretend = [Laptop]; view.DisplaysChanged(); await Task.Delay(300);
        check("the only display with the view unplugged: it moves to the main one", view.Windows.Count() == 1 && On(Laptop)!.Role == ScreenRole.Lyrics, "");
        Display.Pretend = [Laptop, Monitor]; view.DisplaysChanged(); await Task.Delay(300);
        check("and moves back", view.Windows.Count() == 1 && On(Monitor)!.Role == ScreenRole.Lyrics, "");
        Screens.Choose(s, Monitor, ScreenRole.EdgeOnly); await Task.Delay(200);
        check("no display left to show it: the view closes", !view.IsOpen, "");
        view.AskLyrics(); await Task.Delay(300);
        check("asked for anyway: the main display shows it", view.Windows.Count() == 1 && On(Laptop)!.Role == ScreenRole.Lyrics, "");
        view.Close();

        Screens.Choose(s, Laptop, ScreenRole.Lyrics); Screens.Choose(s, Monitor, ScreenRole.AlbumArt); await Task.Delay(300);
        On(Monitor)!.Close(); await Task.Delay(100);
        check("Esc on one display closes the view on all", !view.IsOpen, "");
        check("no window took the focus", !view.Windows.Any(w => w.IsActive), "");

        var copy = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(s))!;
        check("the setup of each display is saved", copy.Screens.Count == 2 && copy.Screens["monitor"] == ScreenRole.AlbumArt, JsonSerializer.Serialize(copy.Screens));
        Settings Old(string json) { var o = JsonSerializer.Deserialize<Settings>(json)!; o.Upgrade(); return o; }
        var all = Old("""{"Monitor":"all","Mode":"Chase"}"""); var one = Old("""{"Monitor":"fake2","Mode":"Split"}"""); var main = Old("""{"Monitor":"primary"}""");
        check("settings of older versions are taken over",
            Screens.Roles(all).Select(r => r.Role).SequenceEqual([ScreenRole.Lyrics, ScreenRole.EdgeOnly]) && all.Mode == GlowMode.Liquid
            && Screens.Roles(one).Select(r => r.Role).SequenceEqual([ScreenRole.Off, ScreenRole.Lyrics]) && one.Mode == GlowMode.Split
            && Screens.Roles(main).Select(r => r.Role).SequenceEqual([ScreenRole.Lyrics, ScreenRole.Off]) && main.Monitor is null, "");
    }
}
