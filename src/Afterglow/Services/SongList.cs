using System.IO;
using System.Text.Json;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Afterglow.Core;

namespace Afterglow.Services;

/// <param name="Id">Stays the same while the song is in the list, also when it is in there twice.</param>
/// <param name="Uri">Known for the songs to come, which are in Spotify's queue.</param>
public sealed record SongItem(string Id, string Title, string Artist, BitmapSource? Cover, string? Uri = null);

/// <summary>The songs that have played, kept in the app's own folder on this PC.</summary>
public sealed class SongHistory
{
    const int Most = 40, CoverSide = 112;
    public sealed class Entry { public string Title { get; set; } = ""; public string Artist { get; set; } = ""; public string? Cover { get; set; } public DateTime Played { get; set; } }

    readonly string? _folder;
    readonly List<Entry> _songs = [];
    readonly Dictionary<string, BitmapSource> _covers = [];
    /// <summary>Files are written on another thread, one after the other, so that an older list never replaces a newer one.</summary>
    Task _writing = Task.CompletedTask;
    /// <summary>Done when everything is on disk.</summary>
    internal Task Saved => _writing;
    public event Action? Changed;

    void Write(Action what) => _writing = _writing.ContinueWith(_ =>
    {
        try { what(); } catch (Exception ex) { Log.Write("Song history", ex); }
    }, TaskScheduler.Default);

    /// <param name="folder">Null keeps everything in memory only.</param>
    public SongHistory(string? folder)
    {
        _folder = folder;
        try
        {
            if (folder is not null && File.Exists(ListFile))
                _songs = (JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(ListFile)) ?? []).Where(e => e?.Title is { Length: > 0 }).Take(Most).ToList();
        }
        catch (Exception ex) { Log.Write("Song history", ex); }
    }

    string ListFile => Path.Combine(_folder!, "songs.json");
    /// <summary>Takes back a song that was shown but never came.</summary>
    internal void Restore(IReadOnlyList<Entry> songs)
    {
        _songs.Clear();
        _songs.AddRange(songs);
        Save();
        Changed?.Invoke();
    }

    static string Key(string title, string artist) => $"{artist}|{title}".Trim().ToLowerInvariant();

    /// <summary>Newest first; the first one is the song that plays now.</summary>
    public IReadOnlyList<Entry> Songs => _songs;

    public void Played(Track track)
    {
        if (track.Title.Trim().Length == 0) return;
        if (_songs.Count > 0 && Key(_songs[0].Title, _songs[0].Artist) == track.Key) return;
        // A song that comes again moves to the front.
        var e = _songs.Find(s => Key(s.Title, s.Artist) == track.Key) ?? new Entry { Title = track.Title, Artist = track.Artist };
        _songs.Remove(e);
        e.Played = DateTime.Now;
        _songs.Insert(0, e);
        foreach (var old in _songs.Skip(Most).ToList()) { _songs.Remove(old); Drop(old); }
        Save();
        Changed?.Invoke();
    }

    /// <summary>Keeps a small copy of the cover for the song that plays now.</summary>
    public void Painted(Track track, BitmapSource art)
    {
        if (_songs.Count == 0 || Key(_songs[0].Title, _songs[0].Artist) != track.Key) return;
        var e = _songs[0];
        try
        {
            double k = (double)CoverSide / Math.Min(art.PixelWidth, art.PixelHeight);
            var small = new WriteableBitmap(new FormatConvertedBitmap(new TransformedBitmap(art, new System.Windows.Media.ScaleTransform(k, k)), System.Windows.Media.PixelFormats.Bgr32, null, 0));
            small.Freeze();
            _covers[track.Key] = small;
            if (_folder is not null)
            {
                e.Cover ??= Guid.NewGuid().ToString("N")[..12] + ".jpg";
                string file = Path.Combine(_folder, "covers", e.Cover);
                Write(() =>
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                    var jpeg = new JpegBitmapEncoder { QualityLevel = 88 };
                    jpeg.Frames.Add(BitmapFrame.Create(small));
                    using var f = File.Create(file);
                    jpeg.Save(f);
                });
                Save();
            }
            Changed?.Invoke();
        }
        catch (Exception ex) { Log.Write("Song history", ex); }
    }

    public BitmapSource? CoverOf(Entry e)
    {
        string key = Key(e.Title, e.Artist);
        if (_covers.TryGetValue(key, out var there)) return there;
        // The name comes from a file, so only its last part counts.
        if (_folder is null || e.Cover is null || Path.Combine(_folder, "covers", Path.GetFileName(e.Cover)) is var file && !File.Exists(file)) return null;
        try
        {
            var b = new BitmapImage();
            b.BeginInit();
            (b.CacheOption, b.StreamSource) = (BitmapCacheOption.OnLoad, new MemoryStream(File.ReadAllBytes(Path.Combine(_folder, "covers", Path.GetFileName(e.Cover)))));
            b.EndInit();
            b.Freeze();
            return _covers[key] = b;
        }
        catch (Exception ex) { Log.Write("Song history", ex); return null; }
    }

    /// <summary>Forgets all but the song that plays now.</summary>
    public void Clear()
    {
        foreach (var e in _songs.Skip(1).ToList()) { _songs.Remove(e); Drop(e); }
        Save();
        Changed?.Invoke();
    }

    void Drop(Entry e)
    {
        _covers.Remove(Key(e.Title, e.Artist));
        if (_folder is null || e.Cover is null) return;
        string file = Path.Combine(_folder, "covers", Path.GetFileName(e.Cover));
        Write(() => { if (File.Exists(file)) File.Delete(file); });
    }

    void Save()
    {
        if (_folder is null) return;
        string text = JsonSerializer.Serialize(_songs);
        Write(() => { Directory.CreateDirectory(_folder); File.WriteAllText(ListFile + ".new", text); File.Move(ListFile + ".new", ListFile, true); });
    }
}

