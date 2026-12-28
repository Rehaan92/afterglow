using System.IO;
using System.Text.Json;
using System.Windows.Threading;
using Afterglow.Core;
using Afterglow.Services;

namespace Afterglow.Dj;

public sealed record Played(DateTime When, string Id, string Title, string Artist, string How);

/// <summary>
/// The DJ. It gets songs ready in good time, plans each change, and tells the rest of the app what can be heard.
/// Members and events belong to the UI thread; the sound itself never waits for it.
/// </summary>
public sealed class DjPlayer : IDisposable
{
    /// <summary>A change that begins this soon can't be called off any more.</summary>
    const double TooLate = 2.5;
    const int MostHistory = 1000, MostUndo = 40;

    readonly Library _library;
    readonly DjSettings _settings;
    readonly IOutput _output;
    readonly string? _folder;
    readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    readonly DispatcherTimer? _timer;
    readonly List<Played> _history = [];
    readonly Stack<(List<QueueItem> Queue, HashSet<string> Passed, double Nudge, Rules Rules)> _undo = [];
    HashSet<string> _passed = [];
    List<QueueItem> _queue = [];
    DjSong? _loading;
    int _load;
    bool _soon, _starting, _wants, _closed;
    double _entered, _nudge, _from = 0.5, _pausedAt;
    int _played, _deck;
    TransitionKind _lastKind;
    Mixer? _preview; long _previewEnd; bool _previewPaused; readonly float[] _side = new float[4096];

    public Mixer Mixer { get; } = new();
    public IReadOnlyList<QueueItem> Queue => _queue;
    public IReadOnlyList<Played> History => _history;
    /// <summary>The song that is heard, and the deck it is on.</summary>
    public LoadedSong? Current { get; private set; }
    public int CurrentDeck => _deck;
    /// <summary>The next song, once it is ready on the other deck.</summary>
    public LoadedSong? NextUp { get; private set; }
    public bool Mixing { get; private set; }
    public bool Playing => Current is not null && !Mixer.Paused;
    public double Nudge => _nudge;
    /// <summary>What was asked for in words and still counts.</summary>
    public Rules Rules { get; private set; } = Rules.None;
    Mood _mood;
    public bool CanUndo => _undo.Count > 0;
    public bool Previewing => _preview is not null;
    public string? Trouble => _output.Trouble;
    internal bool Loading => _loading is not null || _starting;

    public event Action? QueueChanged;
    /// <summary>Another song has taken over, or null after the last one.</summary>
    public event Action? CurrentChanged;
    /// <summary>A change begins; a click-free cut at the start of a set has no plan.</summary>
    public event Action<MixPlan>? MixStarted;
    public event Action? MixEnded;
    /// <summary>Playing, paused, taken over, previewing.</summary>
    public event Action? StateChanged;
    /// <summary>The words of a song that is on a deck have been found.</summary>
    public event Action<LoadedSong>? LyricsReady;
    /// <summary>Something that the user should know, in a sentence.</summary>
    public event Action<string>? Note;

    /// <summary>Turns a sentence into sound, or null without a voice.</summary>
    public Func<string, Task<float[]?>>? Speak { get; set; }
    float[]? _line; LoadedSong? _lineOn; double _lineAt; MixPlan? _lineFor;

