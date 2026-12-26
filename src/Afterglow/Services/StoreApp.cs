using System.Runtime.InteropServices;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Activation;
using Windows.Storage;

namespace Afterglow.Services;

/// <summary>What is different when Afterglow was installed from the Microsoft Store: Windows gives it its own folder and its own way of starting.</summary>
public static class StoreApp
{
    /// <summary>The name of the start-up task in store/microsoft/AppxManifest.xml.</summary>
    const string TaskId = "AfterglowStartup";
    const int NoPackage = 15700;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetCurrentPackageFullName(ref int length, char[]? name);

    public static bool Installed { get; } = Detect();

    static bool Detect()
    {
        try { int length = 0; return GetCurrentPackageFullName(ref length, null) != NoPackage; }
        catch { return false; }
    }

    /// <summary>A folder other programs can open too, such as Notepad for the emoji list. Windows removes it with the app.</summary>
    public static string Folder => ApplicationData.Current.LocalFolder.Path;

    /// <summary>True when Windows opened the app at sign-in, which should stay in the tray.</summary>
    public static bool OpenedAtSignIn
    {
        get
        {
            if (!Installed) return false;
            try { return AppInstance.GetActivatedEventArgs()?.Kind == ActivationKind.StartupTask; }
            catch (Exception ex) { Log.Write("Activation", ex); return false; }
        }
    }

    public static bool StartsWithWindows
    {
        get => Wait(async () => (await StartupTask.GetAsync(TaskId)).State is StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy);
        set
        {
            bool done = Wait(async () =>
            {
                var task = await StartupTask.GetAsync(TaskId);
                if (!value) { task.Disable(); return true; }
                // Once someone switches it off in Windows' settings, only they can switch it on again, and only there.
                return await task.RequestEnableAsync() is StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy;
            });
            if (!done) throw new UnauthorizedAccessException("Windows keeps the start-up task switched off.");
        }
    }

    static T Wait<T>(Func<Task<T>> work) => Task.Run(work).GetAwaiter().GetResult();
}
