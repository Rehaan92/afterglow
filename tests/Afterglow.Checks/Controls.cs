using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Afterglow.Core;
using Afterglow.Services;
using Afterglow.Views;

/// <summary>The picture behind the lyrics, and the buttons and slider beside them.</summary>
static class SideControls
{
    public static BitmapSource Plain(int size, Func<int, int, Color> color)
    {
        var px = new byte[size * size * 4];
        for (int y = 0; y < size; y++) for (int x = 0; x < size; x++) { var c = color(x, y); int i = (y * size + x) * 4; (px[i], px[i + 1], px[i + 2], px[i + 3]) = (c.B, c.G, c.R, 255); }
        return BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, px, size * 4);
    }

    public static readonly (string Name, BitmapSource Image)[] Covers =
    [
        ("white", Plain(300, (_, _) => Colors.White)),
        ("bright", Plain(300, (x, y) => (x / 50 + y / 50) % 2 == 0 ? Color.FromRgb(255, 240, 90) : Color.FromRgb(120, 230, 255))),
        ("black", Plain(300, (x, y) => (x - 150) * (x - 150) + (y - 150) * (y - 150) < 3000 ? Color.FromRgb(40, 38, 46) : Colors.Black)),
        ("red", Plain(300, (_, _) => Color.FromRgb(230, 30, 40))),
    ];

    public static void Logic(Action<string, bool, string> check)
    {
        foreach (var (name, image) in Covers)
        {
            var art = ArtworkLoader.FromBitmap(image);
            var text = Palette.OnPicture(art.Colors.A);
            foreach (var mode in new[] { LyricsBackground.AlbumArt, LyricsBackground.BlurredArt })
            {
                var b = Backdrop.Compose(art, mode, 1280, 800, 0.5);
                var px = new byte[b.PixelWidth * b.PixelHeight * 4];
                b.CopyPixels(px, b.PixelWidth * 4, 0);
                double L(int x, int y) { int i = (y * b.PixelWidth + x) * 4; return Palette.Luminance(Color.FromRgb(px[i + 2], px[i + 1], px[i])); }
                double worst = 0, clock = 0, jump = 0;
                for (int y = 0; y < b.PixelHeight; y += 3)
                    for (int x = 0; x < b.PixelWidth; x += 3)
                    {
                        worst = Math.Max(worst, L(x, y));
                        if (y < 100 && Math.Abs(x - b.PixelWidth / 2) < 120) clock = Math.Max(clock, L(x, y));
                    }
                // A plain cover shows best whether its border can be seen: neighbours along a row must be nearly alike.
                if (name is "white" or "red") for (int x = 1; x < b.PixelWidth; x++) jump = Math.Max(jump, Math.Abs(L(x, 200) - L(x - 1, 200)));
                double contrast = (Palette.Luminance(text) + 0.05) / (worst + 0.05), time = 1.05 / (clock + 0.05);
                check($"background: words and clock readable on a {name} cover, {mode}, no visible border", contrast >= 4.5 && time >= 7 && jump < 0.004, $"words {contrast:0.0}:1, clock {time:0.0}:1, step {jump:0.0000}");
            }
        }
        foreach (var (app, process, package, same) in new (string, string, string?, bool)[]
        {
            ("Spotify.exe", "Spotify", null, true), ("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", "Spotify", "SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", true),
            ("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", "Spotify", null, true), ("Chrome", "chrome", null, true), ("MSEdge", "msedge", null, true),
            ("Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic", "Microsoft.Media.Player", "Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic", true),
            ("Spotify.exe", "chrome", null, false), ("308046B0AF4A39CB", "firefox", null, false), ("Spotify.exe", "Discord", null, false),
        }) check($"volume: {process} {(same ? "is" : "is not")} {app}", SystemVolume.Same(app, process, package) == same, "");
    }

    public sealed class Script(bool canSeek) : MediaSource
    {
        public double? Asked;
        public override Volume Volume { get; } = new DemoVolume();
        public override Task StartAsync() { SetDuration(48); SetTrack(new Track("Test", "Test Band", "", "test")); SetCanSeek(canSeek); SetPlaying(true); return Task.CompletedTask; }
        public void At(double s) => Clock.Reset(s);
        public void Allow(bool seek) => SetCanSeek(seek);
        protected override void SeekTo(double seconds) { Asked = seconds; Clock.Reset(seconds); }
        public override void PlayPause() => SetPlaying(!IsPlaying);
        public override void Next() { }
        public override void Previous() { }
        public void Paint(BitmapSource image) => SetArt(ArtworkLoader.FromBitmap(image));
    }

    public static async Task WindowAsync(Action<string, bool, string> check)
    {
        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LyricsWindow.Quiet = true;
        var media = new Script(false);
        await media.StartAsync();
        media.Paint(Covers[0].Image);
        var settings = new Settings { InMemoryOnly = true };
        var win = new LyricsWindow(media, settings, new ColorFade(MediaSource.Now, ColorPair.Default), () => { });
        win.SetLyrics(await Views.Words(), LyricsState.Found);
        win.OpenOn(new Display("fake", "", -20000, -20000, 1920, 1200, 1.5, true));
        win.AskLyrics();
        T Get<T>(string name) where T : class => (T)win.FindName(name);
        Button[] jumps = [Get<Button>("SideBack"), Get<Button>("SideForward"), Get<Button>("CoverBack"), Get<Button>("CoverForward")];
        void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        await Task.Delay(900);
        check("no seeking: the four 15-second buttons are disabled, the rest are not", jumps.All(b => !b.IsEnabled) && Get<Button>("SidePlay").IsEnabled && Get<Button>("SideNext").IsEnabled, "");
        media.SeekBy(15);
        check("no seeking: nothing is sent to the player", media.Asked is null, "");
        media.Allow(true);
        check("a player that can seek: they are enabled", jumps.All(b => b.IsEnabled), "");
        media.At(20); Click(jumps[1]);
        bool ok = Math.Abs(media.Asked!.Value - 35) < 0.3; Click(jumps[0]); ok &= Math.Abs(media.Asked.Value - 20) < 0.3;
        media.At(5); Click(jumps[0]); ok &= media.Asked == 0; media.At(40); Click(jumps[1]); ok &= media.Asked == 47;
        check("back and forward 15 s, never past either end", ok, "");
        media.At(5);
        var slider = Get<Slider>("VolumeSlider");
        slider.Value = 30;
        ok = media.Volume.Level == 0.3; media.Volume.Set(0.8); ok &= Math.Abs(slider.Value - 80) < 0.01;
        check("volume slider works both ways", ok, "");
        await Task.Delay(300);
        var side = Get<FrameworkElement>("Side");
        bool shown = side.Opacity > 0.9 && side.IsHitTestVisible;
        var from = side.TransformToAncestor((Visual)win.Content).TransformBounds(new Rect(0, 0, side.ActualWidth, side.ActualHeight));
        check("side strip: on the left, in the middle, tall enough for five buttons", from.Left is > 10 and < 60 && Math.Abs(from.Top + from.Height / 2 - ((FrameworkElement)win.Content).ActualHeight / 2) < 2 && from.Width < 110 && from.Height > 250, $"{from}");
        await Task.Delay(2900);
        check("side strip: fades after three seconds without the mouse", shown && side.Opacity < 0.05 && !side.IsHitTestVisible, $"{side.Opacity:0.00}");

        var back = Get<Image>("Back"); var old = Get<Image>("OldBack");
        var first = back.Source;
        media.Paint(Covers[3].Image);
        for (int i = 0; i < 100 && back.Source == first; i++) await Task.Delay(10);
        bool cross = old.Source == first && back.Source != first && back.Opacity < 0.5;
        await Task.Delay(1800);
        check("a new song: its picture fades in over the last one", first is not null && cross && back.Opacity == 1 && old.Source is null, $"{back.Opacity:0.00}");
        settings.Background = LyricsBackground.Black; settings.Update();
        await Task.Delay(1900);
        check("black background: no picture", back.Source is null && old.Source is null, "");
        win.Close();
    }
}
