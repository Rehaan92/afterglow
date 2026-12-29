using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;
using Afterglow.Core;
using Afterglow.Services;

namespace Afterglow.Dj;

[Flags] public enum Vibe { None = 0, Chill = 1, Party = 2, Hype = 4, Sad = 8, LateNight = 16 }
/// <summary>Where the beginning of a key part comes from. A later one is worth more.</summary>
public enum KeyFrom { None, Guess, Lyrics, Hand }

/// <summary>What the DJ knows about a song on Spotify. Everything but the link is learned while the song plays.</summary>
public sealed class SpotifyCard
{
    /// <summary>From the link. Null for a song that only came along in the user's own queue.</summary>
    public string? Id { get; set; }
    public string Title { get; set; } = "";
    public string Artist { get; set; } = "";
    public double Duration { get; set; }
    public double KeyStart { get; set; }
    public KeyFrom KeyFrom { get; set; }
    /// <summary>1 to 5 stars; 0 is not rated.</summary>
    public int Rating { get; set; }
    public Vibe Vibes { get; set; }
    /// <summary>1 to 5; 0 is not set.</summary>
    public int Energy { get; set; }
    public int Plays { get; set; }
    public int Skips { get; set; }
    public DateTime? Last { get; set; }

    [JsonIgnore] public bool Known => Title.Length > 0;
    [JsonIgnore] public string Key => $"{Artist}|{Title}".Trim().ToLowerInvariant();
    /// <summary>The user has said something about it.</summary>
    [JsonIgnore] public bool Told => Rating > 0 || Vibes != Vibe.None || Energy > 0;
    [JsonIgnore] public string Uri => "spotify:track:" + Id;
    [JsonIgnore] internal string File => Id ?? "q" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Key)))[..20];

    /// <summary>Whether both have an artist in common.</summary>
    public bool SameArtist(SpotifyCard other) => Names.Overlaps(other.Names);
    [JsonIgnore] HashSet<string> Names => [.. Regex.Split(SpotifyDj.Plain(Artist), @"\s*(?:,|;|&|\bfeat\.?|\bft\.?|\bx\b)\s*").Where(n => n.Length > 0)];

    internal void Clamp()
    {
        (Title, Artist) = (Title ?? "", Artist ?? "");
        (Rating, Energy, Plays, Skips) = (Math.Clamp(Rating, 0, 5), Math.Clamp(Energy, 0, 5), Math.Max(0, Plays), Math.Max(0, Skips));
        Vibes &= Vibe.Chill | Vibe.Party | Vibe.Hype | Vibe.Sad | Vibe.LateNight;
        if (!double.IsFinite(Duration) || Duration < 0) Duration = 0;
        if (!Enum.IsDefined(KeyFrom) || !double.IsFinite(KeyStart) || KeyStart < 0) (KeyStart, KeyFrom) = (0, KeyFrom.None);
    }
}

public sealed class SpotifySet
{
    public string Name { get; set; } = "";
    /// <summary>The ids of its songs, each once.</summary>
    public List<string> Songs { get; set; } = [];
}

/// <param name="Ids">Each song once.</param>
/// <param name="Lists">Links to a playlist or an album, which don't say which songs are in it.</param>
public sealed record PastedLinks(IReadOnlyList<string> Ids, int Repeated, int Lists);

/// <summary>The songs and sets of the Spotify DJ. They are kept in the app's own folder on this PC and go nowhere else.</summary>
public sealed partial class SongBook
{
    const int CoverSide = 300, Most = 3000;
    readonly string? _folder;
    readonly List<SpotifyCard> _songs = [];
    readonly Dictionary<string, BitmapSource?> _covers = [];
    Task _writing = Task.CompletedTask;
    internal Task Saved => _writing;
    public List<SpotifySet> Sets { get; } = [];
    public IReadOnlyList<SpotifyCard> Songs => _songs;
    public event Action? Changed;

    sealed class Kept { public List<SpotifyCard> Songs { get; set; } = []; public List<SpotifySet> Sets { get; set; } = []; }

