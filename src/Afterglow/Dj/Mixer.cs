using Afterglow.Core;
using Afterglow.Services;

namespace Afterglow.Dj;

/// <summary>A song that is ready to be played.</summary>
public sealed class LoadedSong(DjSong song, Pcm pcm, SongFacts facts)
{
    /// <summary>All songs are brought to this loudness, in LUFS.</summary>
    const double Aim = -14;

    public DjSong Song { get; } = song;
    public Pcm Pcm { get; } = pcm;
    public SongFacts Facts { get; set; } = facts;
    public Artwork? Art { get; set; }
    /// <summary>Synced lyrics as they were found, and ready for the screen.</summary>
    public string? Lrc { get; set; }
    public LyricsTimeline? Lyrics { get; set; }
    /// <summary>The words have been looked for, whether there are any or not.</summary>
    public bool Asked { get; set; }
    public byte[]? Detail { get; set; }
    /// <summary>A quiet song is turned up only as far as its peaks allow, with a little left for the limiter.</summary>
    public float Gain => (float)Math.Min(Math.Pow(10, Math.Clamp(Aim - Facts.Loudness, -14, 10) / 20), 1.35 / Math.Max(0.05, Facts.Peak));
    public double End => Math.Min(Pcm.Seconds, Facts.End);
}

/// <summary>What has just been heard from the mixer.</summary>
public enum MixEventKind { TransitionStarted, HandedOver, TransitionEnded, SongEnded }
/// <param name="Frame">When, in samples since the mixer began.</param>
public readonly record struct MixEvent(long Frame, MixEventKind Kind, int Deck, MixPlan? Plan);

/// <summary>The state of the mixer at one moment, for the screen.</summary>
/// <param name="Beats">How far into the transition, in beats, or -1.</param>
public readonly record struct MixMoment(long Frame, double PosA, double PosB, double RateA, double RateB, bool PlayingA, bool PlayingB, int Main, double Cross, Knobs A, Knobs B, double Beats, MixPlan? Plan, float LevelA, float LevelB, bool Paused)
{
    public double Position(int deck) => deck == 0 ? PosA : PosB;
    public double Rate(int deck) => deck == 0 ? RateA : RateB;
    public bool Playing(int deck) => deck == 0 ? PlayingA : PlayingB;
    public Knobs Of(int deck) => deck == 0 ? A : B;
}

/// <summary>
/// Two decks and the desk between them. It only turns songs into samples when it is asked to, so it plays through speakers as well as
/// into memory. Everything that has to happen on the beat is decided here, to the sample.
/// </summary>
public sealed class Mixer
{
    /// <summary>The controls move in steps this small, evened out in between.</summary>
    public const int Chunk = 128;
    /// <summary>How quickly a song goes back to its own speed: 1% in about four seconds.</summary>
    const double Return = 0.0025;

    readonly object _gate = new();
    readonly Deck[] _decks = [new(), new()];
    readonly Limiter _limiter = new();
    readonly Queue<MixEvent> _events = [];
    readonly MixMoment[] _past = new MixMoment[2048];
    long _frame;
    int _main;
    MixPlan? _plan;
    bool _mixing, _handed, _started, _paused;
    double _beats, _beatA, _beatB, _open = 1, _volume = 1, _volumeNow = 1;
    /// <summary>A transition that has to be over quickly: what is left of it, 1 to 0.</summary>
    double _rush = -1, _rushStep;
    Knobs _rushA, _rushB; double _rushCross;

    // The user's hands on the desk
    bool _manual;
    double _userCross, _cross;
    readonly Knobs[] _user = [Knobs.Open, Knobs.Open], _knobs = [Knobs.Open, Knobs.Open];
    double _back;                                                       // 1 to 0 while the AI takes over again

    // The voice between songs
    float[]? _voice; int _voiceAt; double _duck = 1;

