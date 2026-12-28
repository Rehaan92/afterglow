using System.Diagnostics;
using System.Windows.Threading;
using Afterglow.Core;
using Afterglow.Services;
using Afterglow.Views;

/// <summary>Opens the app off the screen as people have it, two screens with everything on, and prints where the time goes.</summary>
static class StartChecks
{
    static readonly DateTime Began = Process.GetCurrentProcess().StartTime;
    static double _last;

    static void Mark(string what)
    {
        double now = (DateTime.Now - Began).TotalMilliseconds, jit = System.Runtime.JitInfo.GetCompilationTime().TotalMilliseconds;
        Console.WriteLine($"  {now,6:0} ms  (+{now - _last,5:0})  jit {jit,5:0} ms in {System.Runtime.JitInfo.GetCompiledMethodCount(),5}  {what}");
        _last = now;
    }

    public static void Run()
    {
        Mark("our code begins");
        if (Environment.GetCommandLineArgs().Contains("files")) AppDomain.CurrentDomain.AssemblyLoad += (_, a) => Console.WriteLine($"           {(DateTime.Now - Began).TotalMilliseconds,6:0} ms   thread {Environment.CurrentManagedThreadId}: {a.LoadedAssembly.GetName().Name}");
        LyricsWindow.Quiet = true;
        Hotkeys.Pretend = true;
        Display.Pretend = [new("far1", "Laptop", -30000, -20000, 1920, 1200, 1.5, true), new("far2", "Monitor", -24000, -20000, 1920, 1080, 1, false)];
        Afterglow.App.Prepared = new Settings
        {
            InMemoryOnly = true, TwoScreens = true, Style = LyricsStyle.Poster, Background = LyricsBackground.Space, Space = SpaceBody.Sun, SpaceMotion = SpaceMotion.BeatPulse, SpaceMatch = true,
            Orbit = true, Ring = true, Mode = GlowMode.Flash, SpaceBrightness = 1.6, SpaceFilter = SpaceFilter.AlbumColours,
        };
        Watchdog.Marked = what => Mark("-> " + what);
        var app = new Afterglow.App();
        app.InitializeComponent();
        SlowWork.Watch(app.Dispatcher);
        SlowWork.On = true;
        var began = Stopwatch.StartNew();
        app.Startup += (_, _) => app.Dispatcher.BeginInvoke(async () =>
        {
            Mark("the windows are drawn and the app waits for something to do");
            await Task.Delay(1500);
            app.Shutdown();
        }, DispatcherPriority.ApplicationIdle);
        app.Run();
    }
}
