using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Afterglow.Core;
using Afterglow.Services;
using Afterglow.Views;
using NAudio.Wave;

/// <summary>The round visualizer: what it hears, and what it looks like.</summary>
static class RingChecks
{
    static byte[] Tone(double hz, double volume, int rate, double seconds, ref double phase)
    {
        var d = new byte[(int)(rate * seconds) * 8];
        for (int i = 0; i < d.Length / 8; i++)
        {
            phase += 2 * Math.PI * hz / rate;
            var x = BitConverter.GetBytes((float)(Math.Sin(phase) * volume));
            x.CopyTo(d, i * 8); x.CopyTo(d, i * 8 + 4);
        }
        return d;
    }

    public static async Task RunAsync(Action<string, bool, string> check, string? dir)
    {
        // Frequencies
        bool right = true, quietToo = true; string at = "";
        foreach (int rate in new[] { 44100, 48000, 96000 })
            foreach (double hz in new[] { 60.0, 110, 440, 1500, 6000, 11000 })
                foreach (double volume in new[] { 0.5, 0.02 })
                {
                    var tail = new SoundTail(); var spectrum = new Spectrum(tail); double phase = 0;
                    IReadOnlyList<double> l = [];
                    for (int i = 0; i < 40; i++) { tail.Hear(Tone(hz, volume, rate, 0.016, ref phase), WaveFormat.CreateIeeeFloatWaveFormat(rate, 2)); l = spectrum.Next(60, 0.016); }
                    int top = Enumerable.Range(0, 60).MaxBy(i => l[i]);
                    double heard = 45 * Math.Pow(13000 / 45.0, (top + 0.5) / 60);
                    bool ok = Math.Abs(Math.Log2(heard / hz)) < 0.33 && l[top] > 0.8 && l.Count(x => x > 0.35) <= 16;
                    if (!ok) { if (volume < 0.1) quietToo = false; else right = false; at += $" {rate}/{hz}/{volume}:{heard:0} {l[top]:0.00} {l.Count(x => x > 0.35)}"; }
                }
        check("a tone moves the bars of its own frequency, at every sample rate", right, at);
        check("quiet songs move them just as well", quietToo, at);
        {
            var tail = new SoundTail(); var sp = new Spectrum(tail); double phase = 0;
            for (int i = 0; i < 30; i++) { tail.Hear(Tone(440, 0.5, 48000, 0.016, ref phase), WaveFormat.CreateIeeeFloatWaveFormat(48000, 2)); sp.Next(60, 0.016); }
            double high = sp.Next(60, 0.016).Max();
            await Task.Delay(170);
            double first = sp.Next(60, 0.016).Max(), last = first, jump = 0;
            for (int i = 0; i < 80; i++) { double n = sp.Next(60, 0.016).Max(); jump = Math.Max(jump, last - n); last = n; }
            check("when the sound stops the bars sink smoothly to nothing", high > 0.8 && first > high * 0.8 && jump < 0.09 && last < 0.01, $"{high:0.00} {first:0.00} step {jump:0.00} end {last:0.000}");
            var silent = new byte[48000 / 60 * 8];
            for (int i = 0; i < 90; i++) { tail.Hear(silent, WaveFormat.CreateIeeeFloatWaveFormat(48000, 2)); sp.Next(60, 0.016); }
            check("silence is silent", sp.Next(60, 0.016).Max() < 0.02, "");
            long t = Stopwatch.GetTimestamp();
            for (int i = 0; i < 1000; i++) { tail.Hear(silent, WaveFormat.CreateIeeeFloatWaveFormat(48000, 2)); sp.Next(120, 0.016); }
            double us = Stopwatch.GetElapsedTime(t).TotalMicroseconds / 1000;
            check("it costs next to nothing", us < 1500, $"{us:0} µs a frame");
        }

        // Pictures
        const double W = 1600, H = 900;
        var spectrum2 = new Spectrum(null);
        var album = SideControls.Covers[2].Image;
        async Task<SoundRing> Draw(Settings s, string name, Rect words, double w = W, double h = H)
        {
            s.Clamp();
            var ring = new SoundRing();
            var host = new Grid { Width = w, Height = h, Background = Brushes.Black, Children = { ring } };
            IReadOnlyList<double> l = [];
            void Step() => ring.Update(s, w, h, new Point(0.5, 0.57), new ColorPair(Color.FromRgb(230, 60, 160), Color.FromRgb(60, 150, 240)), album, l = spectrum2.Next(s.RingBars / 2, 0.016), 0.6, 0.016, words);
            for (int i = 0; i < 12; i++) { Step(); await Task.Delay(16); }
            for (int i = 0; i < 100 && s.RingDisc is not null; i++) { await Task.Delay(10); if (i > 20) break; }
            Step();
            host.Measure(new Size(w, h)); host.Arrange(new Rect(0, 0, w, h)); host.UpdateLayout();
            if (dir is not null) Views.Save(host, Path.Combine(dir, $"ring-{name}.png"), 0.6);
            return ring;
        }
        var none = new Rect(-5000, -5000, 1, 1);
        var moon = await Draw(new Settings { InMemoryOnly = true, Ring = true }, "moon", none);
        check("it is in the middle, and round", Math.Abs(moon.Place.X + moon.Place.Width / 2 - W / 2) < 1 && Math.Abs(moon.Place.Width - moon.Place.Height) < 1 && moon.Levels.Count == 60, "");
        check("it spins slowly", moon.Angle is > 0.5 and < 3, $"{moon.Angle:0.00}° in 0.2 s");
        await Draw(new Settings { InMemoryOnly = true, Ring = true }, "words", new Rect(W * 0.25, H * 0.4, W * 0.5, H * 0.34));
        await Draw(new Settings { InMemoryOnly = true, Ring = true, RingDisc = null, RingBars = 200, RingLength = 1.6, RingGlow = 1.4 }, "cover", none);
        await Draw(new Settings { InMemoryOnly = true, Ring = true, RingDisc = SpaceBody.Mars, RingBars = 48, RingSize = 1.4, RingColor = RingColor.MyColour, RingOwn = "#FF8040", RingGlow = 0 }, "mars", none);
        await Draw(new Settings { InMemoryOnly = true, Ring = true, RingDisc = SpaceBody.Sun, RingColor = RingColor.White, RingSpin = false }, "sun", none);
        bool inside = true;
        foreach (double x in new[] { 0.1, 0.5, 0.9 }) foreach (double y in new[] { 0.1, 0.9 }) foreach (double size in new[] { 0.5, 2 }) foreach (var (w, h) in new[] { (1600.0, 900.0), (900.0, 1600.0), (3440.0, 1440.0) })
        {
            var r = SoundRing.Where(new Settings { InMemoryOnly = true, RingX = x, RingY = y, RingSize = size, RingLength = 2 }, w, h, default);
            inside &= r.X >= -1 && r.Y >= -1 && r.Right <= w + 1 && r.Bottom <= h + 1;
        }
        check("it stays on the screen, whatever its size and place", inside, "");
    }

