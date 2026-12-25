using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Afterglow.Services;

static class Native
{
    public const int WM_DPICHANGED = 0x02E0, WM_NCHITTEST = 0x0084, WM_MOUSEACTIVATE = 0x0021, WM_HOTKEY = 0x0312;
    public static readonly nint HWND_TOPMOST = -1;
    const int GWL_EXSTYLE = -20;
    const uint SWP_NOSIZE = 1, SWP_NOMOVE = 2, SWP_NOACTIVATE = 0x10, SWP_NOOWNERZORDER = 0x200;

    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct MONITORINFOEX
    {
        public int Size; public RECT Monitor, Work; public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct DISPLAY_DEVICE
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key;
    }

    public delegate bool MonitorProc(nint monitor, nint dc, nint rect, nint data);
    [DllImport("user32.dll")] public static extern bool EnumDisplayMonitors(nint dc, nint clip, MonitorProc proc, nint data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool GetMonitorInfo(nint monitor, ref MONITORINFOEX info);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool EnumDisplayDevices(string device, uint index, ref DISPLAY_DEVICE info, uint flags);
    [DllImport("shcore.dll")] public static extern int GetDpiForMonitor(nint monitor, int type, out uint x, out uint y);
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern nint GetWindowLongPtr(nint hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern nint SetWindowLongPtr(nint hwnd, int index, nint value);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);
    [DllImport("gdi32.dll")] static extern nint CreateRoundRectRgn(int l, int t, int r, int b, int w, int h);
    [DllImport("user32.dll")] static extern int SetWindowRgn(nint hwnd, nint region, bool redraw);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterHotKey(nint hwnd, int id, uint mods, uint key);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(nint hwnd, int id);
    [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint flags);

    public static nint Handle(Window w) => new WindowInteropHelper(w).Handle;

    public static void AddExStyle(Window w, bool clickThrough)
    {
        const int TRANSPARENT = 0x20, TOOLWINDOW = 0x80, NOACTIVATE = 0x08000000;
        nint style = GetWindowLongPtr(Handle(w), GWL_EXSTYLE);
        SetWindowLongPtr(Handle(w), GWL_EXSTYLE, style | TOOLWINDOW | (clickThrough ? TRANSPARENT | NOACTIVATE : 0));
    }

    /// <summary>Places a window in physical pixels, above everything, without giving it focus.</summary>
    public static void PlaceTopmost(Window w, int x, int y, int width, int height) =>
        SetWindowPos(Handle(w), HWND_TOPMOST, x, y, width, height, SWP_NOACTIVATE | SWP_NOOWNERZORDER);

    public static void RaiseTopmost(Window w) =>
        SetWindowPos(Handle(w), HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);

    public static bool IsWindows11 { get; } = Environment.OSVersion.Version.Build >= 22000;

    public static void DarkFrame(Window w)
    {
        int on = 1, round = 2, none = unchecked((int)0xFFFFFFFE);
        DwmSetWindowAttribute(Handle(w), 20, ref on, 4);
        if (!IsWindows11) return;
        DwmSetWindowAttribute(Handle(w), 33, ref round, 4);
        DwmSetWindowAttribute(Handle(w), 34, ref none, 4);
    }

    /// <summary>Windows 10 has no rounded windows, so cut the corners by hand.</summary>
    public static void RoundRegion(Window w, int width, int height, int radius) =>
        SetWindowRgn(Handle(w), CreateRoundRectRgn(0, 0, width + 1, height + 1, radius * 2, radius * 2), true);

    public static void KeepAwake(bool on) =>
        SetThreadExecutionState(on ? 0x80000000 | 0x1 | 0x2 : 0x80000000);
}

/// <summary>A monitor, in physical pixels.</summary>
public sealed record Display(string Id, string Name, int X, int Y, int Width, int Height, double Scale, bool Primary)
{
    /// <summary>Stays the same when Windows numbers the displays differently, for example after docking.</summary>
    public string Key { get; init; } = Id;

    /// <summary>Lets the checks pretend other monitors exist.</summary>
    internal static List<Display>? Pretend { get; set; }

    public static List<Display> All()
    {
        if (Pretend is not null) return Pretend;
        var list = new List<Display>();
        Native.EnumDisplayMonitors(0, 0, (monitor, _, _, _) =>
        {
            var info = new Native.MONITORINFOEX { Size = Marshal.SizeOf<Native.MONITORINFOEX>() };
            if (!Native.GetMonitorInfo(monitor, ref info)) return true;
            double scale = Native.GetDpiForMonitor(monitor, 0, out uint dpi, out _) == 0 ? dpi / 96.0 : 1;
            var device = new Native.DISPLAY_DEVICE { Size = Marshal.SizeOf<Native.DISPLAY_DEVICE>() };
            string name = Native.EnumDisplayDevices(info.Device, 0, ref device, 0) ? device.Description : info.Device;
            // The same question again, with a flag that asks for the path of the device itself
            var path = new Native.DISPLAY_DEVICE { Size = Marshal.SizeOf<Native.DISPLAY_DEVICE>() };
            string key = Native.EnumDisplayDevices(info.Device, 0, ref path, 1) && path.Id is { Length: > 0 } id ? id : info.Device;
            var r = info.Monitor;
            list.Add(new Display(info.Device, name, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, scale, (info.Flags & 1) != 0) { Key = key });
            return true;
        }, 0);
        return list.OrderByDescending(d => d.Primary).ThenBy(d => d.X).ToList();
    }
}
