using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Media;
using System.Windows.Threading;
using Afterglow.Core;
using Microsoft.Win32;

namespace Afterglow.Services;

public enum GlowMode { Still, Pulse, Chase, Split, Liquid, Flash }
/// <summary>Where the time is shown over the lyrics: large at the top, or small in a corner.</summary>
public enum ClockPlace { Large, TopLeft, TopRight, BottomLeft, BottomRight, Off }
public enum LyricsStyle { Focus, Constellation, Chat, Fisheye, Poster }
public enum ParticleLevel { Off, Light, Heavy }
public enum RingColor { Album, White, MyColour }
public enum LyricsBackground { Black, AlbumArt, BlurredArt, Space, Photo }

public sealed class Settings
{
    const int Latest = 2;
    /// <summary>Which version of Afterglow saved this: 0 before 1.2.</summary>
    public int Version { get; set; }

    [Look] public bool Glow { get; set; } = true;
    [Look] public double Thickness { get; set; } = 3;      // 1..10
    [Look] public double Spread { get; set; } = 90;        // 20..220
    [Look] public double Intensity { get; set; } = 1;      // 0.2..1.5
    [JsonConverter(typeof(JsonStringEnumConverter))]
    [Look] public GlowMode Mode { get; set; } = GlowMode.Liquid;
    [Look] public bool TwoColors { get; set; } = true;
    /// <summary>Share of the first colour.</summary>
    [Look] public double Balance { get; set; } = 0.6;      // 0.1..0.9
    [Look] public bool CustomColors { get; set; }
    [Look] public string Color1 { get; set; } = "#8B7BFF";
    [Look] public string Color2 { get; set; } = "#38D6E8";
    /// <summary>What each display shows, by Display.Key. Use the Screens class.</summary>
    public Dictionary<string, ScreenRole> Screens { get; set; } = [];
    /// <summary>The controls on one display, the lyrics on the other. Use the Screens class.</summary>
    public bool TwoScreens { get; set; }
    public string? ControlDisplay { get; set; }
    public string? StageDisplay { get; set; }
    /// <summary>Middle of the lyrics as a share of the screen, or null for where the style puts them.</summary>
    [Look] public double? LyricsX { get; set; }          // 0.1..0.9
    [Look] public double? LyricsY { get; set; }
    public Dj.DjSettings Dj { get; set; } = new();
    /// <summary>Looks the user has saved, by name.</summary>
    public List<Preset> Presets { get; set; } = [];
    /// <summary>The single choice of versions before 1.2.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Monitor { get; set; }
    /// <summary>Seconds the cover page shows before the lyrics.</summary>
    public double CoverSeconds { get; set; } = 2;   // 1..10
    [JsonConverter(typeof(JsonStringEnumConverter))]
    [Look] public LyricsStyle Style { get; set; } = LyricsStyle.Focus;
    /// <summary>Picks a different style for each song.</summary>
    public bool Shuffle { get; set; }
    [JsonConverter(typeof(JsonStringEnumConverter))]
    [Look] public LyricsBackground Background { get; set; } = LyricsBackground.AlbumArt;
    [Look, JsonConverter(typeof(JsonStringEnumConverter))] public SpaceBody Space { get; set; } = SpaceBody.Earth;
    [Look, JsonConverter(typeof(JsonStringEnumConverter))] public SpaceAngle SpaceView { get; set; } = SpaceAngle.Horizon;
    [Look, JsonConverter(typeof(JsonStringEnumConverter))] public SpaceMotion SpaceMotion { get; set; } = SpaceMotion.SlowSpin;
    [Look, JsonConverter(typeof(JsonStringEnumConverter))] public SpaceFilter SpaceFilter { get; set; } = SpaceFilter.Natural;
    [Look] public double FilterStrength { get; set; } = 1;       // 0..1
    [Look] public double SpaceBrightness { get; set; } = 1;      // 0.4..1.6
    [Look] public double SpaceBlur { get; set; }                 // 0..1
    [Look, JsonConverter(typeof(JsonStringEnumConverter))] public SpaceShuffle SpaceShuffle { get; set; }
    /// <summary>The space background is chosen for each song by SpaceMatch.</summary>
    [Look] public bool SpaceMatch { get; set; }
    /// <summary>What was chosen for this song, and why.</summary>
    [JsonIgnore] public string? MatchNote { get; set; }
    /// <summary>The planet that the camera has flown to in the solar system.</summary>
    [Look] public SpaceBody? SpaceFocus { get; set; }
    /// <summary>The user's own photos, copied into the app's folder, and the one that is shown.</summary>
    public List<string> Photos { get; set; } = [];
    [Look] public string? Photo { get; set; }
    /// <summary>For Beat Flash: whether it flashes at all, and how much, 0..1.</summary>
    [Look] public bool FlashOn { get; set; } = true;
    [Look] public double FlashStrength { get; set; } = 0.6;
    [Look, JsonConverter(typeof(JsonStringEnumConverter))] public ClockPlace Clock { get; set; }
    /// <summary>The songs around a small moon in the corner.</summary>
    [Look] public bool Orbit { get; set; }
    /// <summary>The user's own Client ID from Spotify's dashboard. Not a secret; the key itself is kept elsewhere, encrypted.</summary>
    public string SpotifyClientId { get; set; } = "";
    /// <summary>The round visualizer. Its disc is a planet, or the album cover when null.</summary>
    [Look] public bool Ring { get; set; }
    [Look] public SpaceBody? RingDisc { get; set; } = SpaceBody.Moon;
    [Look] public double RingSize { get; set; } = 1;       // 0.5..2
    [Look] public double? RingX { get; set; }              // shares of the screen; null is the place that fits the lyrics style
    [Look] public double? RingY { get; set; }
    [Look] public int RingBars { get; set; } = 120;        // 40..240, even
    [Look] public double RingLength { get; set; } = 1;     // 0.3..2
    [Look] public double RingGlow { get; set; } = 0.8;     // 0..1.5
    [Look] public bool RingSpin { get; set; } = true;
    [Look, JsonConverter(typeof(JsonStringEnumConverter))] public RingColor RingColor { get; set; }
    [Look] public string RingOwn { get; set; } = "#8CB4FF";
    /// <summary>Specks of light over the picture behind the lyrics.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    [Look] public ParticleLevel Particles { get; set; } = ParticleLevel.Light;
    /// <summary>Name of a font in TextFace.All.</summary>
    [Look] public string Font { get; set; } = "Rounded";
    /// <summary>Size of the lyrics, 1 is normal.</summary>
    [Look] public double TextSize { get; set; } = 1;       // 0.6..1.4
    /// <summary>Shows the lyrics over the normal desktop.</summary>
    public bool Desktop { get; set; }
    public double DesktopOpacity { get; set; } = 1;      // 0.2..1
    public double DesktopSize { get; set; } = 1;         // 0.5..1.8
    /// <summary>Where the free space goes: 0 is left or top, 1 is right or bottom.</summary>
    public double DesktopAcross { get; set; } = 0.5;
    public double DesktopDown { get; set; } = 0.88;
    /// <summary>Display.Key, or null for the main display.</summary>
    public string? DesktopDisplay { get; set; }
    /// <summary>The lyrics screen as a wallpaper behind the desktop icons, on the main display or on all.</summary>
    public bool Wallpaper { get; set; }
    public bool WallpaperEverywhere { get; set; }
    /// <summary>Also keeps the screen on when the full-screen view is closed.</summary>
    public bool KeepAwake { get; set; }
    [JsonConverter(typeof(JsonStringEnumConverter))]
    [Look] public EmojiLevel Emojis { get; set; } = EmojiLevel.Maximum;
    [JsonConverter(typeof(JsonStringEnumConverter))]
    [Look] public IconStyle Icons { get; set; } = IconStyle.Mixed;
    /// <summary>Per-song lyric delay in seconds.</summary>
    public Dictionary<string, double> Offsets { get; set; } = [];

