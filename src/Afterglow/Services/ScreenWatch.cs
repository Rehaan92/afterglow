using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;

namespace Afterglow.Services;

/// <summary>Notices full-screen games and other programs that hide the desktop, so that Afterglow can leave the graphics card to them.</summary>
public sealed class ScreenWatch
{
    delegate bool WindowProc(nint hwnd, nint data);
    [DllImport("user32.dll")] static extern bool EnumWindows(WindowProc proc, nint data);
    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] static extern bool IsZoomed(nint hwnd);
    [DllImport("user32.dll")] static extern bool GetWindowRect(nint hwnd, out Native.RECT r);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint hwnd, out uint process);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(nint hwnd, StringBuilder name, int most);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern nint GetWindowLongPtr(nint hwnd, int index);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out int value, int size);
    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);

    /// <summary>One window of another program, as far as it matters here.</summary>
    internal readonly record struct Seen(int X, int Y, int Right, int Bottom, bool Maximized, bool Front, string Class, bool Overlay);
    /// <summary>Lets the checks pretend that other programs are open.</summary>
    internal static Func<List<Seen>>? Pretend;

    readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1.2) };
    readonly Func<bool> _needed;
    /// <summary>A program that is not Afterglow fills a whole screen and is in use, as games do.</summary>
    public bool Game { get; private set; }
    /// <summary>Displays (by Key) whose desktop can't be seen.</summary>
    public IReadOnlyCollection<string> Hidden { get; private set; } = [];
    public event Action? Changed;

    /// <param name="needed">Nothing is looked at while this is false.</param>
    public ScreenWatch(Func<bool> needed)
    {
        _needed = needed;
        _timer.Tick += (_, _) => Look();
        _timer.Start();
    }

    internal void Look()
    {
        bool game = false; List<string> hidden = [];
        if (_needed())
            try { (game, hidden) = Judge(Pretend?.Invoke() ?? Windows(), Display.All()); }
            catch (Exception ex) { Log.Write("Other windows", ex); }
        // Exclusive full-screen games tell Windows, and may have no window that can be measured.
        if (!game && Pretend is null && _needed() && SHQueryUserNotificationState(out int state) == 0 && state == 3) game = true;
        if (game == Game && hidden.SequenceEqual(Hidden)) return;
        (Game, Hidden) = (game, hidden);
        Changed?.Invoke();
    }

    internal static (bool Game, List<string> Hidden) Judge(List<Seen> windows, List<Display> displays)
    {
        static bool Covers(Seen w, Display d) => w.X <= d.X && w.Y <= d.Y && w.Right >= d.X + d.Width && w.Bottom >= d.Y + d.Height;
        static bool On(Seen w, Display d) => (w.X + w.Right) / 2 is var x && (w.Y + w.Bottom) / 2 is var y && x >= d.X && x < d.X + d.Width && y >= d.Y && y < d.Y + d.Height;
        // The desktop, the taskbar and the task switcher are Windows itself.
        var others = windows.Where(w => w.Class is not ("Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "XamlExplorerHostIslandWindow" or "MultitaskingViewFrame" or "ForegroundStaging" or "Windows.UI.Core.CoreWindow")).ToList();
        bool game = others.Any(w => w.Front && !w.Maximized && displays.Any(d => Covers(w, d)));
        // Some programs keep an invisible window over the whole screen; that hides nothing.
        return (game, displays.Where(d => others.Any(w => !w.Overlay && (w.Maximized && On(w, d) || Covers(w, d)))).Select(d => d.Key).ToList());
    }

    static List<Seen> Windows()
    {
        var list = new List<Seen>();
        nint front = GetForegroundWindow();
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h) || IsIconic(h)) return true;
            bool big = IsZoomed(h);
            if (!GetWindowRect(h, out var r) || !big && r.Right - r.Left < 640) return true;
            GetWindowThreadProcessId(h, out uint process);
            if (process == Environment.ProcessId || DwmGetWindowAttribute(h, 14, out int cloaked, 4) == 0 && cloaked != 0) return true;
            var name = new StringBuilder(64);
            GetClassName(h, name, 64);
            long ex = GetWindowLongPtr(h, -20);
            list.Add(new Seen(r.Left, r.Top, r.Right, r.Bottom, big, h == front, name.ToString(), (ex & (0x20 | 0x80 | 0x08000000)) != 0 || (ex & 0x80000) != 0 && !big));
            return true;
        }, 0);
        return list;
    }
}
