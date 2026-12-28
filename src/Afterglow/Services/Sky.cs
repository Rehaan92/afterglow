using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Afterglow.Services;

public enum SpaceBody { Sun, Mercury, Venus, Earth, Moon, Mars, Jupiter, Saturn, Uranus, Neptune, Pluto, SolarSystem, MilkyWay, Nebula, Stars, ShootingStars }
public enum SpaceAngle { Horizon, FullPlanet, CloseUp, NightSide }
public enum SpaceMotion { Still, SlowSpin, SlowDrift, BeatPulse }
public enum SpaceFilter { Natural, BlackAndWhite, AlbumColours, Neon, Warm, Cold, Vintage }
public enum SpaceShuffle { Off, EverySong, EveryFewMinutes }

/// <summary>The planets and pictures that are part of the app.</summary>
public static class Sky
{
    /// <param name="Glow">Colour of the air, or of the light at the edge.</param>
    /// <param name="Air">How far that glow reaches, 1 for the Earth.</param>
    /// <param name="Size">In the solar system view.</param>
    /// <param name="Orbit">Distance from the Sun in the solar system view.</param>
    internal sealed record Body(string Map, Color Glow, double Air, double Size, double Orbit);

    static Color Rgb(byte r, byte g, byte b) => Color.FromRgb(r, g, b);
    internal static readonly IReadOnlyDictionary<SpaceBody, Body> Bodies = new Dictionary<SpaceBody, Body>
    {
        [SpaceBody.Sun] = new("sun", Rgb(255, 150, 50), 4, 3.1, 0),
        [SpaceBody.Mercury] = new("mercury", Rgb(214, 204, 194), 0.45, 0.42, 5.2),
        [SpaceBody.Venus] = new("venus", Rgb(255, 214, 140), 1.1, 0.66, 6.9),
        [SpaceBody.Earth] = new("earth", Rgb(96, 168, 255), 1, 0.7, 8.8),
        [SpaceBody.Moon] = new("moon", Rgb(206, 218, 255), 0.5, 0.2, 0),
        [SpaceBody.Mars] = new("mars", Rgb(255, 150, 104), 0.7, 0.54, 10.8),
        [SpaceBody.Jupiter] = new("jupiter", Rgb(255, 206, 164), 0.9, 1.7, 14.2),
        [SpaceBody.Saturn] = new("saturn", Rgb(250, 222, 170), 0.9, 1.35, 18.4),
        [SpaceBody.Uranus] = new("uranus", Rgb(160, 238, 246), 1, 1.0, 22),
        [SpaceBody.Neptune] = new("neptune", Rgb(92, 142, 255), 1, 0.98, 25.2),
        [SpaceBody.Pluto] = new("pluto", Rgb(236, 206, 188), 0.6, 0.32, 27.8),
    };

    public static bool IsPlanet(this SpaceBody b) => Bodies.ContainsKey(b);

    public static string Name(this Enum value)
    {
        string s = value.ToString();
        return value switch
        {
            SpaceBody.SolarSystem => "Solar System", SpaceBody.MilkyWay => "Milky Way", SpaceBody.Stars => "Starry sky",
            SpaceFilter.BlackAndWhite => "Black and white",
            // "CloseUp" is written with a hyphen; everything else is words.
            SpaceAngle.CloseUp => "Close-up",
            _ => s[0] + string.Concat(s.Skip(1).Select(c => char.IsUpper(c) ? " " + char.ToLowerInvariant(c) : c.ToString())),
        };
    }

    static readonly Dictionary<(string, int), WeakReference<BitmapSource>> Loaded = [];

    static readonly object Opening = new();

    /// <summary>One at a time, because WPF loses count when several threads open the same file at once.</summary>
    internal static Stream Open(string file)
    {
        lock (Opening) return Application.GetResourceStream(new Uri($"pack://application:,,,/Afterglow;component/Assets/sky/{file}")).Stream;
    }

    public static string Credits { get { using var r = new StreamReader(Open("credits.txt")); return r.ReadToEnd(); } }

