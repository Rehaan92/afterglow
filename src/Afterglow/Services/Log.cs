using System.IO;

namespace Afterglow.Services;

public static class Log
{
    static readonly object Gate = new();
    public static string DataFolder { get; } = StoreApp.Installed ? StoreApp.Folder : Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Afterglow");

    public static void Write(string where, Exception ex) => Write($"{where}: {ex}");

    public static void Write(string text)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(DataFolder);
                var file = Path.Combine(DataFolder, "log.txt");
                if (File.Exists(file) && new FileInfo(file).Length > 500_000) File.Delete(file);
                File.AppendAllText(file, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {text}{Environment.NewLine}");
            }
        }
        catch { /* logging must never break the app */ }
    }
}
