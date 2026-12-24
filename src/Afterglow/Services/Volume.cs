using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace Afterglow.Services;

/// <summary>The loudness slider. Level and events belong to the UI thread.</summary>
public abstract class Volume
{
    /// <summary>0 to 1, or null while unknown.</summary>
    public double? Level { get; private set; }
    /// <summary>True for the music app alone, false for the whole PC.</summary>
    public bool OnlyApp { get; private set; }
    public event Action? Changed;

    /// <summary>Reads the level again; someone may have changed it elsewhere.</summary>
    public abstract void Refresh();
    public abstract void Set(double level);

    protected void Report(double? level, bool app)
    {
        if (level == Level && app == OnlyApp) return;
        (Level, OnlyApp) = (level, app);
        Changed?.Invoke();
    }
}

/// <summary>
/// The music app's own level in the Windows volume mixer, or the system volume if the app can't be found there.
/// Windows' audio calls can be slow, so they all happen in the background, one after the other.
/// </summary>
public sealed class SystemVolume(Func<string?> appId) : Volume
{
    readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    readonly SemaphoreSlim _turn = new(1);
    double? _wanted;
    bool _busy;

    public override void Refresh() { if (_wanted is null) Work(); }
    public override void Set(double level) { _wanted = Math.Clamp(level, 0, 1); Report(_wanted, OnlyApp); Work(); }

    async void Work()
    {
        if (_busy) return;                      // the loop below picks up the newest wish
        _busy = true;
        try
        {
            do
            {
                double? wish = _wanted;
                string? app = appId();
                await _turn.WaitAsync();
                (double Level, bool App)? seen;
                try { seen = await Task.Run(() => Apply(app, wish)); }
                finally { _turn.Release(); }
                if (_wanted == wish) { _wanted = null; if (seen is { } s) Report(wish ?? s.Level, s.App); }
            } while (_wanted is not null);
        }
        catch (Exception ex) { Log.Write("Volume", ex); _wanted = null; }
        finally { _busy = false; }
    }

    static (double, bool)? Apply(string? app, double? wish)
    {
        using var devices = new MMDeviceEnumerator();
        using var device = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        if (app is not null)
        {
            var all = device.AudioSessionManager.Sessions;
            double? level = null;
            for (int i = 0; i < all.Count; i++)
            {
                using var s = all[i];
                try
                {
                    if (s.IsSystemSoundsSession || s.State == AudioSessionState.AudioSessionStateExpired || !Belongs(app, s.GetProcessID)) continue;
                    if (wish is { } w) { s.SimpleAudioVolume.Volume = (float)w; if (w > 0 && s.SimpleAudioVolume.Mute) s.SimpleAudioVolume.Mute = false; }
                    level = Math.Max(level ?? 0, s.SimpleAudioVolume.Mute ? 0 : s.SimpleAudioVolume.Volume);
                }
                catch (Exception ex) when (ex is COMException or ArgumentException or InvalidOperationException) { }      // the app has just closed
            }
            if (level is { } found) return (found, true);
        }
        var master = device.AudioEndpointVolume;
        if (wish is { } m) { master.MasterVolumeLevelScalar = (float)m; if (m > 0 && master.Mute) master.Mute = false; }
        return (master.Mute ? 0 : master.MasterVolumeLevelScalar, false);
    }

    [DllImport("kernel32.dll", SetLastError = true)] static extern nint OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(nint h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetApplicationUserModelId(nint process, ref uint length, StringBuilder id);

    static bool Belongs(string app, uint pid)
    {
        string? package = null;
        nint h = OpenProcess(0x1000, false, pid);          // may only read basic facts
        if (h != 0)
        {
            uint length = 200;
            var id = new StringBuilder((int)length);
            if (GetApplicationUserModelId(h, ref length, id) == 0) package = id.ToString();
            CloseHandle(h);
        }
        using var p = Process.GetProcessById((int)pid);
        return Same(app, p.ProcessName, package);
    }

    /// <summary>Whether a player's id, as the media controls give it, means this process.</summary>
    public static bool Same(string app, string process, string? package)
    {
        static string Family(string s) => s.Split('!')[0];
        if (package is not null && Family(package).Equals(Family(app), StringComparison.OrdinalIgnoreCase)) return true;
        // "Spotify.exe", "Chrome", "MSEdge", "Company.Chrome._crx_..." or a full path
        var parts = app.Split(['\\', '/', '.', '!', '_', ' ']);
        return process.Length >= 3 && (parts.Contains(process, StringComparer.OrdinalIgnoreCase) || app.Contains(process + ".exe", StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>For the demo: a slider that changes nothing.</summary>
public sealed class DemoVolume : Volume
{
    public override void Refresh() { if (Level is null) Report(0.7, true); }
    public override void Set(double level) => Report(Math.Clamp(level, 0, 1), true);
}