    /// <summary>A map or picture of the app, not wider than needed. Read elsewhere, because the large ones take a moment.</summary>
    /// <param name="name">Without the extension, or the full path of a photo.</param>
    public static Task<BitmapSource> Load(string name, int width)
    {
        lock (Loaded)
        {
            if (Loaded.TryGetValue((name, width), out var w) && w.TryGetTarget(out var there)) return Task.FromResult(there);
            // Two screens ask for the same picture at the same moment.
            if (Loading.TryGetValue((name, width), out var coming)) return coming;
            var key = (name, width);
            var task = Loading[key] = Fetch(name, width);
            task.ContinueWith(_ => { lock (Loaded) Loading.Remove(key); }, TaskScheduler.Default);
            return task;
        }
    }

    static readonly Dictionary<(string, int), Task<BitmapSource>> Loading = [];

    static Task<BitmapSource> Fetch(string name, int width)
    {
        return Task.Run(() =>
        {
            bool photo = Path.IsPathRooted(name);
            BitmapSource b;
            using (var stream = photo ? File.OpenRead(name) : Open(name == "ring" ? "ring.png" : name + ".jpg"))
            {
                // A photo that is smaller than asked for is not blown up.
                if (photo)
                {
                    var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.IgnoreColorProfile | BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
                    width = Math.Min(width, frame.PixelWidth);
                    b = Read(name, stream, width, Turn(frame));
                }
                else b = Read(name, stream, name == "ring" ? 0 : width, Rotation.Rotate0);
            }
            lock (Loaded)
            {
                foreach (var gone in Loaded.Where(l => !l.Value.TryGetTarget(out _)).Select(l => l.Key).ToList()) Loaded.Remove(gone);
                Loaded[(name, width)] = new(b);
            }
            return b;
        });
    }

    static BitmapSource Read(string name, Stream stream, int width, Rotation turn)
    {
        stream.Position = 0;
        var b = new BitmapImage();
        b.BeginInit();
        (b.CacheOption, b.CreateOptions, b.StreamSource, b.Rotation) = (BitmapCacheOption.OnLoad, BitmapCreateOptions.IgnoreColorProfile, stream, turn);
        if (width > 0) b.DecodePixelWidth = width;
        b.EndInit();
        b.Freeze();
        return b;
    }

    /// <summary>Phones save photos lying on their side, with a note on how to turn them.</summary>
    static Rotation Turn(BitmapFrame f)
    {
        try
        {
            return f.Metadata is BitmapMetadata m && m.GetQuery("System.Photo.Orientation") is ushort o ? o switch { 3 => Rotation.Rotate180, 6 => Rotation.Rotate90, 8 => Rotation.Rotate270, _ => Rotation.Rotate0 } : Rotation.Rotate0;
        }
        catch (Exception e) when (e is NotSupportedException or InvalidOperationException or ArgumentException) { return Rotation.Rotate0; }
    }

    // ---- the user's own photos ----

    static string PhotoFolder => Path.Combine(Log.DataFolder, "photos");

    /// <summary>Copies a photo into the app's folder, so that it stays when the original is moved. Returns null if it is not a picture.</summary>
    public static string? AddPhoto(string file)
    {
        try
        {
            using (var s = File.OpenRead(file)) _ = BitmapDecoder.Create(s, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0].PixelWidth;
            Directory.CreateDirectory(PhotoFolder);
            string to = Path.Combine(PhotoFolder, Guid.NewGuid().ToString("N")[..12] + Path.GetExtension(file).ToLowerInvariant());
            File.Copy(file, to);
            return to;
        }
        catch (Exception ex) { Log.Write("Photo", ex); return null; }
    }

    /// <summary>Deletes the app's copy, never the original.</summary>
    public static void DropPhoto(string photo)
    {
        try { if (Path.GetDirectoryName(Path.GetFullPath(photo)) == Path.GetFullPath(PhotoFolder)) File.Delete(photo); }
        catch (Exception ex) { Log.Write("Photo", ex); }
    }

    /// <summary>Another planet than the one before.</summary>
    internal static SpaceBody Another(SpaceBody now, Random random)
    {
        var all = Bodies.Keys.Where(b => b != now).ToList();
        return all[random.Next(all.Count)];
    }
}