    /// <summary>The deck of the song that counts as the current one.</summary>
    public int Main { get { lock (_gate) return _main; } }
    public bool Mixing { get { lock (_gate) return _mixing; } }
    public bool Paused { get { lock (_gate) return _paused; } set { lock (_gate) _paused = value; } }
    public bool Manual { get { lock (_gate) return _manual; } }
    public MixPlan? Armed { get { lock (_gate) return _mixing ? null : _plan; } }
    public MixPlan? Running { get { lock (_gate) return _mixing ? _plan : null; } }
    public long Frame { get { lock (_gate) return _frame; } }
    public double Volume { get { lock (_gate) return _volume; } set { lock (_gate) _volume = Math.Clamp(value, 0, 1); } }
    public bool Speaking { get { lock (_gate) return _voice is not null; } }

    public LoadedSong? Song(int deck) { lock (_gate) return _decks[deck].Song; }
    public bool Sounds(int deck) { lock (_gate) return _decks[deck].Sounds; }

    // ---- what the player asks for ----

    /// <summary>Puts a song on a deck that is not in use.</summary>
    public void Load(int deck, LoadedSong? song)
    {
        lock (_gate)
        {
            if (deck != _main && _plan is not null && !_mixing) _plan = null;
            _decks[deck].Load(song);
            _decks[deck].DropEcho();
            if (song is not null) _decks[deck].Seek(song.Facts.Start);
        }
    }

    /// <summary>Starts the first song of a set.</summary>
    public void Start(int deck, double at)
    {
        lock (_gate)
        {
            (_main, _plan, _mixing, _rush, _paused) = (deck, null, false, -1, false);
            var d = _decks[deck];
            d.Seek(at);
            d.Playing = true;
            for (int i = 0; i < 2; i++) _knobs[i] = Knobs.Open;
            _cross = deck;
            if (_manual) _userCross = deck;
            d.Set(Knobs.Open, 1);
            _events.Enqueue(new(_frame, MixEventKind.HandedOver, deck, null));
        }
    }

    /// <summary>The speed of the song that plays, at once.</summary>
    internal void SetRate(double rate) { lock (_gate) { var d = _decks[_main]; d.Rate = d.RateGoal = Math.Clamp(rate, 1 - Tempo.Most, 1 + Tempo.Most); } }

    /// <summary>The next transition. It begins by itself when the song gets there.</summary>
    public bool Arm(MixPlan? plan)
    {
        lock (_gate)
        {
            if (_mixing) return false;
            if (plan is not null && (_decks[1 - _main].Song != plan.To || _decks[_main].Song != plan.From || _decks[1 - _main].Playing || _decks[1 - _main].Done)) return false;
            _plan = plan;
            if (plan is not null) _decks[1 - _main].Seek(plan.StartB);
            var a = _decks[_main];
            if (plan is null || plan.RateA == 1) (a.RateGoal, a.RateStep) = (1, Return);
            return true;
        }
    }

    /// <summary>Ends a transition within a moment, for someone who does not want to wait.</summary>
    public void Rush(double seconds = 0.35) { lock (_gate) if (_mixing) BeginRush(seconds); }

    void BeginRush(double seconds)
    {
        if (_rush >= 0) return;
        (_rush, _rushStep, _rushCross) = (1, 1 / Math.Max(0.02, seconds), _cross);
        (_rushA, _rushB) = (_knobs[_main0], _knobs[1 - _main0]);
        if (!_started) StartB();
    }

    public void Seek(double seconds)
    {
        lock (_gate)
        {
            var d = _decks[_main];
            if (_mixing || d.Song is null) return;
            d.Seek(Math.Clamp(seconds, 0, Math.Max(0, d.Song.Pcm.Seconds - 0.5)), true);
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            (_plan, _mixing, _rush, _voice) = (null, false, -1, null);
            foreach (var d in _decks) { d.Load(null); d.DropEcho(); }
        }
    }

    /// <summary>Something to say. The music goes down while it is heard.</summary>
    public void Say(float[] mono) { lock (_gate) (_voice, _voiceAt) = (mono, 0); }

    // ---- the user's hands ----

    void Grab()
    {
        if (_manual) return;
        (_manual, _userCross, _user[0], _user[1], _back) = (true, _cross, _knobs[0], _knobs[1], 0);
    }

