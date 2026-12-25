using System.Text.Json.Serialization;

namespace Afterglow.Services;

/// <summary>What a display shows.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ScreenRole { Lyrics, AlbumArt, CoverPage, EdgeOnly, Off }

/// <summary>Which display shows what. Displays are remembered by the monitor and the socket it is plugged into.</summary>
public static class Screens
{
    public static readonly (ScreenRole Role, string Name, string Short)[] Names =
    [
        (ScreenRole.Lyrics, "Lyrics", "Lyrics"), (ScreenRole.AlbumArt, "Album art", "Art"), (ScreenRole.CoverPage, "Cover page", "Cover"),
        (ScreenRole.EdgeOnly, "Edge light only", "Edge"), (ScreenRole.Off, "Off", "Off"),
    ];

    /// <summary>Lyrics, album art and the cover page fill the display.</summary>
    public static bool Fills(this ScreenRole r) => r is ScreenRole.Lyrics or ScreenRole.AlbumArt or ScreenRole.CoverPage;

    /// <summary>Every connected display with its role, the main one first.</summary>
    public static List<(Display Display, ScreenRole Role)> Roles(Settings s)
    {
        var all = Display.All();
        // A display that was never set up stays dark, except the main one if nothing else shows the lyrics.
        bool elsewhere = all.Any(d => s.Screens.GetValueOrDefault(d.Key, ScreenRole.Off) == ScreenRole.Lyrics);
        return all.Select((d, i) => (d, s.Screens.TryGetValue(d.Key, out var r) ? r : i == 0 && !elsewhere ? ScreenRole.Lyrics : ScreenRole.Off)).ToList();
    }

    public static void Choose(Settings s, Display display, ScreenRole role)
    {
        // The others keep what they show now, also those that were never set up.
        foreach (var (d, r) in Roles(s)) s.Screens[d.Key] = d.Key == display.Key ? role : r;
        s.Update();
        if (role.Fills()) s.Chosen();
    }

    /// <summary>"1 (main)", "2" and so on, in the order of Roles.</summary>
    public static string Label(int index, int count) => count == 1 ? "This display" : index == 0 ? "Display 1 (main)" : $"Display {index + 1}";
    public static string Details(Display d) => $"{d.Name} ({d.Width} × {d.Height})";

    /// <summary>Takes over the single choice that versions before 1.2 saved.</summary>
    internal static void Migrate(Settings s)
    {
        if (s.Monitor is { } old && s.Screens.Count == 0 && old != "primary")
            foreach (var (d, i) in Display.All().Select((d, i) => (d, i)))
                if (old == "all") s.Screens[d.Key] = i == 0 ? ScreenRole.Lyrics : ScreenRole.EdgeOnly;
                else if (old == d.Id) s.Screens[d.Key] = ScreenRole.Lyrics;
        s.Monitor = null;
    }
}
