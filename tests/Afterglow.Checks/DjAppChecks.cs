using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Afterglow.Core;
using Afterglow.Dj;
using Afterglow.Services;
using Afterglow.Views;
using Page = Afterglow.Core.Page;

/// <summary>DJ Mode in the whole app, on two pretended screens far outside the desktop, without a sound.</summary>
static partial class DjChecks
{
    static byte[] Picture(int i)
    {
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen())
        {
            dc.DrawRectangle(new LinearGradientBrush(Palette.FromHsv(i * 67 % 360, 0.8, 0.9), Palette.FromHsv((i * 67 + 70) % 360, 0.8, 0.35), 60), null, new Rect(0, 0, 400, 400));
            for (int k = 0; k < 5; k++) dc.DrawEllipse(new SolidColorBrush(Palette.FromHsv((i * 67 + k * 20) % 360, 0.5, 1)) { Opacity = 0.35 }, null, new Point(200 + 60 * Math.Cos(i + k), 200 + 60 * Math.Sin(i * 2 + k)), 60 + k * 14, 60 + k * 14);
        }
        var b = new RenderTargetBitmap(400, 400, 96, 96, PixelFormats.Pbgra32);
        b.Render(v);
        var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(b));
        using var m = new MemoryStream(); e.Save(m); return m.ToArray();
    }

    static void Songs(string dir, int count)
    {
        var all = MadeSong.Mixed.Take(count).Select((s, i) => (Song: s, Cover: Picture(i))).ToList();
        Parallel.ForEach(all, new ParallelOptions { MaxDegreeOfParallelism = 4 }, x =>
        {
            string name = Path.Combine(dir, $"{x.Song.Artist} - {x.Song.Title}"), plain = name + ".tmp.mp3";
            Encode(x.Song.Make(), plain);
            File.WriteAllBytes(name + ".mp3", Join(Id3(x.Song.Title, x.Song.Artist, x.Cover), File.ReadAllBytes(plain)));
            File.Delete(plain);
            if (x.Song.Title != "Night Bus") File.WriteAllText(name + ".lrc", x.Song.Lrc());
        });
    }

    public static void App(Action<string, bool, string> check, string? pictures, bool cost = false)
    {
        LyricsWindow.Quiet = true;
        Hotkeys.Pretend = true;
        Display.Pretend = [new("far1", "Laptop", -30000, -20000, 1920, 1200, 1.5, true) { Internal = true }, new("far2", "Monitor", -24000, -20000, 1920, 1080, 1, false)];
        string dir = Temp("app");
        Afterglow.App.Prepared = new Settings { InMemoryOnly = true, TwoScreens = true, Background = LyricsBackground.Space, Space = SpaceBody.Mars, Glow = true, Orbit = false };
        Songs(dir, 6);
        var app = new Afterglow.App();
        app.InitializeComponent();
        async void Go()
        {
            try { if (cost) await CostSteps(app, dir); else await Steps(app, dir, check, pictures); }
            catch (Exception ex) { check("no exception", false, ex.ToString()); }
            app.Shutdown();
        }
        app.Startup += (_, _) => app.Dispatcher.BeginInvoke(() => app.Dispatcher.BeginInvoke(Go, DispatcherPriority.Normal), DispatcherPriority.ApplicationIdle);
        app.Run();
        try { Directory.Delete(dir, true); } catch (IOException) { }
    }

    static async Task Steps(Afterglow.App app, string dir, Action<string, bool, string> check, string? pictures)
    {
        var (s, media) = app.Inner;
        async Task<bool> Until(Func<bool> done, double seconds) { var w = Stopwatch.StartNew(); while (!done()) { if (w.Elapsed.TotalSeconds > seconds) return false; await Task.Delay(15); } return true; }
        void Shot(FrameworkElement e, string name) { if (pictures is not null) Views.Save(e is Grid { Parent: DjWindow } ? (FrameworkElement)VisualTreeHelper.GetParent(e) : e, Path.Combine(pictures, name + ".png"), 1, Color.FromRgb(0x13, 0x12, 0x19)); }
        await Task.Run(() => app.Dispatcher.Invoke(() => { }));
        if (Environment.GetEnvironmentVariable("SLOW") is not null) { SlowWork.Watch(app.Dispatcher); SlowWork.On = true; }
        await Until(() => media.IsPlaying, 5);
        var stage = app.Windows.OfType<LyricsWindow>().First(w => w.Role == ScreenRole.Stage);
        await Until(() => stage.Page == Page.Lyrics, 6);

        app.ToggleDj();
        var desk = app.DjWindow!;
        check("it begins with Spotify", desk.SpotifyRow.IsVisible && app.Dj.Deck is { On: false }, "");
        desk.ShowRoom(false);
        await Task.Delay(500);
        check("Ctrl+Alt+J opens the DJ's desk", desk.IsVisible && app.Dj.On, "");
        check("it explains what happens while another player plays", desk.OtherBar.Visibility == Visibility.Visible && desk.OtherText.Text.Contains("never records"), desk.OtherText.Text);

        // Another player changes the song: only the pictures change over.
        var before = s.Space;
        double top = 0; bool ran = false;
        media.Next();
        for (int i = 0; i < 70; i++) { await Task.Delay(50); if (media.Blend is { } b) { ran = true; top = Math.Max(top, b); } }
        check("a song change in another player gets the visual transition", ran && top > 0.9 && media.Blend is null && s.Space != before && !media.OwnPlayer, $"up to {top:0.00}, {before} to {s.Space}");

        var dj = app.Dj.Player!;
        var lib = app.Dj.Library!;
        await lib.AddFolderAsync(dir);
        var clock = Stopwatch.StartNew();
        await Until(() => lib.Waiting == 0 && lib.Songs.Count > 0, 40);
        await Task.Delay(700);
        check("a folder is read and measured", lib.Songs.Count == 6 && lib.Songs.All(x => x.Facts is not null) && desk.SongList.Items.Count == 6 && desk.LibraryText.Text.Contains("all measured"), $"{lib.Songs.Count} songs in {clock.Elapsed.TotalSeconds:0.0} s, \"{desk.LibraryText.Text}\"");
        desk.AllButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await Task.Delay(100);
        var lines = desk.QueueList.Items.OfType<QueueLine>().ToList();
        check("the next five have reasons", lines.Count == 6 && lines.Take(5).All(l => l.Reason.Length > 5), string.Join(" | ", lines.Select(l => l.Song.Title + ": " + l.Reason)));

        // By hand: the third song to the first place
        var third = dj.Queue[2];
        desk.StartDrag(third); desk.DragTo(2); desk.LetGo();
        check("a song can be dragged to the top, and stays there", dj.Queue[0].Song == third.Song && dj.Queue[0].Locked, $"{dj.Queue[0].Song.Title}");
        desk.UndoButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        check("Undo Pick takes it back", dj.Queue[2].Song == third.Song, "");

        s.Dj.Beats = 8; dj.SettingsChanged();
        desk.PlayButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await Until(() => media.OwnPlayer && dj.Playing, 12);
        check("Play pauses the other player first, then the DJ begins", media.OwnPlayer && dj.Playing && app.Dj.Other is null && media.Track?.Title == dj.Current?.Song.Title, $"{media.Track?.Title}");
        await Until(() => dj.NextUp is not null, 10);
        await Task.Delay(1500);
        check("cover, lyrics and colours are those of the DJ's song", media.Art == dj.Current!.Art && media.Art is not null && (dj.Current.Lrc is null || stage.Page == Page.Lyrics), $"{media.Track!.Title}, lyrics {dj.Current.Lrc is not null}, page {stage.Page}");
        check("the decks show both songs", desk.Decks.A.Song is not null && desk.Decks.B.Song is not null && desk.Decks.A.KeyText.Length > 3 && desk.Decks.A.LeftText.StartsWith('-'), $"{desk.Decks.A.TitleText} {desk.Decks.A.Speed.Content} {desk.Decks.A.KeyText} {desk.Decks.A.LeftText} {desk.Decks.A.StateText} | {desk.Decks.B.TitleText} {desk.Decks.B.StateText}");
        double turned = desk.Decks.A.Angle; await Task.Delay(400);
        check("the record turns", desk.Decks.A.Angle != turned, "");
        Shot(desk.Root, "dj-desk");

        // A whole transition, watched closely
        async Task<string> Watch(string shot)
        {
            var from = media.Track!; var world = s.Space; var art = media.Art;
            desk.MixButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            bool card = await Until(() => stage.NextCard.Shows, 14);
            if (card) { await Task.Delay(600); Shot(stage.Root, shot + "-card"); }
            string next = stage.NextCard.Text;
            await Until(() => media.Blend is not null, 20);
            double last = 0, jump = 0, atHand = -1, flight = -1, cross = -1; bool both = false, early = media.Track!.Key != from.Key, back = false, cover = false, shotOne = false; LyricScene? old = null; var colours = new HashSet<Color>();
            var slow = Stopwatch.StartNew(); double longest = 0; int frames = desk.Frames; var whole = Stopwatch.StartNew();
            while (media.Blend is { } b && whole.Elapsed.TotalSeconds < 20)
            {
                back |= b < last - 0.02; jump = Math.Max(jump, b - last); last = b;
                cover |= media.Art != art && media.Track!.Key == from.Key;
                if (atHand < 0 && media.Track!.Key != from.Key) { atHand = b; cross = dj.Audible.Cross; }
                if (atHand < 0) old = stage.Scene ?? old;
                else if (stage.Scene is not null && stage.Scene != old && old?.Parent is not null) both = true;
                flight = Math.Max(flight, stage.Space.Flight);
                colours.Add(app.Colours.Current.A);
                if (!shotOne && b > 0.42) { shotOne = true; if (pictures is not null) { Shot(stage.Root, shot + "-middle"); Shot(desk.Root, shot + "-desk"); } slow.Restart(); }
                slow.Restart(); await Task.Delay(10); longest = Math.Max(longest, slow.Elapsed.TotalMilliseconds);
            }
            await Task.Delay(900);
            check($"{shot}: \"Up next\" shows the right song shortly before", card && next == media.Track!.Title, next);
            check($"{shot}: the pictures change with the beat, half way when the song hands over", !back && last > 0.85 && atHand is > 0.3 and < 0.75 && cover && !early, $"ends at {last:0.00}, hands over at {atHand:0.00}, cover first {cover}, largest step {jump:0.00}");
            check($"{shot}: never two lyrics on top of each other", !both, "");
            check($"{shot}: flies from one planet to another", s.Space != world && flight > 0.5, $"{world} to {s.Space}, seen up to {flight:0.00}");
            check($"{shot}: colours glide, and nothing freezes", colours.Count > 15 && longest < 1500, $"{colours.Count} colours, longest wait {longest:0} ms, {(desk.Frames - frames) / whole.Elapsed.TotalSeconds:0} pictures a second on the desk");
            return media.Track.Title;
        }
        await Watch("first");
        // Right after the change the words of the new song are there, in time.
        bool lyrics = dj.Current!.Lrc is not null;
        check("the lyrics page stays, with the words of the new song", !lyrics || stage.Page == Page.Lyrics, $"{media.Track!.Title}, lyrics {lyrics}, page {stage.Page}");
        s.SpaceMatch = true; s.Update();
        await Until(() => dj.NextUp is not null && !dj.Mixing, 10);
        await Task.Delay(1500);
        await Watch("matched");

        // Hands on the desk
        await Until(() => dj.NextUp is not null && !dj.Mixing, 10);
        desk.Knobs[dj.CurrentDeck * 4 + 1].Value = 0.2;
        await Task.Delay(400);
        check("turning the bass takes over", dj.Mixer.Manual && Math.Abs(dj.Audible.Of(dj.CurrentDeck).Low - 0.2) < 0.02 && desk.AiButton.IsEnabled, desk.StatusText.Text);
        desk.AiButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await Task.Delay(1500);
        check("AI On gives the desk back", !dj.Mixer.Manual && desk.Knobs[dj.CurrentDeck * 4 + 1].Value > 0.95 && !desk.AiButton.IsEnabled, $"bass {desk.Knobs[dj.CurrentDeck * 4 + 1].Value:0.00}");

        // Only the transition
        string playing = media.Track!.Title; double place = media.Position;
        desk.PreviewButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await Task.Delay(700);
        bool previews = dj.Previewing && media.Track.Title == playing;
        desk.PreviewButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await Task.Delay(300);
        check("Preview plays only the transition, and the set goes on where it was", previews && dj.Playing && Math.Abs(media.Position - place) < 1.5, $"{place:0.0} to {media.Position:0.0} s");

        // The speed by hand
        var deck = dj.CurrentDeck == 0 ? desk.Decks.A : desk.Decks.B;
        desk.OpenBeat(deck);
        for (int i = 0; i < 10; i++) desk.Tap(10 + i * 0.6 + (i % 2) * 0.01, true);
        string tapped = desk.BeatBox.Text;
        await Task.Delay(200);
        Shot(desk.Root, "dj-beat");
        desk.BeatSave.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await Task.Delay(300);
        check("a tapped beat is kept", tapped is "100.0" or "99.9" or "100.1" && dj.Current!.Facts.ByHand && Math.Abs(dj.Current.Facts.Bpm - 100) < 0.2, $"{tapped}, {dj.Current!.Facts.Bpm:0.0}");

        // Skipping again and again during transitions
        for (int i = 0; i < 4; i++) { desk.SkipButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); await Task.Delay(250); }
        await Until(() => !dj.Mixing && !dj.Loading && media.Blend is null, 12);
        await Task.Delay(600);
        check("skipping during transitions leaves everything in order", dj.Playing && media.Track?.Title == dj.Current?.Song.Title && media.Art == dj.Current?.Art && media.Blend is null, $"{media.Track?.Title}/{dj.Current?.Song.Title}, {dj.Queue.Count} left, playing {dj.Playing}, mixing {dj.Mixing}, loading {dj.Loading}, blend {media.Blend}, same cover {media.Art == dj.Current?.Art}");

        foreach (int tab in new[] { 1, 2, 3 }) { desk.Go(tab); if (tab == 3) await Say(); await Task.Delay(150); Shot(desk.Root, "dj-tab" + tab); }
        async Task Say()
        {
            // As the user had it: Claude switched on, but without a key
            s.Dj.SmartAi = true; desk.ShowAi(); await Task.Delay(150);
            check("a request needs no key", !app.Dj!.Ai.HasKey && desk.AskButton.IsVisible && desk.AskBox.IsVisible, "");
            var at = desk.AskButton.TransformToAncestor(desk.AiPage).Transform(new Point()).Y;
            desk.AskBox.Text = "make it calmer, no rap"; desk.OnAsk(desk, new());
            await Until(() => desk.AskText.Text.StartsWith("OK"), 2);
            check("a request is answered at once, on this PC", desk.AskText.Text.StartsWith("OK: calmer") && desk.RulesRow.IsVisible && desk.RulesText.Text.Contains("no hip hop") && at < 120, desk.AskText.Text + " | " + desk.RulesText.Text);
            Shot(desk.Root, "ask-key");
            s.Dj.SmartAi = false; desk.ShowAi();
        }
        check("the history has what was played", desk.HistoryList.Items.Count >= 3, $"{desk.HistoryList.Items.Count}");
        (desk.Width, desk.Height) = (980, 640); await Task.Delay(300); desk.Go(0); await Task.Delay(200); Shot(desk.Root, "dj-small");

        // The other player begins
        app.Dj.System.PlayPause();
        await Task.Delay(600);
        check("when another player starts, the DJ pauses and the pictures follow that one", !dj.Playing && !media.OwnPlayer && desk.StatusText.Text.Contains("never mixed"), desk.StatusText.Text);
        app.ToggleDj();
        await Task.Delay(300);
        check("Ctrl+Alt+J again switches DJ Mode off, and the planet is the user's own again", !app.Dj.On && app.DjWindow is null, $"{s.Space}");
    }
}