    static readonly string File_ = Path.Combine(Log.DataFolder, "settings.json");
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    DispatcherTimer? _save;

    [JsonIgnore] public bool InMemoryOnly { get; set; }
    public event Action? Changed;
    /// <summary>A display was just set to show something that fills it.</summary>
    public event Action? ScreenChosen;
    internal void Chosen() => ScreenChosen?.Invoke();

    [JsonIgnore]
    public ColorPair CustomPair => new(ParseColor(Color1) ?? ColorPair.Default.A, ParseColor(Color2) ?? ColorPair.Default.B);

    public static Color? ParseColor(string? text)
    {
        try { return text is not null && ColorConverter.ConvertFromString(text.Trim()) is Color c ? Color.FromRgb(c.R, c.G, c.B) : null; }
        catch (FormatException) { return null; }
    }

    public static Settings Load()
    {
        try
        {
            if (File.Exists(File_) && JsonSerializer.Deserialize<Settings>(File.ReadAllText(File_)) is { } s)
            {
                s.Clamp();
                s.Upgrade();
                return s;
            }
        }
        catch (Exception ex) { Log.Write("Settings", ex); }
        return new Settings();
    }

    /// <summary>Brings values from a file or a saved look back into range.</summary>
    internal void Clamp()
    {
        (Dj ??= new()).Clamp();
        Thickness = Math.Clamp(Thickness, 1, 10);
        Spread = Math.Clamp(Spread, 20, 220);
        Intensity = Math.Clamp(Intensity, 0.2, 1.5);
        Balance = Math.Clamp(Balance, 0.1, 0.9);
        CoverSeconds = Math.Clamp(CoverSeconds, 1, 10);
        TextSize = Math.Clamp(TextSize, 0.6, 1.4);
        DesktopOpacity = Math.Clamp(DesktopOpacity, 0.2, 1);
        DesktopSize = Math.Clamp(DesktopSize, 0.5, 1.8);
        DesktopAcross = Math.Clamp(DesktopAcross, 0, 1);
        DesktopDown = Math.Clamp(DesktopDown, 0, 1);
        FilterStrength = Math.Clamp(FilterStrength, 0, 1);
        SpaceBrightness = Math.Clamp(SpaceBrightness, 0.4, 1.6);
        SpaceBlur = Math.Clamp(SpaceBlur, 0, 1);
        Photos ??= [];
        FlashStrength = Math.Clamp(FlashStrength, 0, 1);
        SpotifyClientId ??= "";
        if (RingDisc is { } disc && !disc.IsPlanet()) RingDisc = SpaceBody.Moon;
        RingSize = Math.Clamp(RingSize, 0.5, 2);
        RingBars = Math.Clamp(RingBars, 40, 240) / 2 * 2;
        RingLength = Math.Clamp(RingLength, 0.3, 2);
        RingGlow = Math.Clamp(RingGlow, 0, 1.5);
        (RingX, RingY) = (Place(RingX), Place(RingY));
        if (ParseColor(RingOwn) is null) RingOwn = "#8CB4FF";
        LyricsX = Place(LyricsX);
        LyricsY = Place(LyricsY);
        Offsets ??= [];
        Screens ??= [];
        Presets ??= [];
        static double? Place(double? v) => v is { } x ? Math.Clamp(x, 0.1, 0.9) : null;
    }