    /// <summary>The user moves the crossfader: 0 is all deck A, 1 all deck B.</summary>
    public void SetCross(double value) { lock (_gate) { Grab(); _userCross = Math.Clamp(value, 0, 1); _moved = true; } }
    public void SetKnobs(int deck, Func<Knobs, Knobs> change) { lock (_gate) { Grab(); _user[deck] = change(_user[deck]); } }
    /// <summary>Gives control back; the controls glide to where they should be.</summary>
    public void HandBack()
    {
        lock (_gate)
        {
            if (!_manual) return;
            _manual = false;
            // A change that the user began, or that should have been over by now, is brought to its end from where it is.
            if (_mixing && (_plan!.ByUser || _beats >= _plan.Beats - 1)) { _back = 0; BeginRush(_started ? 4 * _plan.BeatA : 0.3); }
            else { _back = 1; if (_plan is { ByUser: true }) _plan = null; }
        }
    }

    // ---- for the screen ----

    public MixMoment Now { get { lock (_gate) return Snap(); } }

    /// <summary>What was heard at an earlier sample.</summary>
    public MixMoment At(long frame)
    {
        lock (_gate)
        {
            long newest = _frame / Chunk - 1;
            long i = Math.Clamp(frame / Chunk, Math.Max(0, newest - _past.Length + 2), Math.Max(0, newest));
            if (newest < 0) return Snap();
            var m = _past[i % _past.Length];
            // Between two entries the songs simply go on.
            double dt = Math.Clamp(frame - m.Frame, 0, Chunk * 4) / (double)Pcm.Rate;
            return m.Paused ? m : m with { PosA = m.PosA + (m.PlayingA ? dt * m.RateA : 0), PosB = m.PosB + (m.PlayingB ? dt * m.RateB : 0) };
        }
    }

    public bool Next(long until, out MixEvent e)
    {
        lock (_gate)
        {
            if (_events.TryPeek(out e) && e.Frame <= until) { _events.Dequeue(); return true; }
            e = default;
            return false;
        }
    }

    MixMoment Snap() => new(_frame, _decks[0].Position, _decks[1].Position, _decks[0].Rate, _decks[1].Rate, _decks[0].Playing, _decks[1].Playing, _main, _cross, _knobs[0], _knobs[1], _mixing ? _beats : -1, _plan, _decks[0].Level, _decks[1].Level, _paused);

    // ---- the sound ----

    /// <summary>Fills a buffer with the next samples, left and right in turn.</summary>
    public void Render(Span<float> into)
    {
        into.Clear();
        for (int at = 0; at < into.Length;)
        {
            // A short piece at a time, so that whoever wants to change something never waits.
            int n = Math.Min(Chunk - (int)(_frame % Chunk), (into.Length - at) / 2);
            lock (_gate) Piece(into.Slice(at, n * 2), n);
            at += n * 2;
        }
    }

    /// <summary>The deck that the running transition leaves.</summary>
    int _main0;

