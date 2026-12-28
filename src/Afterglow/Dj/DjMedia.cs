using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Afterglow.Core;
using Afterglow.Services;

namespace Afterglow.Dj;

/// <summary>The DJ's songs, in the shape that the lyrics, the light and all the pictures already know.</summary>
public sealed class DjMedia : MediaSource
{
    readonly DjPlayer _dj;
    volatile MixPlan? _plan;
    Track? _coming;

    public DjMedia(DjPlayer dj)
    {
        _dj = dj;
        Volume = new Level(dj);
        dj.MixStarted += plan =>
        {
            (_plan, _coming, _tail) = (plan, plan.To.Song.Track, null);
            RaiseBlend();
            SetArt(plan.To.Art);
        };
        dj.CurrentChanged += () =>
        {
            _coming = null;
            // A song that ran out has no transition any more.
            if (!dj.Mixing) End();
            var now = dj.Current;
            SetTrack(now?.Song.Track);
            SetDuration(now?.Pcm.Seconds ?? 0);
            if (now is not null && now.Art != Art) SetArt(now.Art);
            SetCanSeek(now is not null);
            State();
        };
        dj.MixEnded += () =>
        {
            _coming = null;
            End();
            // The user went back to the first song.
            if (dj.Current is { } now && now.Art != Art) SetArt(now.Art);
        };
        dj.StateChanged += State;
    }

    /// <summary>A cut is over before the pictures are, so they get a moment to finish.</summary>
    void End()
    {
        double at = Blend ?? 1;
        _plan = null;
        _tail = at < 0.97 ? new Tail(at, Now()) : null;
    }
    sealed record Tail(double From, double At);
    volatile Tail? _tail;
    const double TailTime = 1.6;

    void State() => SetPlaying(_dj.Current is not null && (_dj.Playing || _dj.Previewing));

    public override double Position => _dj.Position;
    public override bool OwnPlayer => true;
    public override Track? Coming => _coming;

    /// <summary>Moves on with each beat rather than evenly, and is half way when the new song takes over.</summary>
    public override double? Blend
    {
        get
        {
            if (_plan is not { } p) return _tail is { } end && (Now() - end.At) / TailTime is var t and < 1 ? end.From + (1 - end.From) * (1 - (1 - t) * (1 - t)) : null;
            var m = _dj.Audible;
            if (p.ByUser) return _dj.Mixer.Song(1) == p.To ? m.Cross : 1 - m.Cross;
            if (m.Plan != p) return m.Main >= 0 && _dj.Mixer.Song(m.Main) == p.To ? 1 : 0;
            if (m.Beats < 0) return 0;
            double whole = Math.Floor(m.Beats), rest = m.Beats - whole, beat = whole + 1 - Math.Pow(1 - rest, 3), main = Math.Clamp(p.Main, 0.01, p.Beats - 0.01);
            return Math.Clamp(beat < main ? 0.5 * beat / main : 0.5 + 0.5 * (beat - main) / (p.Beats - main), 0, 1);
        }
    }

    public override UpNext? Next_
    {
        get
        {
            if (_dj.Current is null || _dj.Previewing) return null;
            if (_plan is { } p) return _coming is { } c ? new UpNext(c.Title, c.Artist, p.To.Art?.Image, 0) : null;
            if (_dj.NextUp is not { } next || _dj.Mixer.Armed is not { ByUser: false } plan || plan.To != next) return null;
            var m = _dj.Audible;
            double left = (plan.StartA - m.Position(_dj.CurrentDeck)) / Math.Max(0.5, m.Rate(_dj.CurrentDeck));
            return new UpNext(next.Song.Title, next.Song.Artist, next.Art?.Image, Math.Max(0, left));
        }
    }

    protected override void SeekTo(double seconds) => _dj.Seek(seconds);
    public override Volume Volume { get; }
    public override Task StartAsync() => Task.CompletedTask;
    public override void PlayPause() => _dj.PlayPause();
    public override void Next() => _dj.Skip();
    public override void Previous() => _dj.Previous();

