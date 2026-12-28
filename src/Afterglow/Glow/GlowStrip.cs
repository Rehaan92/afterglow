using System.ComponentModel;
using System.Runtime.InteropServices;
using Afterglow.Services;
using Forms = System.Windows.Forms;

namespace Afterglow.Glow;

/// <summary>
/// One transparent, click-through window along one screen edge, fed with pixels directly.
/// Four narrow strips look the same as one full-screen window but have a fraction of the pixels,
/// and Windows does not mistake them for a full-screen app (which would hide the taskbar).
/// Created and closed on the UI thread; Present may be called from the render thread.
/// </summary>
sealed unsafe class GlowStrip : Forms.NativeWindow, IDisposable
{
    const int WS_POPUP = unchecked((int)0x80000000);
    const int LAYERED = 0x80000, TRANSPARENT = 0x20, TOOLWINDOW = 0x80, NOACTIVATE = 0x08000000, TOPMOST = 0x8;

    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct BLEND { public byte Op, Flags, Alpha, Format; }
    [StructLayout(LayoutKind.Sequential)]
    struct BITMAPINFO { public int Size, Width, Height; public short Planes, Bits; public int Compression, SizeImage, X, Y, Used, Important, Color; }

    [DllImport("gdi32.dll")] static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] static extern nint CreateDIBSection(nint dc, ref BITMAPINFO info, uint usage, out nint bits, nint section, uint offset);
    [DllImport("gdi32.dll")] static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(nint dc);
    [DllImport("user32.dll", SetLastError = true)]
    static extern bool UpdateLayeredWindow(nint hwnd, nint screen, POINT* at, POINT* size, nint source, POINT* from, uint key, BLEND* blend, uint flags);
    [DllImport("user32.dll")] static extern bool ShowWindow(nint hwnd, int command);
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);

    readonly nint _dc, _bitmap, _old;
    /// <summary>The view that shows this strip as a part of its picture. Then it has no window of its own.</summary>
    readonly GlowLayer? _inside;
    readonly object _copying = new();
    byte* _done;
    int _version;
    long Bytes => (long)Width * Height * 4;
    public bool HasWindow => _inside is null;

    public Display Display { get; }
    /// <summary>Position on the monitor, in physical pixels.</summary>
    public int X { get; }
    public int Y { get; }
    public int Width { get; }
    public int Height { get; }
    /// <summary>Premultiplied BGRA, top row first.</summary>
    public uint* Pixels { get; }
    /// <summary>See GlowPainter.Distances.</summary>
    public ushort[] Distances { get; }

    /// <summary>See GlowPainter.Perimeter.</summary>
    public float[] Perimeter { get; }

    public GlowStrip(Display display, int x, int y, int width, int height, GlowLayer? inside = null)
    {
        (Display, X, Y, Width, Height, _inside) = (display, x, y, width, height, inside);
        if (inside is not null) _done = (byte*)NativeMemory.AllocZeroed((nuint)Bytes);
        else CreateHandle(new Forms.CreateParams
        {
            Caption = "Afterglow light",
            Style = WS_POPUP,
            ExStyle = LAYERED | TRANSPARENT | TOOLWINDOW | NOACTIVATE | TOPMOST,
            X = display.X + x, Y = display.Y + y, Width = width, Height = height,
        });
        var info = new BITMAPINFO { Size = 40, Width = width, Height = -height, Planes = 1, Bits = 32 };
        _dc = CreateCompatibleDC(0);
        _bitmap = CreateDIBSection(_dc, ref info, 0, out nint bits, 0, 0);
        if (bits == 0) throw new Win32Exception("Could not create the glow bitmap");
        _old = SelectObject(_dc, _bitmap);
        Pixels = (uint*)bits;
        Distances = GlowPainter.Distances(this, 14 * display.Scale);
        Perimeter = GlowPainter.Around(this);
    }

    /// <summary>Hands the finished pixels to Windows.</summary>
    public void Present()
    {
        if (_inside is not null)
        {
            // A copy, so that the UI thread never waits for a strip that is being painted.
            lock (_copying) { Buffer.MemoryCopy(Pixels, _done, Bytes, Bytes); _version++; }
            _inside.Arrived();
            return;
        }
        POINT size = new() { X = Width, Y = Height }, from = default, at = new() { X = Display.X + X, Y = Display.Y + Y };
        var blend = new BLEND { Alpha = 255, Format = 1 };
        UpdateLayeredWindow(Handle, 0, &at, &size, _dc, &from, 0, &blend, 2);
    }

    /// <summary>Copies the finished pixels, if there are new ones. On the UI thread.</summary>
    internal bool Waits(int seen) { lock (_copying) return _done is not null && seen != _version; }
    static readonly System.Windows.Duration NoWait = new(TimeSpan.Zero);
    public unsafe bool Take(System.Windows.Media.Imaging.WriteableBitmap to, ref int seen)
    {
        lock (_copying)
        {
            if (_done is null || seen == _version) return false;
            // While the graphics card still copies the picture before, this one is left out: waiting for it would hold up the whole app.
            if (!to.TryLock(NoWait)) return false;
            try
            {
                Buffer.MemoryCopy((void*)_done, (void*)to.BackBuffer, (long)to.BackBufferStride * Height, Bytes);
                to.AddDirtyRect(new System.Windows.Int32Rect(0, 0, Width, Height));
            }
            finally { to.Unlock(); }
            seen = _version;
            return true;
        }
    }

    public void Show(bool on) { if (HasWindow) ShowWindow(Handle, on ? 8 : 0); }       // 8 = show without activating

    /// <summary>Back above other always-on-top windows, such as the taskbar.</summary>
    public void Raise() { if (HasWindow) SetWindowPos(Handle, -1, 0, 0, 0, 0, 0x1 | 0x2 | 0x10 | 0x200 | 0x4000); }

    protected override void WndProc(ref Forms.Message m)
    {
        switch (m.Msg)
        {
            case Native.WM_NCHITTEST: m.Result = -1; return;       // HTTRANSPARENT
            case Native.WM_MOUSEACTIVATE: m.Result = 3; return;    // MA_NOACTIVATE
            case Native.WM_DPICHANGED: m.Result = 0; return;       // already sized in physical pixels
        }
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        if (HasWindow) DestroyHandle();
        lock (_copying) { NativeMemory.Free(_done); _done = null; }
        SelectObject(_dc, _old);
        DeleteObject(_bitmap);
        DeleteDC(_dc);
    }
}
