using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Afterglow.Core;
using Afterglow.Dj;
using Afterglow.Services;
using Afterglow.Views;

static partial class DjChecks
{
    /// <summary>How long the main thread is held up, with one thing switched off at a time.</summary>
    static async Task CostSteps(Afterglow.App app, string dir)
    {
        var (s, media) = app.Inner;
        async Task Cost(string name, Action off, Action on, bool mix = false)
        {
            off(); s.Update(); await Task.Delay(700);
            if (mix) { while (app.Dj.Player!.NextUp is null || app.Dj.Player.Mixing) await Task.Delay(20); app.Dj.Player.MixNow(); }
            double worst = 0, sum = 0; int n = 0, slow = 0; int frames = 0; EventHandler count = (_, _) => frames++;
            System.Windows.Media.CompositionTarget.Rendering += count;
            var all = Stopwatch.StartNew(); var c = Stopwatch.StartNew();
            while (all.Elapsed.TotalSeconds < (mix ? 11 : 3.5)) { c.Restart(); await Task.Delay(5); double ms = c.Elapsed.TotalMilliseconds; worst = Math.Max(worst, ms); sum += ms; n++; if (ms > 60) slow++; }
            System.Windows.Media.CompositionTarget.Rendering -= count;
            Console.WriteLine($"  {name,-30} longest {worst,4:0} ms, {slow} over 60 ms, {frames / all.Elapsed.TotalSeconds,3:0} frames/s");
            on(); s.Update();
        }
        SlowWork.Watch(app.Dispatcher); SlowWork.On = true;
        await Task.Delay(3000);
        await Cost("without DJ Mode", () => { }, () => { });
        await Cost("without DJ Mode, black", () => s.Background = LyricsBackground.Black, () => s.Background = LyricsBackground.Space);
        app.ToggleDj();
        var desk = app.DjWindow!;
        var dj = app.Dj.Player!; var lib = app.Dj.Library!;
        await lib.AddFolderAsync(dir);
        while (lib.Waiting > 0) await Task.Delay(50);
        s.Dj.Beats = 8; s.Dj.Mode = PickMode.Endless; dj.SettingsChanged();
        dj.Add(lib.Songs); dj.Play();
        await Task.Delay(4000);
        bool still = Environment.GetEnvironmentVariable("COST") != "mix";
        void None() { }
        if (still)
        {
            await Cost("all, no mix", None, None);
            await Cost("desk hidden", () => desk.Hide(), () => desk.Show());
            await Cost("no edge light", () => s.Glow = false, () => s.Glow = true);
            await Cost("black background", () => s.Background = LyricsBackground.Black, () => s.Background = LyricsBackground.Space);
            await Cost("desk and light hidden", () => { desk.Hide(); s.Glow = false; }, () => { desk.Show(); s.Glow = true; });
        }
        else
        {
            await Cost("mix, all", None, None, true);
            await Cost("mix, desk hidden", () => desk.Hide(), () => desk.Show(), true);
            await Cost("mix, black", () => s.Background = LyricsBackground.Black, () => s.Background = LyricsBackground.Space, true);
        }
    }
}
