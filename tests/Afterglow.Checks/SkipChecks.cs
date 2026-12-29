using System.Diagnostics;
using System.Windows.Threading;
using Afterglow.Core;
using Afterglow.Services;
using Afterglow.Views;

/// <summary>Skips through songs quickly with everything switched on, on two screens, and watches that the app keeps answering.</summary>
static class SkipChecks
{
    public static void Run(Action<string, bool, string> check, int rounds)
    {
        LyricsWindow.Quiet = true;
        Hotkeys.Pretend = true;
        Display.Pretend = [new("far1", "Laptop", -30000, -20000, 1920, 1200, 1.5, true), new("far2", "Monitor", -24000, -20000, 1920, 1080, 1, false)];
        var app = new Afterglow.App();
        app.InitializeComponent();
        long beat = Stopwatch.GetTimestamp(), worst = 0, all = 0; bool over = false; string at = "", worstAt = "";
        var watch = new Thread(() =>
        {
            while (!over)
            {
                Thread.Sleep(100);
                long gap = (long)Stopwatch.GetElapsedTime(Interlocked.Read(ref beat)).TotalMilliseconds;
                if (gap > worst) (worst, worstAt) = (gap, at);
                if (gap > 20000) { Console.WriteLine($" FAIL  the app hangs at: {at}, process {Environment.ProcessId}"); Console.Out.Flush(); Thread.Sleep(15000); Environment.Exit(3); }
            }
        }) { IsBackground = true };
        async void Go()
        {
            try
            {
                var (s, media) = app.Inner;
                (s.TwoScreens, s.Style, s.Background, s.Space, s.SpaceMotion, s.SpaceMatch, s.Orbit, s.Ring, s.Mode, s.SpaceBrightness, s.SpaceShuffle) =
                    (true, LyricsStyle.Poster, LyricsBackground.Space, SpaceBody.Sun, SpaceMotion.BeatPulse, true, true, true, GlowMode.Flash, 1.6, SpaceShuffle.EveryFewMinutes);
                // The look with which it froze on 29 December 2026
                bool froze = rounds >= 100;
                if (froze)
                {
                    rounds -= 100;
                    (s.Style, s.Space, s.SpaceView, s.SpaceMotion, s.SpaceShuffle, s.LyricsX, s.LyricsY, s.Particles, s.RingSize, s.RingLength, s.RingGlow, s.Thickness, s.Spread, s.Intensity, s.Balance, s.Emojis, s.Icons, s.Font) =
                        (LyricsStyle.Chat, SpaceBody.Mars, SpaceAngle.CloseUp, SpaceMotion.SlowDrift, SpaceShuffle.EverySong, 0.58, 0.57, ParticleLevel.Heavy, 0.8, 0.9, 1.5, 10, 50, 1.5, 0.9, EmojiLevel.Maximum, IconStyle.Mixed, "Poster");
                }
                s.Update(); SlowWork.Watch(app.Dispatcher);
                var tick = new DispatcherTimer(TimeSpan.FromMilliseconds(50), DispatcherPriority.Normal, (_, _) => Interlocked.Exchange(ref beat, Stopwatch.GetTimestamp()), app.Dispatcher);
                watch.Start();
                await Task.Delay(1500);
                Console.WriteLine($"  opening: longest wait {worst} ms"); worst = 0;
                check("two screens are open", app.Windows.OfType<LyricsWindow>().Any(w => w.IsVisible), $"{app.Windows.OfType<LyricsWindow>().Count(w => w.IsVisible)} lyrics windows");
                if (rounds == 0)
                {
                    // What a song change costs, with one thing switched off at a time
                    async Task Cost(string name, Action off, Action on)
                    {
                        off(); s.Update(); await Task.Delay(1500);
                        double call = 0, longest = 0; SlowWork.Frames = SlowWork.Count = 0;
                        for (int i = 0; i < 4; i++) { worst = 0; var c = Stopwatch.StartNew(); media.Next(); call += c.Elapsed.TotalMilliseconds / 4; await Task.Delay(1600); longest += worst / 4.0; }
                        Console.WriteLine($"  {name,-16} the call {call,4:0} ms, longest wait {longest,4:0} ms, frames {SlowWork.Frames / 4,5:0} ms per song, {SlowWork.Count / 4.0:0.0} slow ones");
                        on(); s.Update();
                    }
                    var look = Looks.Take(s);
                    void Back() => Looks.Put(s, look);
                    await Cost("everything", () => { }, Back);
                    await Cost("black", () => (s.Background, s.SpaceMatch) = (LyricsBackground.Black, false), Back);
                    await Cost("no ring", () => s.Ring = false, Back);
                    await Cost("nothing", () => (s.Background, s.SpaceMatch, s.Ring, s.Orbit, s.Glow, s.Style) = (LyricsBackground.Black, false, false, false, false, LyricsStyle.Focus), Back);
                }
                if (rounds is -4 or -5)
                {
                    // Opens and closes the view while drawing fails, as on 29 December 2026; at -5 without what protects it since then.
                    LyricsWindow.Survive = rounds == -4;
                    var toggle = typeof(Afterglow.App).GetMethod("ToggleLyrics", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
                    int Open() => app.Windows.OfType<LyricsWindow>().Count(w => w.IsVisible);
                    int errors = 0, most = 0;
                    app.Dispatcher.UnhandledException += (_, _) => errors++;
                    LyricsWindow.BeforeDrawing = () => throw new ArgumentException("on purpose");
                    var counts = new List<int>();
                    for (int i = 0; i < 9; i++)
                    {
                        _ = app.Dispatcher.BeginInvoke(() => toggle.Invoke(app, null));
                        await Task.Delay(900);
                        counts.Add(Open()); most = Math.Max(most, Open());
                    }
                    Process.GetCurrentProcess().Refresh();
                    Console.WriteLine($"  windows after each press: {string.Join(", ", counts)}; {errors} errors got through; {Process.GetCurrentProcess().PrivateMemorySize64 >> 20} MB");
                    LyricsWindow.BeforeDrawing = null;
                    if (counts[^1] == 0) toggle.Invoke(app, null);
                    await Task.Delay(1500);
                    check("when drawing fails, windows open and close all the same, and none is left behind", most <= 2 && counts.Distinct().Count() == 2 && errors == 0 && Open() == 2, $"{Open()} open at the end");
                    rounds = 0;
                }
                else if (rounds <= -2)
                {
                    // Plays on for a while and watches the memory. At -3 something goes wrong twice a second, as with the rounding of December 2026.
                    s.SpaceMatch = false; s.Update();
                    if (rounds == -3) { double last = 0; System.Windows.Media.CompositionTarget.Rendering += (_, _) => { if (MediaSource.Now() - last > 0.5) { last = MediaSource.Now(); throw new ArgumentException("on purpose"); } }; }
                    var me = Process.GetCurrentProcess(); var line = new List<long>();
                    for (int i = 0; i < 9; i++) { await Task.Delay(5500); me.Refresh(); line.Add(me.PrivateMemorySize64 >> 20); }
                    Console.WriteLine($"  {(rounds == -3 ? "with errors" : "without errors")}: {string.Join(", ", line)} MB, longest wait {worst} ms");
                    rounds = 0;
                }
                else if (rounds < 0)
                {
                    s.SpaceMatch = false;
                    long most = 0; int n = 0; var me = Process.GetCurrentProcess();
                    foreach (var body in Enum.GetValues<SpaceBody>().Concat(Enum.GetValues<SpaceBody>()))
                    {
                        (s.Space, s.SpaceView) = (body, (SpaceAngle)(n / 16 % 2 * 2)); s.Update(); worst = 0;
                        for (int i = 0; i < 9; i++) { await Task.Delay(100); me.Refresh(); most = Math.Max(most, me.PrivateMemorySize64 >> 20); }
                        if (++n % 4 == 0) Console.WriteLine($"  {n} worlds: {me.PrivateMemorySize64 >> 20} MB now, {most} MB at most, {body}, longest wait {worst} ms");
                    }
                    check("many worlds do not fill the memory", most < 2000, $"{most} MB");
                }
                long before = Process.GetCurrentProcess().PrivateMemorySize64 >> 20;
                for (int r = 0; r < rounds; r++)
                {
                    int wait = new[] { 1000, 300, 700, 1000, 50 }[r % 5];
                    for (int i = 0; i < 5; i++) { at = $"round {r}, skip {i}, every {wait} ms, {s.Space}"; media.Next(); await Task.Delay(wait); }
                    if (r % 3 == 2) { media.PlayPause(); await Task.Delay(700); media.PlayPause(); }
                    at = $"after round {r}";
                    // How long until the background of this song is chosen, and until it is ready to fade in
                    var clock = Stopwatch.StartNew(); s.MatchNote = null; media.Next(); double call = clock.Elapsed.TotalSeconds; double chosen = 0, ready = 0;
                    while (clock.Elapsed.TotalSeconds < 4.5)
                    {
                        await Task.Delay(10);
                        if (chosen == 0 && s.MatchNote is not null) chosen = clock.Elapsed.TotalSeconds;
                        if (chosen > 0 && ready == 0 && app.Windows.OfType<LyricsWindow>().All(w => !w.Space.Busy)) ready = clock.Elapsed.TotalSeconds;
                    }
                    Process.GetCurrentProcess().Refresh();
                    Console.WriteLine($"  round {r}: {s.Space} {s.SpaceView} {s.SpaceFilter}, {Process.GetCurrentProcess().PrivateMemorySize64 >> 20} MB, longest wait {worst} ms ({worstAt}), call {call:0.00} s, chosen after {chosen:0.00} s, ready after {ready:0.00} s"); if (r > 0) all = Math.Max(all, worst); worst = 0;
                }
                check("skipping quickly never freezes it", all < 1500, $"{all} ms; {before} MB before");
            }
            catch (Exception ex) { check("no exception", false, ex.ToString()); }
            over = true;
            app.Shutdown();
        }
        app.Startup += (_, _) => app.Dispatcher.BeginInvoke(() => app.Dispatcher.BeginInvoke(Go, DispatcherPriority.Normal), DispatcherPriority.ApplicationIdle);
        app.Run();
    }
}
