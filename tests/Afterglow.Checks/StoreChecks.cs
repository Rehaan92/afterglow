using System.IO;
using Afterglow.Services;
using Windows.Media.Control;

/// <summary>Runs inside the installed Store package (see tools/test-msix.ps1), where Windows treats the app differently.</summary>
static class StoreChecks
{
    public static async Task RunAsync(Action<string, bool, string> check)
    {
        check("runs as a Store app", StoreApp.Installed, "");
        if (!StoreApp.Installed) return;
        check("keeps its files in its own folder", Log.DataFolder.Contains(@"\Packages\"), Log.DataFolder);
        var file = Path.Combine(Log.DataFolder, "check.txt");
        File.WriteAllText(file, "x");
        check("can write there", File.Exists(file), "");
        File.Delete(file);
        try
        {
            AutoStart.Enabled = false; bool before = AutoStart.Enabled;
            AutoStart.Enabled = true; bool on = AutoStart.Enabled;
            AutoStart.Enabled = false;
            check("start with Windows can be switched on and off", !before && on && !AutoStart.Enabled, "");
        }
        catch (Exception ex) { check("start with Windows can be switched on and off", false, ex.Message); }
        try { check("may see what is playing", await GlobalSystemMediaTransportControlsSessionManager.RequestAsync() is not null, ""); }
        catch (Exception ex) { check("may see what is playing", false, ex.Message); }
        check("was not opened at sign-in", !StoreApp.OpenedAtSignIn, "");
    }
}
