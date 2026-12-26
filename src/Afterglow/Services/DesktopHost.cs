using System.Runtime.InteropServices;

namespace Afterglow.Services;

/// <summary>
/// Puts a window behind the desktop icons. Windows has no official way to do that, so everything is checked: when it can't be done here,
/// Attach says so and nothing has changed.
/// </summary>
static class DesktopHost
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern nint FindWindowEx(nint parent, nint after, string? name, string? title);
    [DllImport("user32.dll")] static extern nint SendMessageTimeout(nint hwnd, uint msg, nint w, nint l, uint flags, uint wait, out nint result);
    [DllImport("user32.dll")] static extern nint SetParent(nint child, nint parent);
    [DllImport("user32.dll")] static extern nint GetAncestor(nint hwnd, uint which);
    [DllImport("user32.dll")] static extern nint GetWindow(nint hwnd, uint which);
    [DllImport("user32.dll")] static extern bool IsWindow(nint hwnd);
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern nint GetWindowLongPtr(nint hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern nint SetWindowLongPtr(nint hwnd, int index, nint value);
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(nint hwnd, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] static extern int MapWindowPoints(nint from, nint to, ref POINT p, uint count);
    [DllImport("user32.dll")] static extern bool RedrawWindow(nint hwnd, nint rect, nint region, uint flags);
    [DllImport("user32.dll")] static extern bool GetWindowRect(nint hwnd, out Native.RECT r);
    struct POINT { public int X, Y; }

    const int STYLE = -16, EXSTYLE = -20;
    const long CHILD = 0x40000000, POPUP = 0x80000000, LAYERED = 0x80000, NOACTIVATE = 0x08000000, TOPMOST = 0x8, TRANSPARENT = 0x20, NOREDIRECTION = 0x200000;

    /// <param name="Parent">The window that holds the wallpaper.</param>
    /// <param name="Icons">The desktop icons, if they are in there too. Our window goes right behind them.</param>
    /// <param name="Raised">Windows 11 since 24H2, where the desktop is drawn in one piece.</param>
    public readonly record struct Place(nint Parent, nint Icons, bool Raised);
    /// <summary>Lets the checks use a window of their own in place of the desktop.</summary>
    internal static Func<Place?>? Pretend;

    public static Place? Find()
    {
        if (Pretend is not null) return Pretend();
        nint desktop = FindWindowEx(0, 0, "Progman", null);
        if (desktop == 0) return null;
        // Asks the desktop to make room for a window behind the icons, as it does for its own slide show.
        SendMessageTimeout(desktop, 0x052C, 0xD, 1, 0, 1000, out _);
        if ((GetWindowLongPtr(desktop, EXSTYLE) & NOREDIRECTION) != 0 && FindWindowEx(desktop, 0, "SHELLDLL_DefView", null) is not 0 and var icons) return new Place(desktop, icons, true);
        // Before that the icons are in one window and the wallpaper is in the next.
        for (nint top = 0; (top = FindWindowEx(0, top, null, null)) != 0;)
            if (FindWindowEx(top, 0, "SHELLDLL_DefView", null) != 0 && FindWindowEx(0, top, "WorkerW", null) is not 0 and var behind) return new Place(behind, 0, false);
        return null;
    }

    /// <summary>Makes a window that is not visible yet part of the desktop.</summary>
    public static bool Attach(nint hwnd, Place at)
    {
        long style = GetWindowLongPtr(hwnd, STYLE), ex = GetWindowLongPtr(hwnd, EXSTYLE);
        SetWindowLongPtr(hwnd, STYLE, (nint)(style & ~POPUP | CHILD));
        SetWindowLongPtr(hwnd, EXSTYLE, (nint)(ex & ~TOPMOST | NOACTIVATE | TRANSPARENT | (at.Raised ? LAYERED : 0)));
        if (at.Raised) SetLayeredWindowAttributes(hwnd, 0, 255, 2);
        SetParent(hwnd, at.Parent);
        return GetAncestor(hwnd, 1) == at.Parent;
    }

    public static void Move(nint hwnd, Place at, Display d)
    {
        var p = new POINT { X = d.X, Y = d.Y };
        MapWindowPoints(0, at.Parent, ref p, 1);
        SetWindowPos(hwnd, at.Icons, p.X, p.Y, d.Width, d.Height, 0x10);
    }

    /// <summary>Whether the window is where it should be: in the desktop, behind the icons, and covering its display.</summary>
    public static bool Holds(nint hwnd, Place at, Display d)
    {
        if (!IsWindow(hwnd) || GetAncestor(hwnd, 1) != at.Parent || !GetWindowRect(hwnd, out var r)) return false;
        if (Math.Abs(r.Left - d.X) > 1 || Math.Abs(r.Top - d.Y) > 1 || Math.Abs(r.Right - r.Left - d.Width) > 1 || Math.Abs(r.Bottom - r.Top - d.Height) > 1) return false;
        if (at.Icons == 0) return true;
        for (nint w = at.Icons; (w = GetWindow(w, 2)) != 0;) if (w == hwnd) return true;
        return false;
    }

    /// <summary>Shows the user's own wallpaper again.</summary>
    public static void Refresh(Place at) { if (IsWindow(at.Parent)) RedrawWindow(at.Parent, 0, 0, 0x1 | 0x4 | 0x80); }
}