    /// <param name="folder">Where history and the queue are kept; null keeps nothing.</param>
    /// <param name="ticks">False if someone else calls Tick.</param>
    public DjPlayer(Library library, DjSettings settings, IOutput output, string? folder, bool ticks = true)
    {
        (_library, _settings, _output, _folder, _mood) = (library, settings, output, folder, settings.Mood);
        Mixer.Volume = settings.Volume;
        library.Scanned += OnScanned;
        ReadHistory();
        if (!ticks) return;
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(60), DispatcherPriority.Send, (_, _) => Tick(), _ui);
        _timer.Stop();
    }

    // ---- what is heard now ----

    /// <summary>The state of the desk that belongs to the sound in the room, not to what is still in the buffer.</summary>
    public MixMoment Audible => Mixer.At(_output.Heard);
    public double Position => Current is null ? 0 : Audible.Position(_deck);

    /// <summary>The desk for the speakers.</summary>
    public void Fill(Span<float> into)
    {
        Mixer.Render(into);
        if (_preview is not { } p) return;
        for (int at = 0; at < into.Length; at += _side.Length)
        {
            var part = into.Slice(at, Math.Min(_side.Length, into.Length - at));
            var side = _side.AsSpan(0, part.Length);
            p.Render(side);
            for (int i = 0; i < part.Length; i++) part[i] += side[i];
        }
    }

    // ---- the queue ----

    internal PickWish Wish => new(_settings.Mode, _settings.Mood, _settings.Plan, _nudge, _settings.Adventure, _played, _from, Rules);
    MixWish Mix => new(_settings.Transition, _settings.Beats, _settings.Adventure, _settings.Highlights, _lastKind);

    /// <summary>The change to the first song of the queue has begun, or is about to.</summary>
    bool Settled => Mixer.Mixing || Mixer.Armed is { } p && !Mixer.Paused && Mixer.Now is var m && (p.StartA - m.Position(m.Main)) / m.Rate(m.Main) < TooLate;

    void Remember()
    {
        _undo.Push(([.. _queue.Select(q => q.Copy())], [.. _passed], _nudge, Rules));
        if (_undo.Count > MostUndo) { var keep = _undo.Take(MostUndo / 2).Reverse().ToList(); _undo.Clear(); foreach (var u in keep) _undo.Push(u); }
    }

    public void Add(IEnumerable<DjSong> songs)
    {
        var there = _queue.Select(q => q.Song.Id).ToHashSet();
        var more = songs.Where(s => there.Add(s.Id)).Select(s => new QueueItem(s)).ToList();
        if (more.Count == 0) return;
        Remember();
        // Songs of the user's own come before those that the DJ has found.
        int at = _queue.FindIndex(q => q.Added && !q.Locked);
        _queue.InsertRange(at < 0 ? _queue.Count : Math.Max(at, Settled ? 1 : 0), more);
        Arrange();
    }

    /// <summary>Puts a song right behind the one that plays.</summary>
    public void PlayNext(DjSong song)
    {
        Remember();
        var item = _queue.Find(q => q.Song.Id == song.Id) ?? new QueueItem(song);
        _queue.Remove(item);
        item.Locked = true;
        _queue.Insert(Math.Min(_queue.Count, Settled ? 1 : 0), item);
        Arrange(fresh: true);
    }

    public void Remove(QueueItem item)
    {
        if (!_queue.Contains(item) || _queue[0] == item && Settled) return;
        Remember();
        _queue.Remove(item);
        Arrange();
    }

    /// <summary>The user has put a song somewhere, so it stays there.</summary>
    public void Move(QueueItem item, int to)
    {
        int from = _queue.IndexOf(item);
        if (from < 0 || Settled && (from == 0 || to == 0)) return;
        Remember();
        _queue.RemoveAt(from);
        _queue.Insert(Math.Clamp(to, 0, _queue.Count), item);
        if (_settings.Mode != PickMode.Keep) item.Locked = true;
        Arrange(fresh: to == 0 || from == 0);
    }

    public void Lock(QueueItem item, bool on) { if (item.Locked == on) return; Remember(); item.Locked = on; Arrange(); }

    public void Clear() { if (_queue.Count == 0) return; Remember(); var keep = Settled ? _queue.Take(1).ToList() : []; _queue = keep; Arrange(); }

    /// <summary>Another song instead of the next one.</summary>
    public void ChangeNext()
    {
        if (_queue.Count == 0 || Settled) return;
        Remember();
        var first = _queue[0];
        first.Locked = false;
        _passed.Add(first.Song.Id);
        if (_settings.Mode == PickMode.Keep && _queue.Count > 1) (_queue[0], _queue[1]) = (_queue[1], _queue[0]);
        if (_settings.Mode == PickMode.Endless && first.Added) _queue.RemoveAt(0);
        // Everything has been passed over, so it begins again.
        if (_queue.All(q => _passed.Contains(q.Song.Id))) _passed = [first.Song.Id];
        Arrange(fresh: true);
    }

    public void UndoPick()
    {
        if (_undo.Count == 0) return;
        var (queue, passed, nudge, rules) = _undo.Pop();
        var now = Current?.Song.Id;
        // A song that has been played in the meantime does not come back.
        var gone = _history.TakeLast(3).Select(h => h.Id).Append(now).ToHashSet();
        var first = Settled && _queue.Count > 0 ? _queue[0] : null;
        _queue = [.. queue.Where(q => !gone.Contains(q.Song.Id) && q.Song.Id != first?.Song.Id)];
        if (first is not null) _queue.Insert(0, first);
        (_passed, _nudge, Rules) = (passed, nudge, rules);
        Arrange(order: false);
    }

    public void MoreEnergy() => Push(0.25);
    public void LessEnergy() => Push(-0.25);
    void Push(double by) { Remember(); Release(); _nudge = Math.Clamp(_nudge + by, -1, 1); Arrange(fresh: true); }

    /// <summary>The songs of the last request may move again.</summary>
    void Release() { foreach (var q in _queue.Where(q => q.Asked)) q.Locked = q.Asked = false; }

    /// <summary>What was asked for in words no longer counts.</summary>
    public void Forget() { Remember(); Release(); Rules = Rules.None; _queue.RemoveAll(q => q.Added && !q.Locked && !(Settled && q == _queue[0])); Arrange(fresh: true); }

    /// <summary>Does what was asked for in words: these songs come next, and the rules hold from now on.</summary>
    /// <returns>How many songs came from the library, and how many were taken out.</returns>
    public (int Added, int Removed) Follow(IReadOnlyList<(DjSong Song, string Reason)> songs, Rules rules)
    {
        Remember();
        var before = _queue.Select(q => q.Song.Id).ToHashSet();
        var first = Settled && _queue.Count > 0 ? _queue[0] : null;
        var wanted = songs.Select(s => s.Song.Id).ToHashSet();
        // Songs that an earlier request has brought go back, unless they are wanted again.
        if (songs.Count > 0) _queue.RemoveAll(q => q.Asked && q.Added && q != first && !wanted.Contains(q.Song.Id));
        if (songs.Count > 0) Release();
        int removed = _queue.RemoveAll(q => q != first && !wanted.Contains(q.Song.Id) && Taste.Any(rules.Never, q.Song));
        (Rules, _nudge, _mood) = (rules, 0, _settings.Mood);
        if (songs.Count > 0) Put(songs, true); else Arrange(fresh: true);
        return (_queue.Count(q => wanted.Contains(q.Song.Id) && !before.Contains(q.Song.Id)), removed);
    }

    /// <summary>The user has changed how the DJ should work.</summary>
    public void SettingsChanged(bool order = true)
    {
        _settings.Clamp();
        Mixer.Volume = _settings.Volume;
        if (order) Release();
        // Another mood takes the place of the energy that was asked for.
        if (_settings.Mood != _mood) (_mood, Rules) = (_settings.Mood, Rules with { Energy = null, Like = [] });
        if (_settings.Mode != PickMode.Endless && order) _queue.RemoveAll(q => q.Added && !q.Locked && !(Settled && q == _queue[0]));
        Arrange(fresh: order, order: order);
        if (!Mixer.Mixing && !Settled) MakePlan();
    }

    /// <summary>An order that was asked for in words. Songs that are not named come after those that are.</summary>
    public void SetOrder(IReadOnlyList<(DjSong Song, string Reason)> songs)
    {
        Remember();
        Release();
        Put(songs, true);
    }

    void Put(IReadOnlyList<(DjSong Song, string Reason)> songs, bool asked)
    {
        var first = Settled && _queue.Count > 0 ? _queue[0] : null;
        var old = _queue.Where(q => q != first).ToList();
        var list = new List<QueueItem>();
        if (first is not null) list.Add(first);
        foreach (var (song, reason) in songs)
        {
            if (song.Id == first?.Song.Id || song.Id == Current?.Song.Id || list.Any(q => q.Song.Id == song.Id)) continue;
            var item = old.Find(q => q.Song.Id == song.Id) ?? new QueueItem(song) { Added = true };
            old.Remove(item);
            (item.Locked, item.Reason, item.Asked) = (true, reason, asked);
            list.Add(item);
        }
        _queue = [.. list, .. old];
        Arrange(fresh: true);
        foreach (var (song, reason) in songs) if (reason.Length > 0 && _queue.Find(q => q.Song.Id == song.Id) is { } q) q.Reason = reason;
        QueueChanged?.Invoke();
    }

    /// <summary>Brings the queue into order and gets its first song ready.</summary>
    /// <param name="fresh">Also the next song may change, although it is ready.</param>
    void Arrange(bool fresh = false, bool order = true)
    {
        if (_closed) return;
        var last = Mixing ? Mixer.Running?.To.Song ?? Current?.Song : Current?.Song;
        int keep = _queue.Count > 0 && (Settled || !fresh && (NextUp?.Song.Id == _queue[0].Song.Id || _loading?.Id == _queue[0].Song.Id)) ? 1 : 0;
        if (order) _queue = Picker.Order(last, _queue, Wish, keep, _passed);
        TopUp(last);
        if (NextUp is not null) Prefetch();
        _library.First = [.. _queue.Take(Picker.Ahead + 1).Select(q => q.Song.Id)];
        SaveQueue();
        QueueChanged?.Invoke();
        Ready();
    }

    void TopUp(DjSong? last)
    {
        if (_settings.Mode != PickMode.Endless || _queue.Count >= Picker.Ahead) return;
        var recent = _history.TakeLast(200).Select(h => h.Id).ToList();
        var songs = Picker.More(_queue.Count > 0 ? _queue[^1].Song : last, _library.Songs.Where(s => s.Id != last?.Id && !_passed.Contains(s.Id)), _queue.Select(q => q.Song), recent, Wish, Picker.Ahead - _queue.Count);
        foreach (var s in songs)
        {
            string why = Picker.Reason(_queue.Count > 0 ? _queue[^1].Song : last, s, Wish);
            _queue.Add(new QueueItem(s) { Added = true, Reason = why });
        }
    }

    void OnScanned(DjSong song)
    {
        if (Current?.Song.Id == song.Id) { Current.Facts = song.Facts!; if (!Settled) MakePlan(); }
        if (NextUp?.Song.Id == song.Id) { NextUp.Facts = song.Facts!; if (!Settled) MakePlan(); }
        if (_queue.Take(Picker.Ahead + 3).Any(q => q.Song.Id == song.Id) || _settings.Mode == PickMode.Endless && _queue.Count < Picker.Ahead) Arrange();
    }

    // ---- getting songs ready ----

    /// <summary>Loads the next song if it is not there yet.</summary>
    void Ready()
    {
        if (Current is null) { if (_wants) _ = BeginAsync(); return; }
        if (Mixer.Mixing || Mixing) return;
        int other = 1 - Mixer.Main;
        if (_queue.Count == 0)
        {
            if (NextUp is null && _loading is null) return;
            (NextUp, _loading) = (null, null);
            _load++;
            Mixer.Load(other, null);
            return;
        }
        var song = _queue[0].Song;
        if (NextUp?.Song.Id == song.Id || _loading?.Id == song.Id) return;
        NextUp = null;
        Mixer.Load(other, null);
        _ = LoadNextAsync(song);
    }

    async Task LoadNextAsync(DjSong song)
    {
        int load = ++_load;
        _loading = song;
        LoadedSong? got = null;
        try { got = await FetchAsync(song); }
        catch (Exception ex) { song.Problem = Library.Why(ex); Log.Write($"A song can't be played: {ex.Message}"); }
        if (_closed || load != _load) return;
        _loading = null;
        if (got is null)
        {
            Note?.Invoke($"\u201C{song.Title}\u201D can\u2019t be played: {char.ToLowerInvariant(song.Problem![0])}{song.Problem[1..]}. It was left out.");
            _queue.RemoveAll(q => q.Song.Id == song.Id);
            Arrange();
            return;
        }
        if (Current is null) { if (_wants) Begin(got); return; }
        if (Mixer.Mixing) return;
        NextUp = got;
        Mixer.Load(1 - Mixer.Main, got);
        MakePlan();
        StateChanged?.Invoke();
        _ = WordsAsync(got);
        Prefetch();
    }

    // Songs that are being read or have been read, but are not on a deck yet
    readonly Dictionary<string, Task<LoadedSong>> _ahead = [];

    async Task<LoadedSong> FetchAsync(DjSong song)
    {
        if (!_ahead.TryGetValue(song.Id, out var there)) return await LoadAsync(song);
        try { return await there; }
        finally { _ahead.Remove(song.Id); }
    }

    /// <summary>After a very short song the one behind it has to be ready at once, so it is read early too.</summary>
    void Prefetch()
    {
        double ahead = NextUp is null ? 0 : NextUp.End - NextUp.Facts.Start;
        var wanted = new HashSet<string>();
        for (int i = 1; i < Math.Min(_queue.Count, 5) && ahead < 40; i++)
        {
            var song = _queue[i].Song;
            wanted.Add(song.Id);
            if (song.Problem is null && !_ahead.ContainsKey(song.Id))
            {
                var task = LoadAsync(song);
                _ahead[song.Id] = task;
                task.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            }
            ahead += song.Facts?.Duration ?? 60;
        }
        foreach (string id in _ahead.Keys.Where(k => !wanted.Contains(k) && k != _loading?.Id).ToList()) _ahead.Remove(id);
    }

    /// <summary>Everything that belongs to a song, read in the background.</summary>
    async Task<LoadedSong> LoadAsync(DjSong song)
    {
        var facts = song.Facts;
        var l = await Task.Run(() =>
        {
            var pcm = Pcm.Load(song.Path);
            var f = facts ?? Analyzer.Run(pcm);
            var tags = Tags.Read(song.Path);
            Artwork? art = null;
            try { if (tags.Cover is { } c) art = ArtworkLoader.Load(c, false); } catch (Exception ex) { Log.Write("Cover of a song: " + ex.Message); }
            return new LoadedSong(song, pcm, f) { Art = art, Lrc = tags.Lrc, Detail = Analyzer.Detail(pcm, 100) };
        });
        if (song.Facts is null) _library.SetFacts(song, l.Facts); else l.Facts = song.Facts;
        return l;
    }

    async Task WordsAsync(LoadedSong l)
    {
        if (l.Lrc is null) l.Lrc = await _library.FindLyricsAsync(l.Song);
        if (_closed) return;
        l.Asked = true;
        LyricsReady?.Invoke(l);
    }

    void MakePlan()
    {
        if (Current is null || NextUp is null || Mixer.Mixing || Mixer.Manual) return;
        var m = Mixer.Now;
        if (Mixer.Song(m.Main) != Current) return;
        var p = Planner.Plan(Current, NextUp, m.Position(m.Main), m.Rate(m.Main), Mix, _soon, _entered);
        if (!Mixer.Arm(p)) return;
        PrepareLine(p);
        StateChanged?.Invoke();
    }

    // ---- playing ----

    /// <summary>Starts the set with the first song of the queue.</summary>
    async Task BeginAsync()
    {
        if (_starting || _queue.Count == 0 || Current is not null) return;
        _starting = true;
        var song = _queue[0].Song;
        LoadedSong? got = null;
        try { got = await FetchAsync(song); }
        catch (Exception ex) { song.Problem = Library.Why(ex); Log.Write($"A song can't be played: {ex.Message}"); }
        _starting = false;
        if (_closed) return;
        if (got is null)
        {
            Note?.Invoke($"\u201C{song.Title}\u201D can\u2019t be played: {char.ToLowerInvariant(song.Problem![0])}{song.Problem[1..]}. It was left out.");
            _queue.RemoveAll(q => q.Song.Id == song.Id);
            Arrange();
            return;
        }
        if (_wants && Current is null) Begin(got);
    }

    void Begin(LoadedSong got)
    {
        _queue.RemoveAll(q => q.Song.Id == got.Song.Id);
        if (_played == 0) _from = got.Facts.Energy;
        // The deck of the song before may still have an echo to finish.
        int deck = Mixer.Song(Mixer.Main) is null ? Mixer.Main : 1 - Mixer.Main;
        Mixer.Load(deck, got);
        double at = _settings.Highlights && got.Facts.Best.Length > 8 && got.End - got.Facts.Best.From > 12 ? got.Facts.Best.From : got.Facts.Start;
        (Current, _deck, _entered) = (got, deck, at);
        Mixer.Start(deck, at);
        _output.Start(Fill);
        _timer?.Start();
        _ = WordsAsync(got);
        Arrange();
        StateChanged?.Invoke();
    }

    /// <summary>False while another player is heard. Nothing plays before that one has stopped.</summary>
    public Func<bool>? Free { get; set; }
    /// <summary>Asks the other player to pause.</summary>
    public Func<Task<bool>>? MakeRoom { get; set; }
    bool _asking;

    /// <summary>True if it can start right now; otherwise it starts by itself once the other player is silent.</summary>
    bool Room(Action then)
    {
        if (Free?.Invoke() != false) return true;
        if (!_asking) _ = Ask();
        return false;

        async Task Ask()
        {
            _asking = true;
            bool free = false;
            try { free = MakeRoom is not null && await MakeRoom(); }
            catch (Exception ex) { Log.Write("The other player", ex); }
            _asking = false;
            if (free && !_closed && Free?.Invoke() != false) then();
        }
    }

    public void Play()
    {
        if (!Room(Play)) return;
        StopPreview();
        _wants = true;
        if (Current is null)
        {
            if (_queue.Count == 0) TopUp(null);
            if (_queue.Count == 0) { _wants = false; Note?.Invoke("Add some songs to the queue first."); return; }
            _ = BeginAsync();
            return;
        }
        _output.Start(Fill);
        Mixer.Paused = false;
        StateChanged?.Invoke();
    }

    public void Pause()
    {
        StopPreview();
        _wants = false;
        if (Mixer.Paused) return;
        Mixer.Paused = true;
        _pausedAt = MediaSource.Now();
        StateChanged?.Invoke();
    }

    public void PlayPause() { if (Playing) Pause(); else Play(); }

    /// <summary>Changes to the next song at the next good moment.</summary>
    public void MixNow()
    {
        if (Current is null) { Play(); return; }
        StopPreview();
        if (Mixer.Mixing) return;
        if (_queue.Count == 0) { TopUp(Current.Song); if (_queue.Count == 0) { Note?.Invoke("There is no next song yet. Add some to the queue."); return; } Arrange(); }
        if (Mixer.Paused) Play();
        Mixer.HandBack();
        _soon = true;
        MakePlan();
    }

    /// <summary>On to the next song without waiting for anything. During a change, that change ends at once.</summary>
    public void Skip()
    {
        if (Current is null) { Play(); return; }
        StopPreview();
        if (Mixer.Paused) Play();
        // Pressed again while the last skip is still on its way: one song further.
        if (Mixer.Mixing) { _skip = Mixer.Running?.Jump == true; Mixer.HandBack(); Mixer.Rush(0.3); return; }
        if (_queue.Count == 0) TopUp(Current.Song);
        if (_queue.Count == 0) { Note?.Invoke("There is no next song yet. Add some to the queue."); return; }
        Mixer.HandBack();
        if (NextUp is null)
        {
            if (_skip && _queue.Count > 1) { _queue.RemoveAt(0); Arrange(); }
            _skip = true;
            Ready();
            return;
        }
        Jump();
    }
    bool _skip;

    void Jump()
    {
        _skip = false;
        var m = Mixer.Now;
        var to = NextUp!;
        Mixer.Arm(new MixPlan(Current!, to, TransitionKind.SmoothFade) { StartA = m.Position(m.Main) + 0.02, StartB = _settings.Highlights && to.Facts.Best.Length > 8 ? to.Facts.Best.From : to.Facts.Start, Beats = 1, Main = 0.5, BeatA = 0.35, Jump = true });
    }

    /// <summary>To the beginning of the song, or to the one before.</summary>
    public void Previous()
    {
        if (Current is null) return;
        if (Position - Current.Facts.Start > 4 || _history.Count < 2 || Mixer.Mixing) { Seek(Current.Facts.Start); return; }
        if (_library.Find(_history[^2].Id) is not { } before || before.Id == Current.Song.Id) { Seek(Current.Facts.Start); return; }
        var now = Current.Song;
        PlayNext(now);
        PlayNext(before);
        Skip();
    }

    public void Seek(double seconds)
    {
        if (Current is null || Mixer.Mixing) return;
        Mixer.Seek(seconds);
        _entered = Math.Min(_entered, seconds);
        MakePlan();
    }

    /// <summary>The controls go back to the DJ.</summary>
    public void AiOn() { Mixer.HandBack(); MakePlan(); StateChanged?.Invoke(); }

    public double Volume { get => _settings.Volume; set { _settings.Volume = Math.Clamp(value, 0, 1); Mixer.Volume = _settings.Volume; } }

    /// <summary>Plays only the change to the next song. The set waits meanwhile.</summary>
    public void Preview()
    {
        if (Previewing) { StopPreview(); return; }
        if (Current is null || NextUp is null || Mixer.Mixing) { Note?.Invoke("The next song is not ready yet."); return; }
        if (!Room(Preview)) return;
        var m = Mixer.Now;
        var plan = Mixer.Armed is { ByUser: false } p ? p : Planner.Plan(Current, NextUp, m.Position(m.Main), 1, Mix, false, _entered);
        _previewPaused = Mixer.Paused;
        Mixer.Paused = true;
        var side = new Mixer { Volume = _settings.Volume };
        side.Load(0, Current);
        side.Load(1, NextUp);
        side.Start(0, Math.Max(0, plan.StartA - 4));
        // It is at the speed already that the set will have by then.
        side.SetRate(plan.RateA);
        side.Arm(plan);
        _previewEnd = -1;
        _preview = side;
        _output.Start(Fill);
        _timer?.Start();
        StateChanged?.Invoke();
    }

    public void StopPreview()
    {
        if (_preview is null) return;
        _preview = null;
        if (!_previewPaused) Mixer.Paused = false; else _pausedAt = MediaSource.Now();
        StateChanged?.Invoke();
    }

    /// <summary>Ends the set. The queue stays.</summary>
    public void Stop()
    {
        StopPreview();
        _wants = _soon = _skip = false;
        _load++;
        (_loading, NextUp, Mixing) = (null, null, false);
        _output.Stop();
        _timer?.Stop();
        Mixer.Stop();
        while (Mixer.Next(long.MaxValue, out _)) { }
        Mixer.Paused = false;
        if (Current is null) return;
        Current = null;
        (_played, _nudge, Rules) = (0, 0, Rules.None);
        CurrentChanged?.Invoke();
        StateChanged?.Invoke();
    }

    // ---- while it plays ----

    public void Tick()
    {
        if (_closed) return;
        while (Mixer.Next(_output.Heard, out var e)) On(e);
        if (_preview is { } side)
        {
            while (side.Next(long.MaxValue, out var e)) if (e.Kind == MixEventKind.TransitionEnded) _previewEnd = e.Frame + 5 * Pcm.Rate;
            if (_previewEnd > 0 && side.Frame > _previewEnd) StopPreview();
        }
        else if (Mixer.Paused && MediaSource.Now() - _pausedAt > 3) _output.Stop();
        if (Current is not null && !Mixing && !Mixer.Mixing)
        {
            if (NextUp is not null && _skip) Jump();
            else if (NextUp is not null && Mixer.Armed is null) MakePlan();
            else if (NextUp is null && _loading is null) Ready();
        }
        Announce();
    }

    void On(MixEvent e)
    {
        switch (e.Kind)
        {
            case MixEventKind.TransitionStarted:
                Mixing = true;
                (_soon, _passed) = (false, []);
                _queue.RemoveAll(q => q.Song.Id == e.Plan!.To.Song.Id);
                NextUp = null;
                if (!e.Plan!.ByUser) _lastKind = e.Plan.Kind;
                Arrange();
                MixStarted?.Invoke(e.Plan);
                break;
            case MixEventKind.HandedOver:
                bool back = e.Plan is not null && Current == e.Plan.To && Mixer.Song(e.Deck) == e.Plan.From;
                Current = e.Plan is null ? Current : back ? e.Plan.From : e.Plan.To;
                if (Current is null) break;
                _deck = e.Deck;
                if (e.Plan is not null) _entered = back ? 0 : e.Plan.StartB;
                if (!back)
                {
                    _played++;
                    _history.Add(new(DateTime.Now, Current.Song.Id, Current.Song.Title, Current.Song.Artist, e.Plan is null ? "Start" : e.Plan.ByUser ? "By hand" : e.Plan.Kind.Name()));
                    if (_history.Count > MostHistory) _history.RemoveRange(0, 100);
                    SaveHistory();
                }
                CurrentChanged?.Invoke();
                break;
            case MixEventKind.TransitionEnded:
                Mixing = false;
                if (e.Plan is null && Mixer.Song(1 - e.Deck) is { } waits)
                {
                    // The user has changed their mind; the other song waits again.
                    NextUp = waits;
                    if (_queue.All(q => q.Song.Id != waits.Song.Id)) _queue.Insert(0, new QueueItem(waits.Song) { Locked = true, Reason = "you stopped here" });
                }
                else if (!Mixer.Mixing) Mixer.Load(1 - e.Deck, null);
                MixEnded?.Invoke();
                Arrange();
                StateChanged?.Invoke();
                break;
            case MixEventKind.SongEnded:
                if (Current is not null && Mixer.Song(e.Deck) != Current) break;
                (Mixing, NextUp) = (false, null);
                if (_queue.Count == 0) TopUp(Current?.Song);
                Mixer.Load(e.Deck, null);
                Current = null;
                if (_queue.Count > 0 || _loading is not null) { _wants = true; if (_loading is null) _ = BeginAsync(); break; }
                (_played, _nudge, Rules) = (0, 0, Rules.None);
                _wants = false;
                _output.Stop();
                CurrentChanged?.Invoke();
                StateChanged?.Invoke();
                break;
        }
    }

    // ---- the voice ----

    /// <summary>Looks for a place without singing, before the change or after it, and gets a sentence ready for it.</summary>
    async void PrepareLine(MixPlan p)
    {
        (_line, _lineFor) = (null, p);
        if (!_settings.Voice || Speak is null || p.Seconds < 1) return;
        float[]? line;
        try { line = await Speak(Lines.Next(p.To.Song, _played)); }
        catch (Exception ex) { Log.Write("The DJ's voice", ex); return; }
        if (line is null || _lineFor != p) return;
        double length = line.Length / (double)Pcm.Rate + 0.9, rate = 1 - Tempo.Most;
        // Before the change
        for (double end = p.StartA - 0.3, at = end - length; at > p.StartA - 25 && at > p.From.Facts.IntroEnd; at -= 1)
            if (p.From.Facts.Sung(at - 0.3, at + length + 0.3) <= 0 && Mixer.Now is var m && m.Position(m.Main) < at - 0.5) { (_line, _lineOn, _lineAt) = (line, p.From, at); return; }
        // After it, while the new song is still playing its intro
        double over = p.StartB + (p.Beats - p.DelayB) * p.BeatA * p.RateB + 0.3;
        for (double at = over; at < over + 20; at += 1)
            if (p.To.Facts.Sung(at - 0.3, at + length / rate + 0.3) <= 0) { (_line, _lineOn, _lineAt) = (line, p.To, at); return; }
    }

    void Announce()
    {
        if (_line is null || Current is null || Mixer.Paused || Mixer.Manual) return;
        if (!_settings.Voice) { _line = null; return; }
        var m = Mixer.Now;
        if (Mixer.Song(m.Main) != _lineOn || Mixer.Mixing) return;
        double at = m.Position(m.Main);
        if (at < _lineAt) return;
        if (at < _lineAt + 0.35) Mixer.Say(_line);
        _line = null;
    }

    // ---- keeping ----

    sealed record StoredSong(string Id, string Path, string Title, string Artist, bool Locked, bool Added);
    sealed record StoredSet(string Name, DateTime Saved, List<StoredSong> Songs, DjSettings? Settings);

    string Sets => Path.Combine(_folder!, "sets");
    static string Safe(string name) { foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, ' '); name = name.Trim().TrimEnd('.'); return name.Length == 0 ? "DJ set" : name.Length > 60 ? name[..60].Trim() : name; }
    static StoredSong Store(QueueItem q) => new(q.Song.Id, q.Song.Path, q.Song.Title, q.Song.Artist, q.Locked, q.Added);

    void Write(string file, object what)
    {
        string text = JsonSerializer.Serialize(what);
        _saving = _saving.ContinueWith(_ =>
        {
            try { Directory.CreateDirectory(Path.GetDirectoryName(file)!); File.WriteAllText(file + ".new", text); File.Move(file + ".new", file, true); }
            catch (Exception ex) { Log.Write("DJ files", ex); }
        }, TaskScheduler.Default);
    }
    Task _saving = Task.CompletedTask;

    void SaveQueue() { if (_folder is not null) Write(Path.Combine(_folder, "queue.json"), new StoredSet("", DateTime.Now, [.. _queue.Select(Store)], null)); }
    void SaveHistory() { if (_folder is not null) Write(Path.Combine(_folder, "history.json"), _history); }

    void ReadHistory()
    {
        if (_folder is null) return;
        try { if (Path.Combine(_folder, "history.json") is var f && File.Exists(f)) _history.AddRange((JsonSerializer.Deserialize<List<Played>>(File.ReadAllText(f)) ?? []).Where(h => h?.Id is not null)); }
        catch (Exception ex) { Log.Write("DJ history", ex); }
    }
    public void ClearHistory() { _history.Clear(); SaveHistory(); }

    /// <summary>The queue of last time, once the library has been read.</summary>
    public void Restore()
    {
        if (_folder is null || _queue.Count > 0 || Current is not null) return;
        Bring(Path.Combine(_folder, "queue.json"), false);
        _undo.Clear();
    }

    public IReadOnlyList<string> SavedSets()
    {
        if (_folder is null || !Directory.Exists(Sets)) return [];
        return [.. new DirectoryInfo(Sets).GetFiles("*.json").OrderByDescending(f => f.LastWriteTimeUtc).Select(f => Path.GetFileNameWithoutExtension(f.Name))];
    }

    /// <summary>Keeps the songs in their order, together with the DJ's settings. The song that plays comes first.</summary>
    public string SaveSet(string name)
    {
        name = Safe(name);
        var songs = _queue.Select(q => Store(q) with { Locked = true }).ToList();
        if (Current is not null) songs.Insert(0, Store(new QueueItem(Current.Song)) with { Locked = true });
        if (_folder is not null) Write(Path.Combine(Sets, name + ".json"), new StoredSet(name, DateTime.Now, songs, _settings));
        return name;
    }

    public bool LoadSet(string name)
    {
        _saving.Wait(1000);
        return _folder is not null && Bring(Path.Combine(Sets, Safe(name) + ".json"), true);
    }
    public void DeleteSet(string name) { _saving.Wait(1000); try { File.Delete(Path.Combine(Sets, Safe(name) + ".json")); } catch (IOException ex) { Log.Write("DJ set", ex); } }

    bool Bring(string file, bool asked)
    {
        try
        {
            if (!File.Exists(file) || JsonSerializer.Deserialize<StoredSet>(File.ReadAllText(file)) is not { Songs: not null } set) return false;
            Remember();
            var found = set.Songs.Select(s => (Stored: s, Song: _library.Find(s.Id) ?? _library.FindPath(s.Path))).ToList();
            int missing = found.Count(f => f.Song is null);
            var first = Settled && _queue.Count > 0 ? _queue[0] : null;
            _queue = [.. found.Where(f => f.Song is not null && f.Song.Id != Current?.Song.Id && f.Song.Id != first?.Song.Id).Select(f => new QueueItem(f.Song!) { Locked = f.Stored.Locked, Added = f.Stored.Added })];
            if (first is not null) _queue.Insert(0, first);
            if (asked) Rules = Rules.None;
            if (asked && set.Settings is { } s)
            {
                s.Clamp();
                (_settings.Mode, _settings.Mood, _settings.Plan, _settings.Transition, _settings.Beats, _settings.Adventure, _settings.Highlights) = (s.Mode, s.Mood, s.Plan, s.Transition, s.Beats, s.Adventure, s.Highlights);
            }
            Arrange(fresh: true);
            if (asked && missing > 0) Note?.Invoke(missing == 1 ? "One song of this set is not in your folders any more." : $"{missing} songs of this set are not in your folders any more.");
            return true;
        }
        catch (Exception ex) { Log.Write("DJ set", ex); return false; }
    }

    public void Dispose()
    {
        if (_closed) return;
        SaveQueue();
        Stop();
        _closed = true;
        _library.Scanned -= OnScanned;
        _output.Dispose();
        _saving.Wait(1500);
    }
}

/// <summary>What the voice says.</summary>
static class Lines
{
    static readonly string[] With = ["Coming up: {0}, by {1}.", "Next, {1}, with {0}.", "Up next: {0}, by {1}.", "And now, {0}, from {1}."];
    static readonly string[] Without = ["Coming up: {0}.", "Up next: {0}."];
    public static string Next(DjSong s, int n) => s.Artist.Length > 0 ? string.Format(With[n % With.Length], Short(s.Title), Short(s.Artist)) : string.Format(Without[n % Without.Length], Short(s.Title));
    /// <summary>Without "(Remastered 2011)" and the like.</summary>
    static string Short(string s) { int i = s.IndexOfAny(['(', '[']); if (i > 2) s = s[..i]; i = s.IndexOf(" - ", StringComparison.Ordinal); return (i > 2 ? s[..i] : s).Trim(); }
}