    void Piece(Span<float> b, int n)
    {
        double sec = (double)n / Pcm.Rate;
        if (_frame % Chunk == 0) _past[_frame / Chunk % _past.Length] = Snap();
        if (_paused && _open <= 0)
        {
            _frame += n;
            return;
        }
        // On the beat, to the sample: the piece ends where something begins.
        if (_plan is { } p && !_mixing && (!_manual || p.ByUser) && _decks[_main] is { Playing: true } a)
        {
            double left = (p.StartA - a.Position) * Pcm.Rate / a.Rate;
            if (left <= 0.5) Begin(p);
            else if (left < n) { int first = (int)Math.Round(left); if (first > 0 && first < n) { Piece(b[..(first * 2)], first); Piece(b[(first * 2)..], n - first); return; } }
        }
        if (_mixing && !_started && _rush < 0)
        {
            double left = (_plan!.DelayB - _beats) * BeatFrames;
            if (left <= 0.5) StartB();
            else if (left < n) { int first = (int)Math.Round(left); if (first > 0 && first < n) { Piece(b[..(first * 2)], first); Piece(b[(first * 2)..], n - first); return; } }
        }

        Speeds(sec);
        Controls(sec);
        double pauseTo = _paused ? 0 : 1, gate0 = _open;
        _open = _open < pauseTo ? Math.Min(1, _open + sec / 0.03) : Math.Max(pauseTo, _open - sec / 0.03);
        // Both at the same loudness as one alone would be
        double ca = Math.Cos(_cross * Math.PI / 2), cb = Math.Sin(_cross * Math.PI / 2);
        if (_decks[0].Sounds) _decks[0].Mix(b, n, _knobs[0], ca); else _decks[0].Set(_knobs[0], ca);
        if (_decks[1].Sounds) _decks[1].Mix(b, n, _knobs[1], cb); else _decks[1].Set(_knobs[1], cb);

        double duck0 = _duck, volume0 = _volumeNow;
        _duck += ((_voice is null ? 1 : 0.30) - _duck) * (1 - Math.Exp(-sec / (_voice is null ? 0.35 : 0.09)));
        _volumeNow += (_volume * _volume - _volumeNow) * (1 - Math.Exp(-sec / 0.02));
        for (int i = 0; i < n; i++)
        {
            double t = (i + 1.0) / n;
            float g = (float)(duck0 + (_duck - duck0) * t), l = b[i * 2] * g, r = b[i * 2 + 1] * g;
            // It waits until the music has gone down.
            if (_voice is { } v && _duck < 0.6) { if (_voiceAt < v.Length) { float s = v[_voiceAt++]; l += s; r += s; } else _voice = null; }
            (b[i * 2], b[i * 2 + 1]) = (l, r);
        }
        _limiter.Run(b, n);
        for (int i = 0; i < n; i++)
        {
            double t = (i + 1.0) / n, g = (gate0 + (_open - gate0) * t) * (volume0 + (_volumeNow - volume0) * t);
            b[i * 2] *= (float)g; b[i * 2 + 1] *= (float)g;
        }

        if (_mixing) Progress(n);
        else End();
        _frame += n;
    }

    /// <summary>How long a beat of the running transition is.</summary>
    double BeatFrames => _plan!.BeatA / Math.Max(0.5, _decks[_main0].Rate) * Pcm.Rate;

    void Begin(MixPlan p)
    {
        (_mixing, _handed, _started, _beats, _main0, _rush, _moved) = (true, false, false, 0, _main, -1, p.ByUser);
        var (a, b) = (_decks[_main], _decks[1 - _main]);
        (a.RateGoal, a.RateStep) = (a.Rate, 0);
        a.EchoDelay = Math.Clamp((int)(BeatFrames * p.EchoBeats), 2000, Pcm.Rate * 2 - 10);
        a.DropEcho();
        if (p.LoopBeats > 0) a.SetLoop(p.StartA, p.StartA + p.LoopBeats * p.BeatA);
        _events.Enqueue(new(_frame, MixEventKind.TransitionStarted, 1 - _main, p));
        if (p.DelayB <= 0) StartB();
    }

    void StartB()
    {
        var (a, b, p) = (_decks[_main0], _decks[1 - _main0], _plan!);
        _started = true;
        b.Seek(p.StartB);
        b.Rate = p.Synced ? Math.Clamp(p.Ratio * a.Rate, 1 - Tempo.Most, 1 + Tempo.Most) : 1;
        (b.RateGoal, b.RateStep) = (b.Rate, 0);
        b.Playing = true;
        (_beatA, _beatB) = (p.From.Facts.BeatAt(a.Position), p.To.Facts.BeatAt(p.StartB));
        if (!_manual) { Moves(out double cross, out var ka, out var kb); _cross = cross; _knobs[1 - _main0] = kb; }
        b.Set(_knobs[1 - _main0], _main0 == 0 ? Math.Sin(_cross * Math.PI / 2) : Math.Cos(_cross * Math.PI / 2));
    }

