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
        ui.Hooks.OperationStarted += (_, e) => _work = e.Operation;
        ui.Hooks.OperationCompleted += (_, _) => _work = null;
        new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Normal, (_, _) => Interlocked.Exchange(ref _beat, Stopwatch.GetTimestamp()), ui).Start();
        new Thread(() =>
        {
            bool told = false;
            long since = 0;
            var last = Stopwatch.GetTimestamp();
            while (!ui.HasShutdownStarted)
            {
                Thread.Sleep(1000);
                // The whole computer was asleep, or far too busy.
                bool slept = Stopwatch.GetElapsedTime(last).TotalMilliseconds > 3000;
                last = Stopwatch.GetTimestamp();
                if (slept) Interlocked.Exchange(ref _beat, last);
                double gap = Stopwatch.GetElapsedTime(Interlocked.Read(ref _beat)).TotalMilliseconds;
                if (gap > Limit && !told) { (told, since) = (true, Interlocked.Read(ref _beat)); Log.Write($"The app does not answer. Last: {Doing}. Now: {Work()}. Memory: {Environment.WorkingSet >> 20} MB"); }
                else if (gap < Limit && told) { told = false; Log.Write($"The app answers again, after {Stopwatch.GetElapsedTime(since).TotalSeconds:0} s."); }
            }
        }) { IsBackground = true, Name = "Watchdog" }.Start();
    }

    static volatile DispatcherOperation? _work;

    /// <summary>What the main thread is busy with, as far as it can be told.</summary>
    static string Work()
    {
        try
        {
            if (_work is not { } w) return "nothing of its own";
            var what = typeof(DispatcherOperation).GetField("_method", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.GetValue(w) as Delegate;
            return $"{what?.Method.DeclaringType?.FullName}.{what?.Method.Name}, {w.Priority}";
        }
        catch { return "unknown"; }
    }
}