/// <summary>What the orbit of songs shows: the songs that have played, the one that plays, and with Spotify the ones to come.</summary>
public sealed class SongList
{
    /// <summary>The queue is asked for this often while it shows; a song change asks too.</summary>
    static readonly TimeSpan Every = TimeSpan.FromSeconds(40);

    readonly MediaSource _media;
    readonly Settings _settings;
    readonly DispatcherTimer _ask = new() { Interval = Every };
    IReadOnlyList<Spotify.Song> _queue = [];
    Track? _queueOf;
    bool _asking, _choosing, _starting, _whole;
    /// <summary>When a song was last chosen here.</summary>
    DateTime _chosen;

    public SongHistory History { get; }
    public Spotify Spotify { get; }
    /// <summary>In the order they play: earlier songs, the current one, songs to come.</summary>
    public IReadOnlyList<SongItem> Items { get; private set; } = [];
    public int Current { get; private set; } = -1;
    /// <summary>Whether what comes next is known.</summary>
    public bool Ahead { get; private set; }
    /// <summary>All songs to come that Spotify has told, also when the list around the moon is off.</summary>
    public IReadOnlyList<SongItem> Next { get; private set; } = [];
    /// <summary>The window for choosing a song is open, which shows more of the queue.</summary>
    public bool Choosing { get => _choosing; set { if (_choosing == value) return; _choosing = value; Watch(); } }
    /// <summary>The user is turning the list, so it holds everything instead of the few songs that show.</summary>
    public bool Whole { get => _whole; set { if (_whole == value) return; _whole = value; Build(); if (value) Ask(0); } }
    /// <summary>The user is changing the song.</summary>
    public event Action? Picking;
    /// <summary>A song that the user chose has been started.</summary>
    public event Action? Picked;
    public event Action? Changed;

    public SongList(MediaSource media, Settings settings, SongHistory history, Spotify spotify)
    {
        (_media, _settings, History, Spotify) = (media, settings, history, spotify);
        media.TrackChanged += OnTrack;
        media.ArtChanged += OnArt;
        settings.Changed += () => { if (Wanted != _ask.IsEnabled) Watch(); };
        spotify.Changed += () => { if (!spotify.Connected) _queue = []; Watch(); Build(); };
        history.Changed += Build;
        _ask.Tick += (_, _) => { if (media.SteadyPlaying) Ask(0); };
        Watch();
        Build();
    }

