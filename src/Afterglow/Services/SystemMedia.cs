using System.IO;
using System.Windows.Threading;
using Afterglow.Core;
using Windows.Media.Control;
using Windows.Storage.Streams;
using Manager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using Status = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

namespace Afterglow.Services;

/// <summary>Reads the current song from the Windows media controls, whatever player it comes from.</summary>
public sealed class SystemMedia : MediaSource
{
    readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    readonly DispatcherTimer _poll;
    Manager? _manager;
    Session? _session;
    (TimeSpan Pos, DateTimeOffset At) _timeline;
    double _timelineSeen = double.NegativeInfinity;
    byte[]? _artBytes;
    /// <summary>What was made from those bytes.</summary>
    Artwork? _real;
    /// <summary>The cover shown is the small one of a guess.</summary>
    bool _smallArt;
    readonly SongGuess _guess = new(Now);
    int _artRequest;
    bool _refreshing, _again;
    /// <summary>A player that says it can seek, but refused.</summary>
    string? _refusesSeek;

    public override Volume Volume { get; }

    public SystemMedia()
    {
        Volume = new SystemVolume(() => _session?.SourceAppUserModelId);
        // Events do nearly all the work. The slow poll covers players that forget to send
        // them, and connections that go quiet after sleep.
        _poll = new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Background, (_, _) => Refresh(), _ui);
    }

    public override async Task StartAsync()
    {
        try
        {
            _manager = await Manager.RequestAsync();
            _manager.CurrentSessionChanged += OnManager;
            _manager.SessionsChanged += OnManager;
        }
        catch (Exception ex) { Log.Write("Media controls", ex); }
        _poll.Start();
        Refresh();
    }

    public override async void Reconnect()
    {
        try
        {
            if (_manager is not null)
            {
                _manager.CurrentSessionChanged -= OnManager;
                _manager.SessionsChanged -= OnManager;
            }
            Attach(null);
            _timeline = default;
            _manager = await Manager.RequestAsync();
            _manager.CurrentSessionChanged += OnManager;
            _manager.SessionsChanged += OnManager;
        }
        catch (Exception ex) { Log.Write("Media reconnect", ex); }
        Refresh();
    }

    public override async Task<bool> PlayAsync(string app)
    {
        try
        {
            var player = _manager?.GetSessions().FirstOrDefault(s => s.SourceAppUserModelId.Contains(app, StringComparison.OrdinalIgnoreCase));
            return player is not null && (StatusOf(player) == Status.Playing || await player.TryPlayAsync());
        }
        catch (Exception ex) { Log.Write("Pressing Play", ex); return false; }
    }

    public override async Task<bool> PauseAsync(string app)
    {
        try
        {
            var player = _manager?.GetSessions().FirstOrDefault(s => s.SourceAppUserModelId.Contains(app, StringComparison.OrdinalIgnoreCase));
            return player is not null && (StatusOf(player) != Status.Playing || await player.TryPauseAsync());
        }
        catch (Exception ex) { Log.Write("Pressing Pause", ex); return false; }
    }

    void OnManager(Manager sender, object args) => _ui.BeginInvoke(Refresh);
    void OnProperties(Session s, MediaPropertiesChangedEventArgs e) => _ui.BeginInvoke(Refresh);
    void OnPlayback(Session s, PlaybackInfoChangedEventArgs e) => _ui.BeginInvoke(Refresh);
    void OnTimeline(Session s, TimelinePropertiesChangedEventArgs e) => _ui.BeginInvoke(() => { if (s == _session && !Guessing) ReadTimeline(); });

    public override bool Guessing => _guess.Song is not null;

    public override void Expect(string title, string artist, System.Windows.Media.Imaging.BitmapSource? cover, IReadOnlyList<string>? passing = null)
    {
        // Without a player there is nothing that could confirm it.
        if (Track is not { } now || _session is null) return;
        var song = new Track(title.Trim(), artist.Trim(), "", now.AppId);
        if (song.Key == now.Key) return;
        _guess.Start(song, now, passing);
        _artRequest++;                                    // a cover that is still on its way belongs to the song before
        Clock.Reset();
        SetTrack(song);
        if (cover is null) return;
        _smallArt = true;
        SetArt(ArtworkLoader.FromBitmap(cover));
    }

    public override void Unexpect()
    {
        if (!Guessing) return;
        _guess.Stop();
        Refresh();
    }

    void Attach(Session? next)
    {
        if (_session is not null)
        {
            _session.MediaPropertiesChanged -= OnProperties;
            _session.PlaybackInfoChanged -= OnPlayback;
            _session.TimelinePropertiesChanged -= OnTimeline;
        }
        _session = next;
        if (next is not null)
        {
            next.MediaPropertiesChanged += OnProperties;
            next.PlaybackInfoChanged += OnPlayback;
            next.TimelinePropertiesChanged += OnTimeline;
        }
    }

    static Status StatusOf(Session s)
    {
        try { return s.GetPlaybackInfo()?.PlaybackStatus ?? Status.Closed; }
        catch { return Status.Closed; }
    }

    bool SeeksIn(Session s)
    {
        try { return s.SourceAppUserModelId != _refusesSeek && s.GetPlaybackInfo()?.Controls?.IsPlaybackPositionEnabled == true; }
        catch { return false; }
    }

    /// <summary>Stay with a playing session; otherwise prefer whichever one is playing.</summary>
    Session? Pick()
    {
        if (_manager is null) return null;
        var current = _manager.GetCurrentSession();
        if (current is not null && StatusOf(current) == Status.Playing) return current;
        return _manager.GetSessions().FirstOrDefault(s => StatusOf(s) == Status.Playing) ?? current;
    }

    async void Refresh()
    {
        if (_refreshing) { _again = true; return; }
        _refreshing = true;
        try
        {
            do { _again = false; await RefreshOnce(); } while (_again);
        }
        catch (Exception ex) { Log.Write("Media refresh", ex); }
        finally { _refreshing = false; }
    }

    async Task RefreshOnce()
    {
        Watchdog.Doing = "asking Windows what plays";
        var pick = Pick();
        if (pick is null)
        {
            _guess.Stop();
            Attach(null);
            _timeline = default;
            SetPlaying(false);
            SetCanSeek(false);
            if (Track is not null)
            {
                _artRequest++;
                _artBytes = null;
                SetTrack(null);
                SetArt(null);
            }
            return;
        }
        if (_session?.SourceAppUserModelId != pick.SourceAppUserModelId)
        {
            Attach(pick);
            _timeline = default;
        }

        var status = StatusOf(pick);
        // "Changing" appears briefly between songs; keep the last state so nothing flickers.
        if (status != Status.Changing) SetPlaying(status == Status.Playing);
        SetCanSeek(SeeksIn(pick));

        GlobalSystemMediaTransportControlsSessionMediaProperties? props = null;
        try { props = await pick.TryGetMediaPropertiesAsync(); }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or IOException or UnauthorizedAccessException) { }

        if (props is not null && !string.IsNullOrWhiteSpace(props.Title))
        {
            var artist = string.IsNullOrWhiteSpace(props.Artist) ? props.AlbumArtist : props.Artist;
            var track = new Track(props.Title.Trim(), (artist ?? "").Trim(), (props.AlbumTitle ?? "").Trim(), pick.SourceAppUserModelId);
            var answer = _guess.Hear(track);
            if (answer == SongGuess.Answer.Old) return;
            bool newSong = track.Key != Track?.Key || track.AppId != Track.AppId;
            if (answer == SongGuess.Answer.Right)
            {
                // It has been shown for a moment, but it begins only now.
                Clock.Reset();
                SkipOldTimeline();
                SetTrack(track);
            }
            else if (newSong)
            {
                // Some players announce the song before its new position. Until that arrives, start at zero.
                bool first = Track is null;
                bool freshTimeline = Now() - _timelineSeen < 1.0;
                if (!first && !freshTimeline) Clock.Reset();
                SetTrack(track);
            }
            else if (track != Track) SetTrack(track);     // e.g. the album name turned up late
            LoadArt(props.Thumbnail, track, newSong);
        }
        ReadTimeline();
    }

    /// <summary>The last word on the song before can be waiting here, with its position near the end.</summary>
    void SkipOldTimeline()
    {
        try
        {
            var t = _session?.GetTimelineProperties();
            if (t is not null && (t.Position - t.StartTime).TotalSeconds > 8 && Math.Abs((t.EndTime - t.StartTime).TotalSeconds - Duration) < 0.5) _timeline = (t.Position, t.LastUpdatedTime);
        }
        catch (Exception ex) { Log.Write("Timeline", ex); }
    }

    void ReadTimeline()
    {
        try
        {
            var t = _session?.GetTimelineProperties();
            if (t is null) return;
            SetDuration(Math.Max(0, (t.EndTime - t.StartTime).TotalSeconds));

            // The same report can be read many times; only a new one says anything about position.
            var stamp = (t.Position, t.LastUpdatedTime);
            if (stamp == _timeline) return;
            _timeline = stamp;
            _timelineSeen = Now();

            double rate = _session!.GetPlaybackInfo()?.PlaybackRate ?? 1;
            if (rate <= 0) rate = 1;
            double pos = (t.Position - t.StartTime).TotalSeconds;
            double age = (DateTimeOffset.UtcNow - t.LastUpdatedTime).TotalSeconds;
            if (IsPlaying && age > 0 && (Duration > 0 ? pos + age * rate <= Duration + 1 : age < 5)) pos += age * rate;
            Clock.Report(pos, rate);
        }
        catch (Exception ex) { Log.Write("Timeline", ex); }
    }

    /// <summary>Art often arrives after the title, or is replaced a moment later, so compare the bytes.</summary>
    async void LoadArt(IRandomAccessStreamReference? thumbnail, Track track, bool newSong)
    {
        int request = ++_artRequest;
        byte[]? bytes = null;
        try
        {
            if (thumbnail is not null)
            {
                using var stream = await thumbnail.OpenReadAsync();
                using var memory = new MemoryStream();
                await stream.AsStreamForRead().CopyToAsync(memory);
                bytes = memory.ToArray();
            }
        }
        catch { /* the player withdrew it; the next refresh will try again */ }
        if (request != _artRequest) return;

        if (bytes is null || bytes.Length == 0)
        {
            if (!newSong) return;
            await Task.Delay(1200);                        // give late art a chance before clearing the old one
            if (request == _artRequest) { (_artBytes, _real, _smallArt) = (null, null, false); if (Art is not null) SetArt(null); }
            return;
        }
        if (_artBytes is not null && bytes.AsSpan().SequenceEqual(_artBytes))
        {
            // Either a song of the same album, or the player has not brought the new cover yet.
            await Task.Delay(_smallArt ? 1000 : 350);
            if (request != _artRequest) return;
            if (_smallArt && _real is not null) { _smallArt = false; SetArt(_real); } else KeepArt();
            return;
        }
        bool spotify = track.AppId.Contains("spotify", StringComparison.OrdinalIgnoreCase);
        var art = await Task.Run(() => ArtworkLoader.Load(bytes, spotify));
        if (request != _artRequest || art is null) return;
        (_artBytes, _real, _smallArt) = (bytes, art, false);
        SetArt(art);
    }

    async void Send(Func<Session, Windows.Foundation.IAsyncOperation<bool>> command)
    {
        try { if (_session is not null) await command(_session); }
        catch (Exception ex) { Log.Write("Media command", ex); }
    }

    protected override async void SeekTo(double seconds)
    {
        if (_session is not { } s) return;
        double before = Position;
        // Move at once; the player's own report follows a moment later.
        Clock.Reset(seconds);
        bool done = false;
        try { done = await s.TryChangePlaybackPositionAsync((s.GetTimelineProperties().StartTime + TimeSpan.FromSeconds(seconds)).Ticks); }
        catch (Exception ex) { Log.Write("Seek", ex); }
        if (done || s != _session) return;
        _refusesSeek = s.SourceAppUserModelId;
        Clock.Reset(before);
        SetCanSeek(false);
    }

    public override void PlayPause() => Send(s => s.TryTogglePlayPauseAsync());
    public override void Next() => Send(s => s.TrySkipNextAsync());
    public override void Previous() => Send(s => s.TrySkipPreviousAsync());
}
