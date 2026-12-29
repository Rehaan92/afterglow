using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Afterglow.Services;

/// <summary>Opens song links in the Spotify app. If Spotify's window comes to the front for that, the window in use before gets its place back.</summary>
static class SpotifyLink
{
    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] static extern bool ShowWindow(nint window, int how);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint window, out uint process);

    static bool IsSpotify(nint window)
    {
        if (window == 0) return false;
        GetWindowThreadProcessId(window, out uint id);
        try { using var p = Process.GetProcessById((int)id); return p.ProcessName.Equals("Spotify", StringComparison.OrdinalIgnoreCase); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return false; }
    }

    static nint Main()
    {
        foreach (var p in Process.GetProcessesByName("Spotify")) using (p) if (p.MainWindowHandle != 0) return p.MainWindowHandle;
        return 0;
    }

    public static bool Open(string link)
    {
        if (!link.StartsWith("spotify:", StringComparison.Ordinal)) return false;
        nint before = GetForegroundWindow(), spotify = Main();
        bool away = spotify == 0 || IsIconic(spotify) || !IsWindowVisible(spotify);
        try { Process.Start(new ProcessStartInfo(link) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) { Log.Write("Opening a Spotify link: " + ex.Message); return false; }
        if (before != 0 && !IsSpotify(before)) _ = Task.Run(() => GiveBack(before, away));
        return true;
    }

    /// <param name="away">Spotify's window was minimized or closed before.</param>
    static async Task GiveBack(nint before, bool away)
    {
        try
        {
            for (int i = 0; i < 50; i++)
            {
                await Task.Delay(100);
                nint front = GetForegroundWindow();
                if (front == before || !IsSpotify(front)) continue;
                SetForegroundWindow(before);
                await Task.Delay(120);
                if (GetForegroundWindow() is var now && IsSpotify(now) && away) ShowWindow(now, 6);     // minimized again, as it was
                return;
            }
        }
        catch (Exception ex) { Log.Write("Spotify's window", ex); }
    }
}
