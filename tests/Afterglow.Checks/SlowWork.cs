using System.Diagnostics;
using System.Reflection;
using System.Windows.Threading;

/// <summary>Names the pieces of work that keep the main thread busy.</summary>
static class SlowWork
{
    public static bool On;
    /// <summary>All work of frames so far, in ms.</summary>
    public static double Frames; public static int Count;
    static string Name(Delegate? d) => d is null ? "?" : d.Method.DeclaringType + "." + d.Method.Name;
    public static void Watch(Dispatcher d)
    {
        var began = new Dictionary<DispatcherOperation, long>();
        var method = typeof(DispatcherOperation).GetField("_method", BindingFlags.NonPublic | BindingFlags.Instance);
        double paused = 0; int full = 0;
        d.Hooks.OperationStarted += (_, e) => { began[e.Operation] = Stopwatch.GetTimestamp(); (paused, full) = (GC.GetTotalPauseDuration().TotalMilliseconds, GC.CollectionCount(2)); };
        d.Hooks.OperationCompleted += (_, e) =>
        {
            if (!began.Remove(e.Operation, out long at)) return;
            double ms = Stopwatch.GetElapsedTime(at).TotalMilliseconds;
            if (e.Operation.Priority is DispatcherPriority.Render or DispatcherPriority.Input) { Frames += ms; if (ms > 40) Count++; }
            if (On && ms > 40) Console.WriteLine($"      {ms:0} ms  {e.Operation.Priority}  {Name(method?.GetValue(e.Operation) as Delegate)}  (last: {Afterglow.Services.Watchdog.Doing}), memory clean-up {GC.GetTotalPauseDuration().TotalMilliseconds - paused:0} ms, {GC.CollectionCount(2) - full} full");
        };
    }
}
