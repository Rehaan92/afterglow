using System.Windows.Threading;
using Afterglow.Core;
using Afterglow.Services;

namespace Afterglow.Dj;

public enum DeckMode { Off, Set, Queue }

/// <summary>
/// The DJ for Spotify. It chooses a song, lets Spotify play its key part and goes on to the next one, either from a set of links or along
/// the user's own queue in Spotify. It only does what a hand could do: play, pause, next, jump, and open a song link. The sound stays
/// Spotify's own, and two songs never play at once.
/// </summary>
/// <param name="open">Opens a link in Spotify.</param>
/// <param name="words">Finds the timed lyrics of a song.</param>
public sealed class SpotifyDeck(MediaSource system, MediaSwitch media, SongBook book, DjSettings settings, Func<string, bool> open, Func<Track, double, CancellationToken, Task<string?>>? words, Random? dice = null)
{
    internal const int Ahead = 5;
    /// <summary>The pictures set off this long before the song ends.</summary>
    const double Lead = 0.6;
    readonly Random _dice = dice ?? Random.Shared;
    readonly List<SpotifyCard> _played = [];
    readonly HashSet<SpotifyCard> _dead = [];
    readonly Dictionary<string, IReadOnlyList<LyricLine>?> _lines = [];
    readonly Dictionary<string, Task> _asking = [];
    readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(120) };
    List<SpotifyPick> _next = [];
    HopKind _kind = HopKind.Auto;
    int _run, _jumps, _poor;
    double _at, _strange, _jumpAt;
    bool _listening;
    /// <summary>The song that the cover in the player belongs to.</summary>
    string? _artOf;

    /// <summary>Tests don't have the time.</summary>
    internal double? Seconds { get; set; }
    internal double Wait { get; set; } = 7;
    internal double Patience { get; set; } = 1.8;

    public SongBook Book => book;
    public DeckMode Mode { get; private set; }
    public bool On => Mode != DeckMode.Off;
    /// <summary>On its way from one song to the next.</summary>
    public bool Changing { get; private set; }
    public SpotifySet? Set { get; private set; }
    public SpotifyPick? Current { get; private set; }
    /// <summary>What comes, as far as it is known. Empty along the user's own queue, whose order only Spotify knows.</summary>
    public IReadOnlyList<SpotifyPick> Next => _next;
    /// <summary>Where the key part of the current song begins and ends.</summary>
    public double Starts { get; private set; }
    public double Ends { get; private set; }
    /// <summary>What the user should know, or null.</summary>
    public string? Note { get; private set; }
    public event Action? Changed;

    double Length => Seconds ?? settings.KeySeconds;
    bool Full => Length <= 0;
    bool Ours => system.Track?.AppId.Contains("spotify", StringComparison.OrdinalIgnoreCase) == true;
    public double Position => system.Position;

    // ---- starting and stopping ----

    public async Task StartSetAsync(SpotifySet set)
    {
        if (book.In(set).Count == 0) { Say("This set is empty. Copy songs in Spotify and paste them here first."); return; }
        Begin(DeckMode.Set, set);
        if (system.IsPlaying && !Ours) { system.PlayPause(); await Until(() => !system.IsPlaying, 2, _run); }
        Plan();
        await ChangeAsync(null);
    }

    public async Task StartQueueAsync()
    {
        Begin(DeckMode.Queue, null);
        int run = _run;
        if (system.IsPlaying && !Ours) { system.PlayPause(); await Until(() => !system.IsPlaying, 2, run); }
        if (!(system.IsPlaying && Ours))
        {
            Say("Pressing Play in Spotify\u2026");
            if (!await system.PlayAsync("spotify")) open("spotify:");
            if (!await Until(() => system.IsPlaying && Ours, Wait * 2, run)) { if (run == _run) { Leave(); Say("Nothing is playing in Spotify yet. Put on a playlist there, then press Start again."); } return; }
        }
        Note = null;
        // The song that plays goes on where it is, and the queue behind it stays as the user made it.
        await AdoptAsync(run, true);
    }

    void Begin(DeckMode mode, SpotifySet? set)
    {
        Leave();
        (Mode, Set, Note, _poor, _strange) = (mode, set, null, 0, 0);
        _played.Clear();
        _dead.Clear();
        _kind = HopKind.Auto;
        if (set is not null) settings.SpotifySet = set.Name;
        media.Steer = Steer;
        media.Ahead = NextUp;
        if (!_listening) { _listening = true; system.TrackChanged += OnTrack; system.ArtSettled += OnArt; _tick.Tick += (_, _) => Tick(); }
        _tick.Start();
        Tell();
    }

    /// <summary>The DJ steps aside and the music goes on.</summary>
    public void Leave(string? note = null)
    {
        _run++;
        if (!On) return;
        _tick.Stop();
        (Mode, Changing, Current, _next, Note) = (DeckMode.Off, false, null, [], note);
        (media.Steer, media.Ahead) = (null, null);
        media.Cancel();
        Tell();
    }

    /// <summary>The DJ steps aside and Spotify is paused.</summary>
    public async Task StopAsync() { if (!On) return; Leave(); await system.PauseAsync("spotify"); }

    void Say(string? note) { Note = note; Tell(); }
    void Tell() => Changed?.Invoke();

    /// <summary>False when it took too long or something else was asked for meanwhile.</summary>
    async Task<bool> Until(Func<bool> done, double seconds, int run)
    {
        for (double end = MediaSource.Now() + seconds; ;)
        {
            if (run != _run) return false;
            if (done()) return true;
            if (MediaSource.Now() > end) return false;
            await Task.Delay(25);
        }
    }

    // ---- what comes next ----

    IReadOnlyList<SpotifyCard> Songs => [.. book.In(Set).Where(s => !_dead.Contains(s))];

    /// <param name="keep">How many of the next songs stay as they are.</param>
    void Plan(int keep = 0)
    {
        if (Mode != DeckMode.Set) { _next = []; return; }
        var songs = Songs;
        var stay = _next.Where((p, i) => (i < keep || p.Asked) && songs.Contains(p.Song)).ToList();
        _next = SpotifyBrain.Plan(songs, _played, stay, settings.SpotifyMood, DateTime.Now, _dice, Ahead);
        // The lyrics of the next song are ready before it begins.
        if (_next.Count > 0 && _next[0].Song is { Known: true, Duration: > 0 } soon) _ = LinesAsync(new Track(soon.Title, soon.Artist, "", "Spotify"), soon.Duration);
    }

    /// <summary>The user has rated or tagged something, chosen another mood, or changed the set.</summary>
    public void Rethink() { if (Mode == DeckMode.Set) { Plan(); Tell(); } }

    /// <summary>Another song instead of the first one.</summary>
    public void ChangeNext()
    {
        if (_next.Count == 0) return;
        var not = _next[0].Song;
        var songs = Songs.Where(s => s != not).ToList();
        if (songs.Count < 2) return;
        _next = [.. SpotifyBrain.Plan(songs, _played, [.. _next.Skip(1).Where(p => p.Asked)], settings.SpotifyMood, DateTime.Now, _dice, Ahead)];
        Tell();
    }

    public void PlayNext(SpotifyCard song)
    {
        if (Mode != DeckMode.Set) return;
        _next = [new(song, "you chose it") { Asked = true }, .. _next.Where(p => p.Song != song)];
        Plan();
        Tell();
    }

    /// <summary>Not this one, this time.</summary>
    public void Drop(SpotifyPick pick)
    {
        if (!_next.Remove(pick)) return;
        var songs = Songs.Where(s => s != pick.Song).ToList();
        _next = SpotifyBrain.Plan(songs, _played, _next, settings.SpotifyMood, DateTime.Now, _dice, Math.Min(Ahead, songs.Count - 1));
        Tell();
    }

    UpNext? NextUp() => !On || Changing || Current is null || _next.Count == 0 || !system.IsPlaying ? null
        : new(_next[0].Song.Known ? _next[0].Song.Title : "A song that is new to the DJ", _next[0].Song.Artist, book.CoverOf(_next[0].Song), Math.Max(0, Ends - Lead - system.Position));

    // ---- the user's buttons ----

    bool Steer(bool forward) { if (!On) return false; if (forward) Skip(); else Back(); return true; }

    public void Skip()
    {
        if (!On || Changing) return;
        // Cut short, so it was not the right song.
        if (Current is { } c && (system.Position - Starts) / Math.Max(1, Ends - Starts) < 0.6) { c.Song.Skips++; book.Save(); }
        Plan(1);
        _ = ChangeAsync(null);
    }

    /// <summary>To the beginning of the key part, or to the song before when it has only just begun.</summary>
    public void Back()
    {
        if (!On || Changing || Current is null) return;
        if (Mode == DeckMode.Set && _played.Count > 1 && system.Position < Starts + 6)
        {
            _played.RemoveAt(_played.Count - 1);
            var before = _played[^1];
            _played.RemoveAt(_played.Count - 1);
            _ = ChangeAsync(new(before, "once more"));
        }
        else JumpTo(Starts);
    }

    public void PlayNow(SpotifyCard song) { if (Mode == DeckMode.Set && !Changing) _ = ChangeAsync(new(song, "you chose it") { Asked = true }); }

    /// <summary>The key part of this song begins where it plays right now.</summary>
    public void KeyHere()
    {
        if (Current is not { } c || Changing) return;
        (c.Song.KeyStart, c.Song.KeyFrom, Starts) = (Math.Max(0, system.Position - 0.3), KeyFrom.Hand, Math.Max(0, system.Position - 0.3));
        SetEnd(c.Song);
        book.Save();
        Tell();
    }

    /// <summary>The length of the key parts has been changed.</summary>
    public void LengthChanged() { if (Current is { } c && !Changing) { SetEnd(c.Song); Tell(); } }

    // ---- from song to song ----

    /// <param name="to">Null takes the next one.</param>
    async Task ChangeAsync(SpotifyPick? to)
    {
        int run = ++_run, wrong = 0;
        Changing = true;
        bool first = Current is null;
        try
        {
            while (true)
            {
                if (Mode == DeckMode.Set && to is null)
                {
                    if (_next.Count == 0) Plan();
                    if (_next.Count == 0) { Leave("None of these songs would start. Open Spotify, press Play once, then start the DJ again."); return; }
                    to = _next[0];
                    _next.RemoveAt(0);
                }
                var song = to?.Song;
                _kind = settings.Hop != HopKind.Auto ? settings.Hop : Hops.Fitting(song, _kind, _dice);
                media.Begin(_kind, song is { Known: true } ? new Track(song.Title, song.Artist, "", "Spotify") : null, song is not null && book.CoverOf(song) is { } cover ? await Task.Run(() => ArtworkLoader.FromBitmap(cover)) : null);
                Tell();
                if (!first && wrong == 0) await Task.Delay(TimeSpan.FromSeconds(Lead));
                if (run != _run) return;
                bool came = song is null ? await ForwardAsync(run) : await OpenAsync(song, run);
                if (run != _run) return;
                if (came) { await SettleAsync(to, run); return; }
                if (song is null) { Leave("Spotify has no next song. Put more songs in its queue, then start again."); return; }
                Log.Write("Spotify DJ: a song link did not start");
                _dead.Add(song);
                if (++wrong >= 3) { Leave("Spotify didn\u2019t start the songs. Open Spotify, press Play once, then start the DJ again."); return; }
                to = null;
                Plan();
            }
        }
        catch (Exception ex) { Log.Write("Spotify DJ", ex); if (run == _run) Leave("Something went wrong with that song. Press Start to go on."); }
    }

    /// <summary>Pause first: a link that is opened while a song plays only shows the song.</summary>
    async Task<bool> OpenAsync(SpotifyCard song, int run)
    {
        string? old = system.Track?.Key;
        for (int go = 0; go < 2; go++)
        {
            await system.PauseAsync("spotify");
            await Until(() => !(system.IsPlaying && Ours), 2, run);
            if (run != _run) return false;
            if (!open(song.Uri)) { Leave("Windows doesn\u2019t open Spotify links on this PC. Install the Spotify app for the desktop and sign in, then try again."); return false; }
            double since = double.NaN;
            bool Came()
            {
                if (!system.IsPlaying || !Ours || system.Guessing) { since = double.NaN; return false; }
                if (double.IsNaN(since)) since = MediaSource.Now();
                string now = system.Track!.Key;
                if (song.Known && now == song.Key) return true;
                double long_ = MediaSource.Now() - since;
                // Spotify may write the name differently today. The old name can also stand there for a moment longer.
                return now != old ? !song.Known || long_ > 1 : long_ > 2.5 && system.Position < 6;
            }
            if (await Until(Came, Wait, run)) return true;
            if (run != _run) return false;
        }
        return false;
    }

    async Task<bool> ForwardAsync(int run)
    {
        string? old = system.Track?.Key;
        system.Next();
        if (!await Until(() => Ours && system.Track!.Key != old && !system.Guessing, Wait, run)) return false;
        if (await Until(() => system.IsPlaying, 1.5, run)) return true;
        return run == _run && await system.PlayAsync("spotify") && await Until(() => system.IsPlaying, 2, run);
    }

    /// <summary>Along the user's queue: a song that Spotify has begun by itself.</summary>
    /// <param name="stay">It was there before the DJ, so it is not moved.</param>
    async Task AdoptAsync(int run, bool stay = false)
    {
        Changing = true;
        try { await SettleAsync(null, run, stay); }
        catch (Exception ex) { Log.Write("Spotify DJ", ex); if (run == _run) Leave("Something went wrong with that song. Press Start to go on."); }
    }

    /// <summary>The song plays. Now to its key part.</summary>
    async Task SettleAsync(SpotifyPick? pick, int run, bool stay = false)
    {
        await Until(() => system.Duration > 0, 0.6, run);
        if (run != _run || system.Track is not { } track) return;
        var song = pick?.Song ?? book.Meet(track, system.Duration);
        book.Learn(song, track, system.Duration);
        // The user has said that this one is not for them.
        if (Mode == DeckMode.Queue && !stay && song.Rating == 1 && _poor++ < 5) { Current = null; _ = ChangeAsync(null); return; }
        _poor = 0;
        if (!Full && song.KeyFrom < KeyFrom.Lyrics)
        {
            var asked = LinesAsync(track, system.Duration);
            await Until(() => asked.IsCompleted, Patience, run);
            if (run != _run) return;
            Find(song);
        }
        Starts = Full ? 0 : Math.Max(0, song.KeyStart);
        SetEnd(song);
        (_jumps, _jumpAt) = (0, 0);
        // Past its key part already: a part of the usual length from here on.
        if (stay && !Full && system.Position > Ends - 8) { Starts = system.Position; SetEnd(song); }
        if (!stay && !Full && Starts > 1)
        {
            if (await Until(() => system.CanSeek, 1.5, run)) { JumpTo(Starts); await Until(() => !system.CanSeek, 0.12, run); }
            if (run != _run) return;
            if (!system.CanSeek) NoJump();
        }
        if (song.Last is null || (DateTime.Now - song.Last.Value).TotalSeconds > 5) song.Last = DateTime.Now;
        _played.Add(song);
        if (_played.Count > 400) _played.RemoveRange(0, 200);
        Current = pick ?? new(song, song.Rating > 0 ? $"you gave it {song.Rating} stars" : "from your queue");
        (Changing, _at, _strange, Note) = (false, system.Position, 0, system.CanSeek || Full ? null : Note);
        book.Save();
        if (system.Art is { } art && _artOf == track.Key) book.Paint(song, art.Image);
        bool pause = media.PauseWanted;
        media.Land();
        if (pause) system.PlayPause();
        // A song may turn out to be by the same artist as the one that was to follow.
        if (_next.Count > 0 && !_next[0].Asked && _next[0].Song.Known && _next[0].Song.SameArtist(song)) Plan();
        else if (_next.Count < Ahead) Plan(_next.Count);
        Tell();
    }

    void JumpTo(double seconds) { _jumpAt = MediaSource.Now(); system.JumpTo(seconds); }

    void NoJump()
    {
        (Starts, Ends) = (0, WholeEnd);
        Note = "Spotify doesn\u2019t let the DJ jump in this song, so it plays in full.";
    }

    double WholeEnd => system.Duration > 0 ? system.Duration - 1.2 : double.PositiveInfinity;
    void SetEnd(SpotifyCard song) => Ends = Full ? WholeEnd : KeyPart.End(_lines.GetValueOrDefault(song.Key), Starts, Length, system.Duration);

    /// <summary>From the lyrics if they are there. A guess is replaced as soon as they are.</summary>
    void Find(SpotifyCard song)
    {
        if (song.KeyFrom >= KeyFrom.Lyrics) return;
        var (start, from) = KeyPart.Find(_lines.GetValueOrDefault(song.Key), song.Duration);
        if (from > song.KeyFrom) (song.KeyStart, song.KeyFrom) = (start, from);
    }

    Task LinesAsync(Track track, double duration)
    {
        if (words is null || _lines.ContainsKey(track.Key)) return Task.CompletedTask;
        return _asking.TryGetValue(track.Key, out var there) ? there : _asking[track.Key] = Ask();
        async Task Ask()
        {
            try
            {
                using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                string? lrc = await words(track, duration, stop.Token);
                if (_lines.Count > 60) _lines.Clear();
                _lines[track.Key] = lrc is null ? null : LrcParser.Parse(lrc, duration);
                if (book.OfTrack(track.Key) is { KeyFrom: KeyFrom.Guess } late && lrc is not null)
                {
                    // Too late for this time, but not for the next.
                    Find(late);
                    book.Save();
                }
            }
            catch (Exception ex) { Log.Write("Lyrics for the DJ: " + ex.Message); }
            finally { _asking.Remove(track.Key); }
        }
    }

    // ---- while a song plays ----

    void Tick()
    {
        if (!On || Changing || Current is not { } now) return;
        if (!Ours)
        {
            if (_strange == 0) _strange = MediaSource.Now();
            else if (MediaSource.Now() - _strange > 4) Leave(system.Track is null ? "Spotify has been closed, so the DJ has stopped." : "Another player has started, so the DJ has stopped.");
            return;
        }
        _strange = 0;
        if (system.Track!.Key != now.Song.Key) { OnTrack(); return; }
        if (!system.IsPlaying) { _jumpAt = 0; return; }
        // Right after a jump Spotify can still report where it was before.
        if (_jumpAt > 0 && MediaSource.Now() - _jumpAt is > 1.1 and var past)
        {
            double off = Math.Abs(system.Position - (Starts + past));
            _jumpAt = 0;
            if (off > 3 && Current is not null)
            {
                if (_jumps++ < 2 && system.CanSeek) JumpTo(Starts);
                else { NoJump(); Tell(); }
            }
        }
        if (Math.Abs(now.Song.Duration - system.Duration) > 0.5 && system.Duration > 0) { now.Song.Duration = system.Duration; SetEnd(now.Song); }
        _at = system.Position;
        if (_jumpAt == 0 && _at >= Ends - Lead) Finish(now.Song);
    }

    void Finish(SpotifyCard song)
    {
        song.Plays++;
        book.Save();
        Plan(1);
        _ = ChangeAsync(null);
    }

    /// <summary>A song that the DJ has not asked for.</summary>
    void OnTrack()
    {
        if (!On || Changing || !Ours || system.Guessing || Current is not { } now || system.Track!.Key == now.Song.Key) return;
        bool ran = now.Song.Duration > 0 && _at > now.Song.Duration - 6;
        if (Mode == DeckMode.Queue)
        {
            if (!ran && (_at - Starts) / Math.Max(1, Ends - Starts) < 0.6) now.Song.Skips++; else now.Song.Plays++;
            _ = AdoptAsync(++_run);
        }
        // Spotify went on by itself at the very end.
        else if (ran) Finish(now.Song);
        else Leave("You chose a song in Spotify, so the DJ stepped aside. Press Start to go on. To skip a song in the set, use Skip here or Ctrl+Alt+N.");
    }

    void OnArt()
    {
        _artOf = system.Track?.Key;
        if (On && Current is { } c && system.Track?.Key == c.Song.Key && system.Art is { } art) book.Paint(c.Song, art.Image);
    }
}