    void Speeds(double sec)
    {
        var a = _decks[_main];
        if (!_mixing && _plan is { RateA: not 1 } p && a.Position >= p.RampFrom && a.RateGoal != p.RateA)
        {
            // The song that plays comes a little towards the next one.
            double left = Math.Max(0.5, p.StartA - a.Position);
            (a.RateGoal, a.RateStep) = (p.RateA, Math.Abs(p.RateA - a.Rate) / left * 1.1);
        }
        foreach (var d in _decks)
            if (d.Rate != d.RateGoal) d.Rate = d.Rate < d.RateGoal ? Math.Min(d.RateGoal, d.Rate + d.RateStep * sec) : Math.Max(d.RateGoal, d.Rate - d.RateStep * sec);

        // Two songs never keep exactly the same time, so the new one is led along by the beat, too little to be heard.
        if (_mixing && _started && _plan is { Synced: true } s && !_decks[_main0].Looping && _decks[_main0].Playing && _rush < 0)
        {
            var (from, to) = (_decks[_main0], _decks[1 - _main0]);
            double off = (s.To.Facts.BeatAt(to.Position) - _beatB - (s.From.Facts.BeatAt(from.Position) - _beatA) / s.Fold) * s.To.Facts.BeatNear(to.Position);
            to.Rate = to.RateGoal = Math.Clamp(s.Ratio * from.Rate * (1 - Math.Clamp(off * 0.8, -0.004, 0.004)), 1 - Tempo.Most, 1 + Tempo.Most);
        }
    }

    /// <summary>Where the controls should be now if nobody touches them.</summary>
    void Moves(out double cross, out Knobs a, out Knobs b)
    {
        (cross, a, b) = (0, Knobs.Open, Knobs.Open);
        if (!_mixing) { cross = _main; return; }
        if (_rush >= 0)
        {
            double t = 1 - _rush;
            (cross, a, b) = (_rushCross + ((_main0 == 0 ? 1 : 0) - _rushCross) * t, _rushA with { Echo = 0 }, Knobs.Mix(_rushB, Knobs.Open, t));
        }
        else
        {
            _plan!.At(_beats, out double x, out a, out b);
            cross = _main0 == 0 ? x : 1 - x;
        }
        if (_main0 == 1) (a, b) = (b, a);
    }

    void Controls(double sec)
    {
        Moves(out double cross, out var k0, out var k1);
        if (_manual)
        {
            double t = 1 - Math.Exp(-sec / 0.012);
            double goal = _userCross;
            // The other song waits for the beat; until then this one is still heard.
            if (!(_mixing && _started) && _decks[1 - _main].Song is not null && _decks[_main].Playing) goal = _main == 0 ? Math.Min(goal, 0.5) : Math.Max(goal, 0.5);
            _cross += (goal - _cross) * t;
            if (Math.Abs(_cross - goal) < 1e-4) _cross = goal;
            for (int i = 0; i < 2; i++) _knobs[i] = Knobs.Mix(_knobs[i], _user[i], t);
            Hands();
            return;
        }
        if (_back > 0)
        {
            _back = Math.Max(0, _back - sec / 0.6);
            double t = _back * _back * (3 - 2 * _back);
            (cross, k0, k1) = (cross + (_userCross - cross) * t, Knobs.Mix(k0, _user[0], t), Knobs.Mix(k1, _user[1], t));
        }
        (_cross, _knobs[0], _knobs[1]) = (cross, k0, k1);
    }

