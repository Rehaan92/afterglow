using System.Text.Json.Serialization;

namespace Afterglow.Services;

/// <summary>What a display shows.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ScreenRole
{
    Lyrics, AlbumArt, CoverPage, EdgeOnly, Off,
    /// <summary>The two halves of two-screen mode: the cover with the controls, and the lyrics without any. Never saved for a display.</summary>
    Controls, Stage,
    /// <summary>The lyrics screen behind the desktop icons. Never saved for a display either.</summary>
    Wallpaper,
}

/// <summary>Which display shows what. Displays are remembered by the monitor and the socket it is plugged into.</summary>
public static class Screens
{
    public static readonly (ScreenRole Role, string Name, string Short)[] Names =
    [
        (ScreenRole.Lyrics, "Lyrics", "Lyrics"), (ScreenRole.AlbumArt, "Album art", "Art"), (ScreenRole.CoverPage, "Cover page", "Cover"),
        (ScreenRole.EdgeOnly, "Edge light only", "Edge"), (ScreenRole.Off, "Off", "Off"),
    ];

    /// <summary>Lyrics, album art and the cover page fill the display.</summary>
    public static bool Fills(this ScreenRole r) => r is not (ScreenRole.EdgeOnly or ScreenRole.Off);

    /// <summary>Every connected display with its role, the main one first.</summary>
    public static List<(Display Display, ScreenRole Role)> Roles(Settings s)
    {
        var all = Display.All();
        if (Two(s, all) is var (control, stage))
            return all.Select(d => (d, d == control ? ScreenRole.Controls : d == stage ? ScreenRole.Stage
                : s.Screens.GetValueOrDefault(d.Key, ScreenRole.Off) is var r && r != ScreenRole.Lyrics ? r : ScreenRole.Off)).ToList();
        // A display that was never set up stays dark, except the main one if nothing else shows the lyrics.
        bool elsewhere = all.Any(d => s.Screens.GetValueOrDefault(d.Key, ScreenRole.Off) == ScreenRole.Lyrics);
        return all.Select((d, i) => (d, s.Screens.TryGetValue(d.Key, out var r) ? r : i == 0 && !elsewhere ? ScreenRole.Lyrics : ScreenRole.Off)).ToList();
    }

    /// <summary>
    /// The control screen and the lyrics screen of two-screen mode, or null while it is off or only one display is connected.
    /// Nothing is forgotten when a monitor is unplugged, so it takes its place again when it returns.
    /// </summary>
    public static (Display Control, Display Stage)? Two(Settings s, List<Display>? all = null)
    {
        if (!s.TwoScreens) return null;
        all ??= Display.All();
        if (all.Count < 2) return null;
        var stage = all.FirstOrDefault(d => d.Key == s.StageDisplay);
        var control = all.FirstOrDefault(d => d.Key == s.ControlDisplay && d != stage);
        // At first the laptop's own screen has the controls. On a desktop PC, the main one.
        control ??= all.Where(d => d != stage).OrderByDescending(d => d.Internal).First();
        stage ??= all.First(d => d != control);
        return (control, stage);
    }

    /// <summary>Why two-screen mode can't be used now, in words for the user, or null when it can.</summary>
    public static string? TwoProblem() =>
        Display.All().Count >= 2 ? null
        : Display.Duplicated ? "Windows shows the same picture on both screens. Press Win+P and choose Extend."
        : "Only one screen is connected. Plug in your monitor, then press Win+P and choose Extend.";

    /// <summary>Switches two-screen mode on or off. Switched on without a second screen, it starts as soon as there is one.</summary>
    public static void SetTwo(Settings s, bool on)
    {
        s.TwoScreens = on;
        if (Two(s) is var (control, stage)) (s.ControlDisplay, s.StageDisplay) = (control.Key, stage.Key);
        s.Update();
        if (on) s.Chosen();
    }

    /// <summary>The controls and the lyrics change places.</summary>
    public static void Swap(Settings s)
    {
        if (Two(s) is not var (control, stage)) return;
        (s.ControlDisplay, s.StageDisplay) = (stage.Key, control.Key);
        s.Update();
    }

    public static void Choose(Settings s, Display display, ScreenRole role)
    {
        // Setting up a display by hand ends two-screen mode. The others keep what they show now, also those that were never set up.
        s.TwoScreens = false;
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
