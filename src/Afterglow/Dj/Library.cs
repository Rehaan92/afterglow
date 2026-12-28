using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Afterglow.Core;
using Afterglow.Services;

namespace Afterglow.Dj;

/// <summary>One of the user's own songs.</summary>
public sealed class DjSong
{
    /// <summary>Stays the same as long as the file does.</summary>
    public string Id { get; set; } = "";
    public string Path { get; set; } = "";
    public string Title { get; set; } = "";
    public string Artist { get; set; } = "";
    public string Album { get; set; } = "";
    /// <summary>As the file says, "" when it does not; null for songs from before Afterglow looked at it.</summary>
    public string? Genre { get; set; }
    public int Year { get; set; }
    public DateTime Added { get; set; }
    /// <summary>Why it can't be played, in words for the user.</summary>
    public string? Problem { get; set; }
    [JsonIgnore] public SongFacts? Facts { get; set; }
    [JsonIgnore] public Track Track => new(Title, Artist, Album, "Afterglow DJ");
    [JsonIgnore] public string Label => Artist.Length > 0 ? $"{Title}, {Artist}" : Title;
}

/// <summary>
/// The songs in the folders that the user has chosen, and what is known about each. The songs themselves are only read, never changed.
/// Members belong to the UI thread; reading and scanning happen elsewhere.
/// </summary>
public sealed class Library
{
    sealed class Stored { public List<string> Folders { get; set; } = []; public List<DjSong> Songs { get; set; } = []; }

    /// <summary>How many songs are scanned at once. The PC should stay free for other things.</summary>
    static readonly int Workers = Math.Clamp(Environment.ProcessorCount / 5, 1, 3);

    readonly string? _folder;
    readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    readonly LyricsService? _lyrics;
    readonly ConcurrentDictionary<string, BitmapSource?> _covers = new();
    readonly HashSet<string> _doing = [];
    readonly DispatcherTimer _save, _tell;
    readonly SemaphoreSlim _ask = new(1);
    Stored _all = new();
    Dictionary<string, DjSong> _byId = [];
    CancellationTokenSource _stop = new();
    int _running, _looking;

    public IReadOnlyList<DjSong> Songs => _all.Songs;
    public IReadOnlyList<string> Folders => _all.Folders;
    /// <summary>Songs that wait for their scan, and whether folders are being searched.</summary>
    public int Waiting => _all.Songs.Count(s => s.Facts is null && s.Problem is null);
    public bool Looking => _looking > 0;
    /// <summary>The list has changed. Many changes in a row are told once.</summary>
    public event Action? Changed;
    /// <summary>A song has been scanned, or its facts were corrected.</summary>
    public event Action<DjSong>? Scanned;