    /// <summary>The user mixes: the other song starts when its side is opened, on the beat, and takes over when this one has gone.</summary>
    void Hands()
    {
        int here = _mixing ? _main0 : _main, other = 1 - here;
        double open = other == 1 ? _cross : 1 - _cross;
        var (a, b) = (_decks[here], _decks[other]);
        bool waits = _plan is { ByUser: true } w && w.To == b.Song && w.StartA > a.Position - 0.1 && w.StartA < a.Position + 3;
        if (!_mixing && waits && open < 0.01) _plan = null;
        else if (!_mixing && !waits && b is { Song: not null, Done: false } && a.Song is not null && a.Playing && !b.Playing && open > 0.02)
        {
            var at = a.Position;
            var p = _plan is { } armed && armed.To == b.Song ? armed : MixPlan.ByHand(a.Song, b.Song, a.Rate);
            // From the next beat on
            double start = p.Synced ? a.Song.Facts.TimeOf(Math.Ceiling(a.Song.Facts.BeatAt(at) + 0.05)) : at;
            _plan = p with { StartA = start, DelayB = 0, LoopBeats = 0, Beats = 10000, Main = 10000, Kind = TransitionKind.BeatMatch };
        }
        if (!_mixing || !_started) return;
        if (!_handed && open > 0.55) HandOver();
        else if (_handed && open < 0.45)
        {
            // Back again: the first song is the current one after all.
            (_handed, _main) = (false, _main0);
            _events.Enqueue(new(_frame, MixEventKind.HandedOver, _main, _plan));
        }
        if (open >= 0.995) Finish();
        else if (_moved && open <= 0.005 && a.Playing && !a.Looping)
        {
            b.Playing = false;
            (_mixing, _plan) = (false, null);
            _events.Enqueue(new(_frame, MixEventKind.TransitionEnded, _main0, null));
        }
    }
    /// <summary>The user has moved the crossfader during this change, and not only the other controls.</summary>
    bool _moved;

    void HandOver()
    {
        _handed = true;
        _main = 1 - _main0;
        _events.Enqueue(new(_frame, MixEventKind.HandedOver, _main, _plan));
    }

    void Progress(int n)
    {
        _beats += n / BeatFrames;
        var p = _plan!;
        var a = _decks[_main0];
        if (_rush >= 0)
        {
            _rush -= _rushStep * n / Pcm.Rate;
            if (!_handed) HandOver();
            if (_rush <= 0) Finish();
            return;
        }
        if (p.LoopBeats > 0 && a.Looping)
        {
            // Half as long each time: four beats, two, one, a half
            double length = p.LoopAt(_beats);
            a.SetLoop(p.StartA, p.StartA + length * p.BeatA);
        }
        if (_manual)
        {
            // The song before has run out while the user was mixing.
            if (a.Position >= p.From.End) { if (!_handed) HandOver(); BackToAi(); BeginRush(0.4); }
            return;
        }
        if (!_handed && _beats >= p.Main) HandOver();
        if (_beats >= p.Beats) Finish();
        else if (!a.Looping && a.Position >= p.From.Pcm.Seconds && a.Playing) { a.Playing = false; if (_handed) Finish(); }
    }

    void BackToAi() => (_manual, _back) = (false, 0);

    void Finish()
    {
        if (!_started) StartB();
        if (!_handed) HandOver();
        var (a, b) = (_decks[_main0], _decks[1 - _main0]);
        (a.Playing, a.Done) = (false, true);
        a.EndLoop();
        (b.RateGoal, b.RateStep) = (1, Return);
        var plan = _plan;
        (_mixing, _plan, _rush) = (false, null, -1);
        // The controls of the side that has gone go back to the middle.
        _knobs[_main0] = _user[_main0] = Knobs.Open;
        _events.Enqueue(new(_frame, MixEventKind.TransitionEnded, 1 - _main0, plan));
    }

    /// <summary>A song has come to its end, and nothing was planned in time.</summary>
    void End()
    {
        var (a, b) = (_decks[_main], _decks[1 - _main]);
        bool ready = b is { Song: not null, Done: false, Playing: false };
        if (!a.Playing || a.Song is null || a.Position < (ready ? a.Song.End : a.Song.Pcm.Seconds)) return;
        if (!_manual && _plan is { } soon && soon.StartA - a.Position < 0.5 && soon.StartA < a.Song.Pcm.Seconds) return;
        if (!ready) { a.Playing = false; _events.Enqueue(new(_frame, MixEventKind.SongEnded, _main, null)); return; }
        // Never silence while there is a song on the other deck.
        _plan = MixPlan.Straight(a.Song, b.Song!, a.Position);
        BackToAi();
        Begin(_plan);
    }
}
