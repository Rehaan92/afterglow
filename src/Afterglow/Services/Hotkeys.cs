using System.Windows.Interop;

namespace Afterglow.Services;

public sealed class Hotkeys : IDisposable
{
    const uint Alt = 1, Ctrl = 2, NoRepeat = 0x4000;
    readonly HwndSource _window = new(new HwndSourceParameters("Afterglow hotkeys") { ParentWindow = -3 });
    readonly Dictionary<int, Action> _actions = [];

    /// <summary>Set by the checks, which must not take shortcuts away from a copy that is in use.</summary>
    internal static bool Pretend;

    public Hotkeys() => _window.AddHook(Hook);

    /// <summary>Returns false when another program already owns the shortcut.</summary>
    public bool AddCtrlAlt(char key, Action action)
    {
        int id = _actions.Count + 1;
        if (!Pretend && !Native.RegisterHotKey(_window.Handle, id, Ctrl | Alt | NoRepeat, char.ToUpperInvariant(key))) return false;
        _actions[id] = action;
        return true;
    }

    nint Hook(nint hwnd, int msg, nint w, nint l, ref bool handled)
    {
        if (msg == Native.WM_HOTKEY && _actions.TryGetValue((int)w, out var action)) { handled = true; action(); }
        return 0;
    }

    public void Dispose()
    {
        foreach (var id in _actions.Keys) Native.UnregisterHotKey(_window.Handle, id);
        _window.Dispose();
    }
}