    /// <param name="folder">Null keeps everything in memory only.</param>
    /// <param name="lyrics">Null never asks for lyrics.</param>
    public Library(string? folder, LyricsService? lyrics)
    {
        (_folder, _lyrics) = (folder, lyrics);
        _save = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => SaveNow(), _ui);
        _save.Stop();
        _tell = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (_, _) => { _tell!.Stop(); Changed?.Invoke(); }, _ui);
        _tell.Stop();
    }

    string ListFile => System.IO.Path.Combine(_folder!, "library.json");
    string FactsFile(string id) => System.IO.Path.Combine(_folder!, "songs", id + ".json");

    void Tell() { if (!_tell.IsEnabled) _tell.Start(); }
    void Save() { if (_folder is null) return; _save.Stop(); _save.Start(); }

    public void SaveNow()
    {
        _save.Stop();
        if (_folder is null) return;
        try
        {
            Directory.CreateDirectory(_folder);
            File.WriteAllText(ListFile + ".new", JsonSerializer.Serialize(_all));
            File.Move(ListFile + ".new", ListFile, true);
        }
        catch (Exception ex) { Log.Write("Music library", ex); }
    }

    /// <summary>Reads what was saved, and then looks for new songs.</summary>
    public async Task OpenAsync()
    {
        if (_folder is not null)
        {
            _looking++;
            try
            {
                var all = await Task.Run(() =>
                {
                    if (!File.Exists(ListFile)) return null;
                    var s = JsonSerializer.Deserialize<Stored>(File.ReadAllText(ListFile));
                    s?.Songs.RemoveAll(x => x?.Id is not { Length: > 0 } || x.Path is not { Length: > 0 });
                    if (s is not null) Parallel.ForEach(s.Songs, new ParallelOptions { MaxDegreeOfParallelism = 4 }, x => x.Facts = ReadFacts(x.Id));
                    return s;
                });
                if (all is not null) (_all, _byId) = (all, all.Songs.DistinctBy(s => s.Id).ToDictionary(s => s.Id));
            }
            catch (Exception ex) { Log.Write("Music library", ex); }
            _looking--;
            Tell();
        }
        await RefreshAsync();
    }

    SongFacts? ReadFacts(string id)
    {
        try
        {
            string file = FactsFile(id);
            return File.Exists(file) && JsonSerializer.Deserialize<SongFacts>(File.ReadAllText(file)) is { Version: SongFacts.Latest, End: > 0 } f ? f : null;
        }
        catch (Exception ex) { Log.Write("Song facts", ex); return null; }
    }

    public DjSong? Find(string id) => _byId.GetValueOrDefault(id);
    public DjSong? FindPath(string path) => _all.Songs.FirstOrDefault(s => s.Path.Equals(path, StringComparison.OrdinalIgnoreCase));

    // ---- folders ----

    public async Task AddFolderAsync(string folder)
    {
        folder = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(folder));
        if (!_all.Folders.Contains(folder, StringComparer.OrdinalIgnoreCase)) _all.Folders.Add(folder);
        Save();
        await RefreshAsync();
    }

    /// <summary>Takes a folder off the list. The files stay where they are.</summary>
    public void RemoveFolder(string folder)
    {
        _all.Folders.RemoveAll(f => f.Equals(folder, StringComparison.OrdinalIgnoreCase));
        _all.Songs.RemoveAll(s => Inside(s.Path, folder) && !_all.Folders.Any(f => Inside(s.Path, f)));
        _byId = _all.Songs.ToDictionary(s => s.Id);
        Save();
        Tell();
    }

    static bool Inside(string path, string folder) => path.StartsWith(System.IO.Path.TrimEndingDirectorySeparator(folder) + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    /// <summary>Looks for songs that have come, gone or changed.</summary>
    public async Task RefreshAsync()
    {
        var folders = _all.Folders.ToList();
        var known = _all.Songs.ToDictionary(s => s.Id);
        _looking++;
        Tell();
        try
        {
            var (found, missing) = await Task.Run(() =>
            {
                var list = new List<DjSong>();
                var away = new List<string>();
                var seen = new HashSet<string>();
                var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.System | FileAttributes.Hidden };
                foreach (string folder in folders)
                {
                    // A drive that is not plugged in: its songs stay on the list.
                    if (!Directory.Exists(folder)) { away.Add(folder); continue; }
                    foreach (string file in Directory.EnumerateFiles(folder, "*", options))
                    {
                        if (!Pcm.Kinds.Contains(System.IO.Path.GetExtension(file).ToLowerInvariant())) continue;
                        FileInfo info;
                        string id;
                        try { info = new FileInfo(file); id = IdOf(file, info); } catch (IOException) { continue; }
                        if (!seen.Add(id)) continue;
                        if (known.TryGetValue(id, out var there))
                        {
                            if (there.Genre is null) { var more = Tags.Read(file, false); (there.Year, there.Genre) = (more.Year, more.Genre); }
                            list.Add(there);
                            continue;
                        }
                        var tags = Tags.Read(file, false);
                        list.Add(new DjSong { Id = id, Path = file, Title = tags.Title, Artist = tags.Artist, Album = tags.Album, Genre = tags.Genre, Year = tags.Year, Added = DateTime.UtcNow, Facts = _folder is null ? null : ReadFacts(id) });
                    }
                }
                return (list, away);
            });
            found.AddRange(_all.Songs.Where(s => missing.Any(f => Inside(s.Path, f))));
            _all.Songs = [.. found.DistinctBy(s => s.Id).OrderBy(s => s.Artist, StringComparer.CurrentCultureIgnoreCase).ThenBy(s => s.Title, StringComparer.CurrentCultureIgnoreCase)];
            _byId = _all.Songs.ToDictionary(s => s.Id);
            Save();
        }
        catch (Exception ex) { Log.Write("Music folders", ex); }
        finally { _looking--; Tell(); }
        Scan();
    }

    static string IdOf(string path, FileInfo f) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{path.ToLowerInvariant()}|{f.Length}|{f.LastWriteTimeUtc.Ticks}")))[..24].ToLowerInvariant();

    // ---- scanning ----

    /// <summary>Songs that are wanted soon come first.</summary>
    public IEnumerable<string> First { get; set; } = [];

    void Scan()
    {
        while (_running < Workers && Take() is { } song)
        {
            _running++;
            _doing.Add(song.Id);
            var stop = _stop.Token;
            _ = Task.Factory.StartNew(() => Work(song, stop), stop, TaskCreationOptions.LongRunning, TaskScheduler.Default).ContinueWith(t =>
            {
                _ui.BeginInvoke(() =>
                {
                    _running--;
                    _doing.Remove(song.Id);
                    if (t.IsCompletedSuccessfully) Done(song, t.Result.Facts, t.Result.Problem);
                    if (!stop.IsCancellationRequested) Scan();
                });
            }, TaskScheduler.Default);
        }
    }

    DjSong? Take()
    {
        bool Open(DjSong s) => s.Facts is null && s.Problem is null && !_doing.Contains(s.Id);
        return First.Select(Find).FirstOrDefault(s => s is not null && Open(s)) ?? _all.Songs.FirstOrDefault(Open);
    }

    (SongFacts? Facts, string? Problem) Work(DjSong song, CancellationToken stop)
    {
        Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
        try
        {
            var pcm = Pcm.Load(song.Path, stop);
            return (Analyzer.Run(pcm, stop), null);
        }
        catch (OperationCanceledException) { return (null, null); }
        catch (Exception ex) { return (null, Why(ex)); }
        finally { Thread.CurrentThread.Priority = ThreadPriority.Normal; }
    }

    internal static string Why(Exception ex) => ex switch
    {
        NotSupportedException => char.ToUpperInvariant(ex.Message[0]) + ex.Message[1..],
        FileNotFoundException or DirectoryNotFoundException => "The file is not there any more",
        UnauthorizedAccessException => "Windows does not let Afterglow read this file",
        _ => "This file is damaged or protected",
    };

    void Done(DjSong song, SongFacts? facts, string? problem)
    {
        if (facts is null && problem is null) return;
        song.Problem = problem;
        if (facts is not null) SetFacts(song, facts);
        Save();
        Tell();
        if (facts is not null && _lyrics is not null) _ = FindLyricsAsync(song);
    }

    /// <summary>Keeps what is known about a song, for example after the user has corrected its speed.</summary>
    public void SetFacts(DjSong song, SongFacts facts)
    {
        song.Facts = facts;
        if (_folder is not null)
        {
            string file = FactsFile(song.Id), text = JsonSerializer.Serialize(facts);
            lock (_doing) _writing = _writing.ContinueWith(_ =>
            {
                try { Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!); File.WriteAllText(file + ".new", text); File.Move(file + ".new", file, true); }
                catch (Exception ex) { Log.Write("Song facts", ex); }
            }, TaskScheduler.Default);
        }
        Scanned?.Invoke(song);
        Tell();
    }
    Task _writing = Task.CompletedTask;
    internal Task Written => _writing;

    /// <summary>Forgets a problem, so that the song is tried again.</summary>
    public void TryAgain(DjSong song) { (song.Problem, song.Facts) = (null, null); Scan(); Tell(); }

    /// <summary>
    /// The words of a song: from the file, from an .lrc file beside it, or from LRCLIB. They also tell where someone sings.
    /// One song after the other, so that LRCLIB is not flooded when a large library is new.
    /// </summary>
    public async Task<string?> FindLyricsAsync(DjSong song, CancellationToken cancel = default)
    {
        await _ask.WaitAsync(cancel);
        try
        {
            string? lrc = await Task.Run(() => Tags.Read(song.Path, false).Lrc, cancel);
            if (lrc is null && _lyrics is not null && song.Title.Length > 0 && song.Artist.Length > 0)
                lrc = (await _lyrics.GetAsync(song.Track, song.Facts?.Duration ?? 0, cancel)).Lrc;
            if (lrc is not null && song.Facts is { VoiceFrom: not VoiceSource.Lyrics } f && LyricsTimeline.FromLrc(lrc, f.Duration) is { } words)
            {
                var better = f.Copy();
                better.SetLyrics(words);
                SetFacts(song, better);
            }
            return lrc;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { Log.Write("Lyrics of a song", ex); return null; }
        finally { _ask.Release(); }
    }

    // ---- covers ----

    /// <summary>A small cover for a list, or null while it is being read; Changed tells when it is there.</summary>
    public BitmapSource? CoverOf(DjSong song)
    {
        if (_covers.TryGetValue(song.Id, out var there)) return there;
        _covers[song.Id] = null;
        Task.Run(() =>
        {
            if (Tags.Read(song.Path).Cover is not { } bytes) return;
            try
            {
                var b = new BitmapImage();
                b.BeginInit();
                (b.CacheOption, b.CreateOptions, b.DecodePixelWidth, b.StreamSource) = (BitmapCacheOption.OnLoad, BitmapCreateOptions.IgnoreColorProfile, 112, new MemoryStream(bytes));
                b.EndInit();
                b.Freeze();
                _covers[song.Id] = b;
                _ui.BeginInvoke(Tell);
            }
            catch (Exception ex) when (ex is NotSupportedException or IOException or ArgumentException or InvalidOperationException or OutOfMemoryException) { }
        });
        return null;
    }

    public void Close()
    {
        _stop.Cancel();
        SaveNow();
        _writing.Wait(1500);
    }
}