    sealed class Level : Volume
    {
        readonly DjPlayer _dj;
        public Level(DjPlayer dj) { _dj = dj; Refresh(); }
        public override void Refresh() => Report(_dj.Volume, true);
        public override void Set(double level) { _dj.Volume = level; Refresh(); }
    }
}

/// <summary>
/// The one source that the whole app listens to: the DJ while a set plays, and otherwise whatever player is heard. While DJ Mode is on, a
/// song that changes elsewhere, such as in Spotify, gets the same transition of the pictures. Its sound is never touched.
/// </summary>
public sealed class MediaSwitch : MediaSource
{
    /// <summary>How long the pictures take when another player changes the song.</summary>
    const double Pictures = 3.2;
    readonly VolumeSwitch _volume;
    double _since = double.NegativeInfinity;
    string? _key;
    bool _fresh;

    public MediaSource Inner { get; private set; }
    /// <summary>DJ Mode is on.</summary>
    public bool Mode { get => _mode; set { if (_mode == value) return; _mode = value; if (!value) _since = double.NegativeInfinity; } }
    bool _mode;

    public MediaSwitch(MediaSource first)
    {
        Inner = first;
        _volume = new VolumeSwitch(first.Volume);
        Attach();
    }

    void Attach()
    {
        Inner.TrackChanged += OnTrack;
        Inner.ArtChanged += OnArt;
        Inner.ArtSettled += OnSettled;
        Inner.StateChanged += OnState;
        Inner.DurationChanged += OnDuration;
        Inner.BlendStarted += RaiseBlend;
    }

    public void To(MediaSource next)
    {
        if (next == Inner) return;
        Inner.TrackChanged -= OnTrack;
        Inner.ArtChanged -= OnArt;
        Inner.ArtSettled -= OnSettled;
        Inner.StateChanged -= OnState;
        Inner.DurationChanged -= OnDuration;
        Inner.BlendStarted -= RaiseBlend;
        Inner = next;
        Attach();
        _volume.To(next.Volume);
        OnTrack();
        OnDuration();
        OnArt();
        _fresh = false;
        OnState();
    }

    void OnTrack()
    {
        string? key = Inner.Track?.Key;
        if (Mode && !Inner.OwnPlayer && key is not null && _key is not null && key != _key) { _since = Now(); RaiseBlend(); }
        _key = key;
        SetTrack(Inner.Track);
    }
    void OnArt() { _fresh = Inner.Art is not null; SetArt(Inner.Art); }
    void OnSettled() { if (_fresh) _fresh = false; else KeepArt(); }
    void OnState() { SetCanSeek(Inner.CanSeek); SetPlaying(Inner.IsPlaying); }
    void OnDuration() => SetDuration(Inner.Duration);

    public override double Position => Inner.Position;
    public override bool OwnPlayer => Inner.OwnPlayer;
    public override Track? Coming => Inner.Coming;
    public override UpNext? Next_ => Inner.Next_;
    public override bool KeepsCard => Mode;
    public override double? Blend => Inner.OwnPlayer ? Inner.Blend : (Now() - _since) / Pictures is var t and >= 0 and < 1 ? t : null;
    public override bool Guessing => Inner.Guessing;
    public override void Expect(string title, string artist, BitmapSource? cover, IReadOnlyList<string>? passing = null) => Inner.Expect(title, artist, cover, passing);
    public override void Unexpect() => Inner.Unexpect();
    protected override void SeekTo(double seconds) => Inner.JumpTo(seconds);
    public override Volume Volume => _volume;
    public override Task StartAsync() => Inner.StartAsync();
    public override void PlayPause() => Inner.PlayPause();
    public override void Next() => Inner.Next();
    public override void Previous() => Inner.Previous();
    public override void Reconnect() => Inner.Reconnect();

    sealed class VolumeSwitch : Volume
    {
        Volume _inner;
        public VolumeSwitch(Volume inner) { _inner = inner; inner.Changed += Show; Show(); }
        void Show() => Report(_inner.Level, _inner.OnlyApp);
        public void To(Volume next) { _inner.Changed -= Show; _inner = next; next.Changed += Show; next.Refresh(); Show(); }
        public override void Refresh() { _inner.Refresh(); Show(); }
        public override void Set(double level) { _inner.Set(level); Show(); }
    }
}