    /// <summary>The whole Edit panel at once, with every part open.</summary>
    public static async Task PanelAsync(string dir)
    {
        if (Application.Current is null) _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LyricsWindow.Quiet = true;
        var media = new SideControls.Script(true);
        await media.StartAsync();
        media.Paint(SideControls.Covers[3].Image);
        await Task.Delay(500);
        foreach (var back in new[] { LyricsBackground.Space, LyricsBackground.Photo })
        {
            var s = new Settings { InMemoryOnly = true, Background = back, Ring = true, RingColor = RingColor.MyColour, SpaceFilter = SpaceFilter.Neon };
            if (back == LyricsBackground.Photo) (s.Mode, s.Orbit, s.Clock) = (GlowMode.Flash, true, ClockPlace.BottomLeft);
            var panel = new EditPanel(s, media, null, () => null, new SongList(media, s, new SongHistory(null), new Spotify(null)));
            foreach (var head in panel.Heads.Where(x => x.IsChecked != true)) { head.IsChecked = true; head.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); }
            panel.Measure(new Size(384, 3900)); panel.Arrange(new Rect(0, 0, 384, 3900)); panel.UpdateLayout();
            await Task.Delay(400);
            Views.Save(panel, Path.Combine(dir, $"edit-{back}.png"), 1);
        }
    }
}
