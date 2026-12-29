using Afterglow.Services;

namespace Afterglow.Dj;

/// <summary>
/// DJ Mode as a whole: the library, the player and what the rest of the app hears of them. It is only put together when the mode is
/// used for the first time. Another player, such as Spotify, is never mixed with it: either that one plays, or the DJ.
/// </summary>
public sealed class DjMode(Settings settings, MediaSwitch media, MediaSource system, LyricsService? words, Func<IOutput> output, string? folder) : IDisposable
{
    Library? _library;
    DjPlayer? _player;
    DjMedia? _media;
    bool _systemPlays;

    /// <summary>Null until the mode has been on.</summary>
    public DjPlayer? Player => _player;
    public Library? Library => _library;
    public DjSettings Settings => settings.Dj;
    internal MediaSource System => system;
    public bool On { get; private set; }
    public SmartAi Ai { get; internal set; } = new(folder);
    /// <summary>The random DJ for Spotify.</summary>
    public SpotifyDj? Spotify { get; internal set; }
    /// <summary>The DJ for Spotify that works with links and Windows' media controls only.</summary>
    public SpotifyDeck? Deck { get; internal set; }
    /// <summary>For whatever plays now, also in the middle of a change.</summary>
    public void PlayPause() => media.PlayPause();
    /// <summary>The library has been read.</summary>
    public Task Opened { get; private set; } = Task.CompletedTask;
    /// <summary>The player that is heard instead of the DJ, or null.</summary>
    public string? Other => system.IsPlaying && system.Track is { } t ? t.AppId.Contains("spotify", StringComparison.OrdinalIgnoreCase) ? "Spotify" : "Another player" : null;
    /// <summary>Switched on or off, or another player has started or stopped.</summary>
    public event Action? Changed;
    public event Action<string>? Note;

    public void Turn(bool on)
    {
        if (on == On) return;
        On = media.Mode = on;
        if (on && _player is null) Build();
        if (!on) { _player!.Pause(); Spotify?.Leave(); Deck?.Leave(); }
        Choose();
        Changed?.Invoke();
    }

    void Build()
    {
        _library = new Library(folder, words);
        _player = new DjPlayer(_library, settings.Dj, output(), folder) { Free = () => !system.IsPlaying, MakeRoom = QuietAsync };
        _player.Speak = Voice.SayAsync;
        _media = new DjMedia(_player);
        _player.StateChanged += () => { if (_player.Playing) Deck?.Leave(); };
        _player.StateChanged += Choose;
        _player.CurrentChanged += Choose;
        _player.Note += t => Note?.Invoke(t);
        _systemPlays = system.IsPlaying;
        system.StateChanged += OnSystem;
        system.TrackChanged += OnSystem;
        async Task Open() { await _library.OpenAsync(); _player.Restore(); }
        Opened = Open();
    }

    void OnSystem()
    {
        bool plays = system.IsPlaying, began = plays && !_systemPlays;
        _systemPlays = plays;
        if (began && _player is { Playing: true } or { Previewing: true })
        {
            _player.Pause();
            Note?.Invoke($"{Other ?? "Another player"} has started, so the DJ has paused. The two are never mixed.");
        }
        Choose();
        if (On) Changed?.Invoke();
    }

    /// <summary>The user has pressed Play here, so the other player gets the same as from its own pause button.</summary>
    async Task<bool> QuietAsync()
    {
        if (!system.IsPlaying) return true;
        string who = Other ?? "The other player";
        system.PlayPause();
        for (int i = 0; i < 30 && system.IsPlaying; i++) await Task.Delay(100);
        if (system.IsPlaying) Note?.Invoke($"{who} is still playing. Pause it first, because the DJ never plays over another player.");
        return !system.IsPlaying;
    }

    /// <summary>A wish in words. Whatever happens, the music goes on and the offline DJ stays in charge.</summary>
    /// <returns>What to tell the user.</returns>
    public async Task<string> AskAsync(string wish)
    {
        if (_player is not { } p || _library is not { } lib) return "";
        string Here() => Wishes.Do(wish, p, lib, settings.Dj, settings.Update);
        if (!settings.Dj.SmartAi || !Ai.HasKey) return Here();
        var got = await Ai.AskAsync(wish, p.Current?.Song, p.Queue.Select(q => q.Song), lib.Songs);
        if (got.Problem is null && got.Songs.Count > 0) { p.SetOrder(got.Songs); return got.Note.Length > 0 ? got.Note : "Done."; }
        if (got.Problem is null) return got.Note.Length > 0 ? got.Note : "Nothing in your library fits that better.";
        return got.Problem + " So the DJ on this PC took over. " + Here();
    }

    void Choose()
    {
        bool dj = On && _player is { Current: not null } p && (p.Playing || p.Previewing || !system.IsPlaying);
        media.To(dj ? _media! : system);
    }

    public void Dispose()
    {
        Ai.Dispose();
        if (_player is null) return;
        system.StateChanged -= OnSystem;
        system.TrackChanged -= OnSystem;
        media.To(system);
        _player.Dispose();
        _library!.Close();
    }
}
