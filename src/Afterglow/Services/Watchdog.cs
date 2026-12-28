using System.Diagnostics;
using System.Windows.Threading;

namespace Afterglow.Services;

/// <summary>Writes to the log when the app stops answering, because a frozen app cannot say so itself.</summary>
static class Watchdog
{
    const int Limit = 4000;
    static long _beat;
    /// <summary>What the app was last busy with.</summary>
    public static string Doing { get => _doing; set { _doing = value; Marked?.Invoke(value); } }
    static volatile string _doing = "starting";
    /// <summary>For the checks, which measure how long each part takes.</summary>
    internal static Action<string>? Marked;

    public static void Start(Dispatcher ui)
    {
        _beat = Stopwatch.GetTimestamp();
        new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Normal, (_, _) => Interlocked.Exchange(ref _beat, Stopwatch.GetTimestamp()), ui).Start();
        new Thread(() =>
        {
            bool told = false;
            var last = Stopwatch.GetTimestamp();
            while (!ui.HasShutdownStarted)
            {
                Thread.Sleep(1000);
                // The whole computer was asleep, or far too busy.
                bool slept = Stopwatch.GetElapsedTime(last).TotalMilliseconds > 3000;
                last = Stopwatch.GetTimestamp();
                if (slept) Interlocked.Exchange(ref _beat, last);
                double gap = Stopwatch.GetElapsedTime(Interlocked.Read(ref _beat)).TotalMilliseconds;
                if (gap > Limit && !told) { told = true; Log.Write($"The app does not answer. Last: {Doing}. Memory: {Environment.WorkingSet >> 20} MB"); }
                else if (gap < Limit && told) { told = false; Log.Write("The app answers again."); }
            }
        }) { IsBackground = true, Name = "Watchdog" }.Start();
    }
}