    internal void Upgrade()
    {
        if (Version >= Latest) return;
        Services.Screens.Migrate(this);
        // Chase was the default before Liquid existed.
        if (Mode == GlowMode.Chase) Mode = GlowMode.Liquid;
        Version = Latest;
    }

    /// <summary>Announces a change now and writes it to disk shortly after.</summary>
    public void Update()
    {
        Changed?.Invoke();
        if (InMemoryOnly) return;
        _save ??= new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background, (_, _) => SaveNow(), Dispatcher.CurrentDispatcher);
        _save.Stop();
        _save.Start();
    }

    public void SaveNow()
    {
        _save?.Stop();
        if (InMemoryOnly) return;
        try
        {
            Version = Latest;
            Directory.CreateDirectory(Log.DataFolder);
            // Write beside, then swap, so a crash can't leave half a file.
            File.WriteAllText(File_ + ".tmp", JsonSerializer.Serialize(this, Json));
            File.Move(File_ + ".tmp", File_, true);
        }
        catch (Exception ex) { Log.Write("Settings", ex); }
    }

    /// <summary>Any style but the one before.</summary>
    internal static LyricsStyle Another(LyricsStyle now, Random random)
    {
        int count = Enum.GetValues<LyricsStyle>().Length;
        return (LyricsStyle)(((int)now + 1 + random.Next(count - 1)) % count);
    }

    public double OffsetFor(Track? t) => t is null ? 0 : Offsets.GetValueOrDefault(t.Key);

    public void SetOffset(Track? t, double seconds)
    {
        if (t is null) return;
        seconds = Math.Round(Math.Clamp(seconds, -15, 15), 1);
        if (seconds == 0) Offsets.Remove(t.Key); else Offsets[t.Key] = seconds;
        Update();
    }
}

/// <summary>"Start with Windows", through the current user's Run key (no admin rights), or Windows' own switch for Store apps.</summary>
public static class AutoStart
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "Afterglow";
    static string Command => $"\"{Environment.ProcessPath}\" --tray";

    public static bool Enabled
    {
        get => StoreApp.Installed ? StoreApp.StartsWithWindows : Read() is not null;
        set
        {
            if (StoreApp.Installed) StoreApp.StartsWithWindows = value;
            else lock (_gate) Write(value ? Command : null);
        }
    }

    static readonly object _gate = new();
    /// <summary>What Windows starts now, or null. The checks put something else in its place.</summary>
    internal static Func<string?> Read = () => { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue(Name) as string; };
    internal static Action<string?> Write = command =>
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        if (command is not null) k.SetValue(Name, command); else k.DeleteValue(Name, false);
    };

    /// <summary>Follows the .exe if it was moved since the option was switched on. Security software can hold this up for half a minute, so nothing waits for it.</summary>
    public static Task Repair() => StoreApp.Installed ? Task.CompletedTask : Task.Run(() =>
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        try { lock (_gate) if (Read() is { } now && now != Command) Write(Command); }
        catch (Exception ex) { Log.Write($"Start with Windows could not be updated, after {clock.Elapsed.TotalSeconds:0.0} s: {ex.GetType().Name}"); }
    });

    /// <summary>The user's choice, without holding up the window. Windows' own switch for Store apps answers at once.</summary>
    public static Task SetAsync(bool on)
    {
        if (!StoreApp.Installed) return Task.Run(() => Enabled = on);
        Enabled = on;
        return Task.CompletedTask;
    }
}