    /// <param name="folder">Null keeps everything in memory only.</param>
    public SongBook(string? folder)
    {
        _folder = folder;
        if (folder is null || !File.Exists(ListFile)) return;
        try
        {
            var kept = JsonSerializer.Deserialize<Kept>(File.ReadAllText(ListFile)) ?? new();
            foreach (var c in kept.Songs ?? [])
            {
                if (c is null) continue;
                c.Clamp();
                if (c.Id is null ? !c.Known : !IsId(c.Id)) continue;
                if (c.Id is null ? OfTrack(c.Key) is null : OfId(c.Id) is null) _songs.Add(c);
            }
            foreach (var s in kept.Sets ?? [])
                if (Clean(s?.Name) is { Length: > 0 } name && Set(name) is null) Sets.Add(new() { Name = name, Songs = [.. (s!.Songs ?? []).Where(id => OfId(id) is not null).Distinct()] });
        }
        catch (Exception ex)
        {
            Log.Write("Spotify sets", ex);
            // A file that can't be read is put aside instead of being written over.
            try { File.Copy(ListFile, ListFile + ".unreadable", true); } catch (Exception e) { Log.Write("Spotify sets", e); }
        }
    }

    string ListFile => Path.Combine(_folder!, "spotify-sets.json");
    string CoverFile(SpotifyCard c) => Path.Combine(_folder!, "covers", c.File + ".jpg");
    static string Clean(string? name) => (name ?? "").Trim() is var n && n.Length > 40 ? n[..40].Trim() : n;
    static bool IsId(string id) => id.Length == 22 && id.All(char.IsAsciiLetterOrDigit);

    // ---- links ----