    bool Wanted => (_settings.Orbit || _choosing) && Spotify.Connected;
    void Watch() { _ask.IsEnabled = Wanted; if (Wanted) Ask(0); }

    void OnTrack()
    {
        if (_media.Track is not { } t) return;
        if (_undo is { } undo && !_media.Guessing)
        {
            _undo = null;
            // Something else came, or the player writes the artist differently.
            if (t.Key != undo.Guess) History.Restore(undo.Songs);
        }
        // The song that was next is the current one now; the rest of the queue moves up without waiting for Spotify.
        if (_queue.Count > 0 && _queueOf?.Key != t.Key)
        {
            int at = _queue.ToList().FindIndex(q => Same(q.Title, t.Title));
            // A song that was chosen here goes in front of the queue, so what comes next stays as it was.
            _queue = at >= 0 ? [.. _queue.Skip(at + 1)] : _starting || DateTime.UtcNow - _chosen < TimeSpan.FromSeconds(4) ? _queue : [];
        }
        _queueOf = t;
        History.Played(t);
        Build();
        Ask(800);
    }

    (string Guess, List<SongHistory.Entry> Songs)? _undo;

    /// <summary>Windows often names only the first artist, Spotify all of them. How it was named last time is best.</summary>
    SongHistory.Entry? Known(string title, string artist) =>
        History.Songs.FirstOrDefault(e => Same(e.Title, title) && e.Artist.Length > 0 && (artist.Contains(e.Artist, StringComparison.OrdinalIgnoreCase) || e.Artist.Contains(artist, StringComparison.OrdinalIgnoreCase)));

    /// <summary>The next three songs with their lengths, so that their lyrics can be looked up early.</summary>
    internal IReadOnlyList<(Track Song, double Length)> Soon =>
        _media.Track is { } now ? [.. _queue.Take(3).Where(q => q.Length > 0).Select(q => (new Track(q.Title.Trim(), (Known(q.Title, q.Artist)?.Artist ?? q.Artist.Split(", ")[0]).Trim(), q.Album.Trim(), now.AppId), q.Length))] : [];
    /// <summary>Spotify has told what comes next.</summary>
    internal event Action? Told;

    /// <summary>Shows a song that was just asked for before the player has it.</summary>
    void Guess(string title, string artist, BitmapSource? cover)
    {
        var known = Known(title, artist);
        string by = known?.Artist ?? artist.Split(", ")[0];
        _undo = ($"{by}|{title}".Trim().ToLowerInvariant(), [.. History.Songs]);
        int at = _queue.ToList().FindIndex(q => Same(q.Title, title));
        _media.Expected = at >= 0 ? (_queue[at].Album, _queue[at].Length) : ("", 0);
        _media.Expect(title, by, cover ?? (known is null ? null : History.CoverOf(known)), [.. _queue.Take(Math.Max(0, at)).Select(q => q.Title)]);
        if (!_media.Guessing) _undo = null;
    }

    void OnArt() { if (_media.Track is { } t && _media.Art is { } art) History.Painted(t, art.Image); }

    static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>Time for Spotify's servers to catch up. The checks make it short.</summary>
    internal static TimeSpan Behind { get; set; } = TimeSpan.FromMilliseconds(900);

    async void Ask(int delay)
    {
        if (!Wanted || _asking) return;
        _asking = true;
        try
        {
            if (delay > 0) await Task.Delay(delay);
            Spotify.Answer? answer;
            bool ours;
            for (int tries = 0; ; tries++)
            {
                for (int i = 0; i < 30 && _media.Guessing; i++) await Task.Delay(150);      // Spotify has not changed the song yet
                if (!Wanted) return;
                answer = await Spotify.QueueAsync(_choosing || _whole ? 20 : 6);
                if (answer is null) return;
                // Another player may be the one that is heard; then Spotify's queue says nothing about what comes next.
                ours = _media.Track is { } t && answer.Playing is { } p && Same(p.Title, t.Title);
                // Spotify's servers can be a moment behind the Spotify app on this PC, and then still name a song from before.
                bool behind = !ours && tries < 4 && _media.Track is { } heard && heard.AppId.Contains("spotify", StringComparison.OrdinalIgnoreCase) && answer.Playing is { } old && History.Songs.Skip(1).Take(6).Any(e => Same(e.Title, old.Title));
                if (!behind) break;
                await Task.Delay(Behind);
            }
            _queue = ours ? answer.Next : [];
            _queueOf = _media.Track;
            Build();
            Told?.Invoke();
        }
        catch (Exception ex) { Log.Write("Spotify queue: " + ex.Message); }
        finally { _asking = false; }
    }