    [GeneratedRegex(@"(?:open\.spotify\.com/(?:intl-[A-Za-z-]+/)?|spotify:)(track|playlist|album|artist)[/:]([A-Za-z0-9]{22})(?![A-Za-z0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Link();

    /// <summary>Finds the song links in any text, such as what Spotify puts on the clipboard.</summary>
    public static PastedLinks Read(string? text)
    {
        var ids = new List<string>(); var had = new HashSet<string>();
        int repeated = 0, lists = 0;
        foreach (Match m in Link().Matches(text ?? ""))
            if (!m.Groups[1].Value.Equals("track", StringComparison.OrdinalIgnoreCase)) lists++;
            else if (had.Add(m.Groups[2].Value)) ids.Add(m.Groups[2].Value);
            else repeated++;
        return new(ids, repeated, lists);
    }

    // ---- songs and sets ----

    public SpotifyCard? OfId(string id) => _songs.Find(s => s.Id == id);
    /// <summary>The song with this artist and title, preferably one that has a link.</summary>
    public SpotifyCard? OfTrack(string key) => _songs.Where(s => s.Known && s.Key == key).MinBy(s => s.Id is null);
    public SpotifySet? Set(string? name) => Sets.Find(s => s.Name.Equals(Clean(name), StringComparison.OrdinalIgnoreCase));
    public IReadOnlyList<SpotifyCard> In(SpotifySet? set) => set is null ? [] : [.. set.Songs.Select(OfId).OfType<SpotifyCard>()];

    /// <summary>Makes the set if it isn't there yet.</summary>
    public SpotifySet Make(string name)
    {
        name = Clean(name) is { Length: > 0 } n ? n : "My set";
        if (Set(name) is { } there) return there;
        var made = new SpotifySet { Name = name };
        Sets.Add(made);
        Save();
        return made;
    }

    /// <returns>How many songs are new in the set.</returns>
    public int Add(SpotifySet set, IEnumerable<string> ids)
    {
        int n = 0;
        foreach (string id in ids)
        {
            if (!IsId(id) || set.Songs.Contains(id)) continue;
            if (OfId(id) is null) _songs.Add(new() { Id = id });
            set.Songs.Add(id);
            n++;
        }
        if (n > 0) Save();
        return n;
    }

    public void Remove(SpotifySet set, SpotifyCard song) { if (song.Id is { } id && set.Songs.Remove(id)) Save(); }
    public void Delete(SpotifySet set) { if (Sets.Remove(set)) Save(); }
    public bool Rename(SpotifySet set, string name)
    {
        name = Clean(name);
        if (name.Length == 0 || Set(name) is { } other && other != set) return false;
        set.Name = name;
        Save();
        return true;
    }

    /// <summary>A song that came along in the user's own queue.</summary>
    public SpotifyCard Meet(Track track, double duration)
    {
        if (OfTrack(track.Key) is { } there) return there;
        var made = new SpotifyCard { Title = track.Title, Artist = track.Artist, Duration = duration };
        _songs.Add(made);
        // Only songs that nobody has said anything about are ever forgotten.
        foreach (var old in _songs.Where(s => s.Id is null && !s.Told && s != made).OrderBy(s => s.Last).Take(_songs.Count - Most).ToList()) Drop(old);
        Save();
        return made;
    }

    /// <summary>The song of a link plays for the first time, so now it has a name.</summary>
    public void Learn(SpotifyCard song, Track track, double duration)
    {
        if (song.Key == track.Key && Math.Abs(song.Duration - duration) < 0.5) return;
        bool named = song.Key != track.Key;
        if (named && song.Known) (song.KeyFrom, song.KeyStart) = (KeyFrom.None, 0);        // the link leads to another recording now
        (song.Title, song.Artist) = (track.Title, track.Artist);
        if (duration > 0) song.Duration = duration;
        // What the user said about the same song in the queue belongs to it too.
        if (named && song.Id is not null && _songs.Find(s => s.Id is null && s.Key == song.Key) is { } same)
        {
            if (!song.Told) (song.Rating, song.Vibes, song.Energy) = (same.Rating, same.Vibes, same.Energy);
            if (same.KeyFrom > song.KeyFrom) (song.KeyFrom, song.KeyStart) = (same.KeyFrom, same.KeyStart);
            (song.Plays, song.Skips) = (song.Plays + same.Plays, song.Skips + same.Skips);
            Drop(same);
        }
        Save();
    }

    void Drop(SpotifyCard song)
    {
        _songs.Remove(song);
        _covers.Remove(song.File);
        if (_folder is not null && CoverFile(song) is var file) Write(() => { if (File.Exists(file)) File.Delete(file); });
    }

    // ---- covers ----

    public BitmapSource? CoverOf(SpotifyCard song)
    {
        if (_covers.TryGetValue(song.File, out var there)) return there;
        BitmapImage? made = null;
        if (_folder is not null && File.Exists(CoverFile(song)))
            try
            {
                made = new BitmapImage();
                made.BeginInit();
                (made.CacheOption, made.StreamSource) = (BitmapCacheOption.OnLoad, new MemoryStream(File.ReadAllBytes(CoverFile(song))));
                made.EndInit();
                made.Freeze();
            }
            catch (Exception ex) { Log.Write("Spotify cover", ex); made = null; }
        return _covers[song.File] = made;
    }

    public void Paint(SpotifyCard song, BitmapSource art)
    {
        try
        {
            double k = Math.Min(1, (double)CoverSide / Math.Min(art.PixelWidth, art.PixelHeight));
            var small = new WriteableBitmap(new FormatConvertedBitmap(new TransformedBitmap(art, new System.Windows.Media.ScaleTransform(k, k)), System.Windows.Media.PixelFormats.Bgr32, null, 0));
            small.Freeze();
            _covers[song.File] = small;
            if (_folder is not null)
            {
                string file = CoverFile(song);
                Write(() =>
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                    var jpeg = new JpegBitmapEncoder { QualityLevel = 88 };
                    jpeg.Frames.Add(BitmapFrame.Create(small));
                    using var f = File.Create(file);
                    jpeg.Save(f);
                });
            }
            Changed?.Invoke();
        }
        catch (Exception ex) { Log.Write("Spotify cover", ex); }
    }

    // ---- files ----

    /// <summary>One after the other on another thread, so that an older list never replaces a newer one.</summary>
    void Write(Action what) => _writing = _writing.ContinueWith(_ => { try { what(); } catch (Exception ex) { Log.Write("Spotify sets", ex); } }, TaskScheduler.Default);

    public void Save()
    {
        if (_folder is not null)
        {
            string text = JsonSerializer.Serialize(new Kept { Songs = _songs, Sets = Sets });
            Write(() => { Directory.CreateDirectory(_folder); File.WriteAllText(ListFile + ".new", text); File.Move(ListFile + ".new", ListFile, true); });
        }
        Changed?.Invoke();
    }
}