    /// <summary>Plays a song of the list or one that was found. Returns what went wrong in words for the user, or null.</summary>
    /// <param name="ahead">It is one of the songs to come.</param>
    public async Task<string?> PlayAsync(string title, string artist, string? uri, bool ahead, BitmapSource? cover = null)
    {
        // A second click while Spotify is still busy would skip too far.
        if (_starting) return null;
        (_starting, _chosen) = (true, DateTime.UtcNow);
        try
        {
            // What is known now, because showing the song changes it
            var queue = _media.Track is { } now && !_media.Guessing && _queue.Count > 0 && _queueOf?.Key == now.Key && now.AppId.Contains("spotify", StringComparison.OrdinalIgnoreCase) ? _queue : null;
            int at = ahead && uri is not null && queue is not null ? queue.ToList().FindIndex(q => q.Uri == uri) : -1;
            if (Spotify.CanPlay) { Picking?.Invoke(); Guess(title, artist, cover); }
            if (at >= 0 && Spotify.CanPlay && _media.Guessing)
            {
                // The Spotify app on this PC does it at once. Asking Spotify's servers takes longer.
                Picked?.Invoke();
                for (int i = 0; i <= at; i++) { if (i > 0) await Task.Delay(120); _media.Next(); }
                for (int i = 0; i < 30 && _media.Guessing; i++) await Task.Delay(50);
                if (!_media.Guessing && _media.Track is { } came && Same(came.Title, title)) { Ask(1200); return null; }
                // The queue was changed in Spotify meanwhile, so it is asked after all.
                queue = null;
            }
            string? problem = await Spotify.PlayAsync(new Spotify.Song(title, artist, null, uri), ahead, queue);
            if (problem is null) { Ask(1200); Picked?.Invoke(); } else _media.Unexpect();
            return problem;
        }
        finally { _starting = false; }
    }

    /// <summary>One song forward or back in whatever player is heard.</summary>
    public void Skip(bool forward)
    {
        Picking?.Invoke();
        if (!forward) { _media.Previous(); return; }
        // What comes next is only known while Spotify's queue is.
        var next = Wanted && _media.Track is { } t && _queueOf?.Key == t.Key ? _queue.FirstOrDefault() : null;
        _media.Next();
        if (next is not null) Guess(next.Title, next.Artist, next.Cover);
    }

    void Build()
    {
        var played = History.Songs;
        var next = Spotify.Connected ? _queue : [];
        var times = new Dictionary<string, int>();
        string Id(string title, string artist) { string k = $"{artist}|{title}".ToLowerInvariant(); int n = times[k] = times.GetValueOrDefault(k) + 1; return n == 1 ? k : $"{k}#{n}"; }
        // The current song gets its name first, so that it keeps it when the same song is in the queue again.
        var now = played.Count > 0 && _media.Track is not null ? new[] { played[0] } : [];
        var current = now.Select(e => new SongItem(Id(e.Title, e.Artist), e.Title, e.Artist, History.CoverOf(e))).ToList();
        Next = next.Select(q => new SongItem(Id(q.Title, q.Artist), q.Title, q.Artist, q.Cover, q.Uri)).ToList();
        var ahead = Next.Take(_whole ? 20 : 6).ToList();
        var before = played.Skip(now.Length).Take(_whole ? 40 : 8).Select(e => new SongItem(Id(e.Title, e.Artist), e.Title, e.Artist, History.CoverOf(e))).Reverse().ToList();
        Items = [.. before, .. current, .. ahead];
        Current = before.Count - (current.Count == 0 ? 1 : 0);
        Ahead = ahead.Count > 0;
        Changed?.Invoke();
    }
}
