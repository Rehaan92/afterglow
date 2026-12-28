namespace Afterglow.Dj;

/// <summary>One second-order filter for both sides.</summary>
struct Biquad
{
    float _b0, _b1, _b2, _a1, _a2, _l1, _l2, _r1, _r2;

    public static Biquad Pass(bool high, double hz)
    {
        double w = 2 * Math.PI * hz / Pcm.Rate, c = Math.Cos(w), alpha = Math.Sin(w) / Math.Sqrt(2), a0 = 1 + alpha, k = high ? (1 + c) / 2 : (1 - c) / 2;
        return new Biquad { _b0 = (float)(k / a0), _b1 = (float)((high ? -2 : 2) * k / a0), _b2 = (float)(k / a0), _a1 = (float)(-2 * c / a0), _a2 = (float)((1 - alpha) / a0) };
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public void Run(ref float l, ref float r)
    {
        float x = l, y = _b0 * x + _l1;
        _l1 = _b1 * x - _a1 * y + _l2; _l2 = _b2 * x - _a2 * y; l = y;
        x = r; y = _b0 * x + _r1;
        _r1 = _b1 * x - _a1 * y + _r2; _r2 = _b2 * x - _a2 * y; r = y;
    }

    /// <summary>Numbers that are nearly nothing make a processor very slow.</summary>
    public void Settle()
    {
        if (Math.Abs(_l1) + Math.Abs(_l2) + Math.Abs(_r1) + Math.Abs(_r2) < 1e-12f) _l1 = _l2 = _r1 = _r2 = 0;
    }
}

/// <summary>What a DJ can set on one side of the desk. The three tone controls go from 0, silent, to 1, unchanged.</summary>
/// <param name="Filter">0 is off, up to 1 takes away more and more of the deep sounds, down to -1 of the high ones.</param>
/// <param name="Echo">How much goes into the echo.</param>
public record struct Knobs(double Volume, double Low, double Mid, double High, double Filter, double Echo)
{
    public static readonly Knobs Open = new(1, 1, 1, 1, 0, 0);
    public static Knobs Mix(in Knobs a, in Knobs b, double t) => new(a.Volume + (b.Volume - a.Volume) * t, a.Low + (b.Low - a.Low) * t, a.Mid + (b.Mid - a.Mid) * t, a.High + (b.High - a.High) * t, a.Filter + (b.Filter - a.Filter) * t, a.Echo + (b.Echo - a.Echo) * t);
}

/// <summary>
/// Reads a song at a speed of its own without changing the pitch. The song is copied as it is, and every now and then a few thousandths of a
/// second are left out or played twice, at a place where the sound repeats itself, so that nobody hears it.
/// </summary>
sealed class Stretch(Pcm pcm)
{
    /// <summary>A step has to be long enough to hold a whole wave of a deep tone. Shorter ones would bend the pitch.</summary>
    const int Look = 441, Blend = 441, Search = 420, Must = 400, May = 110, Least = 150;
    readonly short[] _d = pcm.Data;
    readonly int _n = pcm.Frames;
    double _want;
    int _at, _old, _fade, _fadeLength = 1, _left;

    /// <summary>Which sample should be heard now.</summary>
    public double Position => _want;
    public double Rate = 1;
    /// <summary>A part that is played again and again, in samples.</summary>
    public (double From, double To)? Loop;

    /// <param name="softly">Something is being heard already, so the old place fades into the new one.</param>
    public void Jump(double to, bool softly)
    {
        if (softly) (_old, _fade, _fadeLength) = (_at, 220, 220); else _fade = 0;
        _want = to;
        _at = (int)Math.Round(to);
        _left = Look;
    }

    public void Read(Span<float> into, int frames)
    {
        for (int done = 0; done < frames;)
        {
            if (Loop is { } r && _want >= r.To)
            {
                double back = (r.To - r.From) * (Math.Floor((_want - r.To) / (r.To - r.From)) + 1);
                (_old, _fade, _fadeLength) = (_at, 88, 88);
                _want -= back;
                _at -= (int)Math.Round(back);
            }
            if (_left <= 0) { Correct(); _left = Look; }
            int n = Math.Min(frames - done, _left);
            if (Loop is { } l && _want < l.To) n = Math.Min(n, Math.Max(1, (int)Math.Ceiling((l.To - _want) / Rate)));
            Copy(into.Slice(done * 2, n * 2), n);
            (_at, _left, _want, done) = (_at + n, _left - n, _want + n * Rate, done + n);
        }
    }

    void Copy(Span<float> into, int n)
    {
        const float k = 1 / 32768f;
        for (int i = 0; i < n; i++)
        {
            int a = _at + i;
            float l = 0, r = 0;
            if ((uint)a < (uint)_n) { l = _d[a * 2] * k; r = _d[a * 2 + 1] * k; }
            if (_fade > 0)
            {
                float t = (float)_fade-- / _fadeLength, ol = 0, or = 0;
                int b = _old++;
                if ((uint)b < (uint)_n) { ol = _d[b * 2] * k; or = _d[b * 2 + 1] * k; }
                (l, r) = (l + (ol - l) * t, r + (or - r) * t);
            }
            (into[i * 2], into[i * 2 + 1]) = (l, r);
        }
    }

    /// <summary>Brings the sound back to where it should be, once it is a little off and a good place has come.</summary>
    void Correct()
    {
        double off = _want - _at;
        if (Math.Abs(off) < May || Rate == 1 && Math.Abs(off) < Must + Search || _fade > 0) return;
        int goal = (int)Math.Round(_want), best = goal; double like = double.MinValue;
        if (_at < 0 || _at + Blend >= _n || goal - Search < 0 || goal + Search + Blend >= _n) { (_old, _fade, _fadeLength, _at) = (_at, Blend, Blend, goal); return; }
        double Like(int c, int every)
        {
            if (Math.Abs(c - _at) < Least) return -9;
            double ab = 0, aa = 1, bb = 1;
            for (int i = 0; i < Blend; i += every) { double x = _d[(_at + i) * 2] + _d[(_at + i) * 2 + 1], y = _d[(c + i) * 2] + _d[(c + i) * 2 + 1]; ab += x * y; aa += x * x; bb += y * y; }
            return ab / Math.Sqrt(aa * bb) - 0.12 * Math.Abs(c - goal) / Search;
        }
        for (int c = goal - Search; c <= goal + Search; c += 6) if (Like(c, 6) is var v && v > like) (best, like) = (c, v);
        int near = best;
        for (int c = near - 5; c <= near + 5; c++) if (Like(c, 3) is var v && v > like - (c == near - 5 ? 1 : 0)) (best, like) = (c, v);
        if (like < 0.92 && Math.Abs(off) < Must) return;                 // a better place will come
        (_old, _fade, _fadeLength, _at) = (_at, Blend, Blend, best);
    }
}

/// <summary>One of the two players, with its tone controls, filter and echo.</summary>
sealed class Deck
{
    const int EchoRoom = Pcm.Rate * 2;
    Biquad _low1, _low2, _rest1, _rest2, _mid1, _mid2, _high1, _high2;
    readonly float[] _buffer = new float[Mixer.Chunk * 2];
    readonly float[] _echo = new float[EchoRoom * 2];
    int _echoAt;
    float _echoLeft, _echoL, _echoR, _run;
    Knobs _now = Knobs.Open;
    double _cross;
    // The sweeping filter
    double _s1l, _s2l, _s1r, _s2r, _sweep; float _wet;

    public LoadedSong? Song { get; private set; }
    /// <summary>It has been played and will not be again; only its echo may still be heard.</summary>
    public bool Done;
    Stretch? _stretch;
    public bool Playing;
    /// <summary>The speed, and what it is on its way to.</summary>
    public double Rate = 1, RateGoal = 1, RateStep = 0;
    public int EchoDelay = Pcm.Rate / 3;
    /// <summary>How loud it is now, for the picture.</summary>
    public float Level;

    /// <summary>Seconds into the song.</summary>
    public double Position => (_stretch?.Position ?? 0) / Pcm.Rate;
    /// <summary>Still to be heard, if only as an echo.</summary>
    public bool Sounds => Playing || _run > 0 || _echoLeft > 0;

    public void Load(LoadedSong? song)
    {
        (Song, _stretch, Playing, Rate, RateGoal, RateStep) = (song, song is null ? null : new Stretch(song.Pcm), false, 1, 1, 0);
        (_run, Done) = (0, false);
        _now = Knobs.Open;
        _cross = 0;
        (_low1, _low2, _rest1, _rest2) = (Biquad.Pass(false, 220), Biquad.Pass(false, 220), Biquad.Pass(true, 220), Biquad.Pass(true, 220));
        (_mid1, _mid2, _high1, _high2) = (Biquad.Pass(false, 2500), Biquad.Pass(false, 2500), Biquad.Pass(true, 2500), Biquad.Pass(true, 2500));
        (_s1l, _s2l, _s1r, _s2r, _sweep, _wet) = (0, 0, 0, 0, 0, 0);
    }

    public void Seek(double seconds, bool softly = false) => _stretch?.Jump(seconds * Pcm.Rate, softly && Playing);
    public void SetLoop(double from, double to) { if (_stretch is not null) _stretch.Loop = (from * Pcm.Rate, to * Pcm.Rate); }
    public void EndLoop() { if (_stretch is not null) _stretch.Loop = null; }
    public bool Looping => _stretch?.Loop is not null;
    /// <summary>Takes the controls where they should be at once, before anything is heard.</summary>
    public void Set(in Knobs k, double cross) => (_now, _cross) = (k, cross);
    public void DropEcho() { Array.Clear(_echo); (_echoLeft, _echoL, _echoR) = (0, 0, 0); }

    /// <summary>Adds the next samples to the sum.</summary>
    /// <param name="to">Where the controls should be at the end of this piece.</param>
    /// <param name="cross">What the crossfader leaves of this side.</param>
    public void Mix(Span<float> sum, int frames, in Knobs to, double cross)
    {
        var b = _buffer.AsSpan(0, frames * 2);
        bool on = _stretch is not null && (Playing || _run > 0);
        if (on)
        {
            _stretch!.Rate = Rate;
            _stretch.Read(b, frames);
        }
        else b.Clear();

        float gain = Song?.Gain ?? 1, step = 1f / frames;
        float v0 = (float)(_now.Volume * _cross), v1 = (float)(to.Volume * cross), low0 = (float)_now.Low, low1 = (float)to.Low, mid0 = (float)_now.Mid, mid1 = (float)to.Mid, high0 = (float)_now.High, high1 = (float)to.High, e0 = (float)_now.Echo, e1 = (float)to.Echo;
        float run = _run, runStep = Playing ? 1 / 88f : -1 / 264f;
        double sweepTo = to.Filter;
        bool sweeps = Math.Abs(sweepTo) > 0.002 || Math.Abs(_sweep) > 0.002 || _wet > 0;
        double g = 0, k = 1.0, a1 = 0, a2 = 0, a3 = 0; bool cuts = false;
        if (sweeps)
        {
            // One setting for each short piece is fine enough.
            double f = (_sweep + sweepTo) / 2, side = Math.Abs(sweepTo) > 0.002 ? sweepTo : _sweep;
            cuts = side > 0;
            double hz = cuts ? 20 * Math.Pow(400, Math.Max(0, f)) : Math.Min(19000, 19000 * Math.Pow(0.011, Math.Max(0, -f)));
            g = Math.Tan(Math.PI * hz / Pcm.Rate);
            a1 = 1 / (1 + g * (g + k)); a2 = g * a1; a3 = g * a2;
        }
        float wetStep = Math.Abs(sweepTo) > 0.002 ? 1 / 500f : -1 / 500f;
        float level = 0;
        bool echoes = e0 > 0 || e1 > 0 || _echoLeft > 0;
        for (int i = 0; i < frames; i++)
        {
            float l = 0, r = 0, t = (i + 1) * step;
            if (on)
            {
                run = Math.Clamp(run + runStep, 0, 1);
                l = b[i * 2] * gain * run; r = b[i * 2 + 1] * gain * run;
                float ll = l, lr = r, hl = l, hr = r;
                _low1.Run(ref ll, ref lr); _low2.Run(ref ll, ref lr);
                _rest1.Run(ref hl, ref hr); _rest2.Run(ref hl, ref hr);
                float ml = hl, mr = hr;
                _mid1.Run(ref ml, ref mr); _mid2.Run(ref ml, ref mr);
                _high1.Run(ref hl, ref hr); _high2.Run(ref hl, ref hr);
                float gl = low0 + (low1 - low0) * t, gm = mid0 + (mid1 - mid0) * t, gh = high0 + (high1 - high0) * t;
                l = ll * gl + ml * gm + hl * gh;
                r = lr * gl + mr * gm + hr * gh;
                if (sweeps)
                {
                    double v3 = l - _s2l, v1l = a1 * _s1l + a2 * v3, v2l = _s2l + a2 * _s1l + a3 * v3;
                    (_s1l, _s2l) = (2 * v1l - _s1l, 2 * v2l - _s2l);
                    double w3 = r - _s2r, v1r = a1 * _s1r + a2 * w3, v2r = _s2r + a2 * _s1r + a3 * w3;
                    (_s1r, _s2r) = (2 * v1r - _s1r, 2 * v2r - _s2r);
                    float fl = (float)(cuts ? l - k * v1l - v2l : v2l), fr = (float)(cuts ? r - k * v1r - v2r : v2r);
                    _wet = Math.Clamp(_wet + wetStep, 0, 1);
                    l += (fl - l) * _wet; r += (fr - r) * _wet;
                }
            }
            float v = v0 + (v1 - v0) * t, ol = l * v, or = r * v;
            if (echoes)
            {
                int from = _echoAt - EchoDelay; if (from < 0) from += EchoRoom;
                float bl = _echo[from * 2], br = _echo[from * 2 + 1], send = e0 + (e1 - e0) * t;
                // Each repeat is a little duller and changes sides a little.
                _echoL += (bl - _echoL) * 0.45f; _echoR += (br - _echoR) * 0.45f;
                _echo[_echoAt * 2] = l * send * 0.8f + (_echoL * 0.8f + _echoR * 0.2f) * 0.6f;
                _echo[_echoAt * 2 + 1] = r * send * 0.8f + (_echoR * 0.8f + _echoL * 0.2f) * 0.6f;
                if (++_echoAt >= EchoRoom) _echoAt = 0;
                // The deepest part of an echo would blur the bass of the next song.
                float dl = bl - (_dullL += (bl - _dullL) * 0.03f), dr = br - (_dullR += (br - _dullR) * 0.03f);
                ol += dl; or += dr;
                float loud = Math.Abs(bl) + Math.Abs(br);
                _echoLeft = send > 0 || loud > 0.0004f ? EchoDelay * 2 : _echoLeft - 1;
            }
            sum[i * 2] += ol; sum[i * 2 + 1] += or;
            level = Math.Max(level, Math.Max(Math.Abs(ol), Math.Abs(or)));
        }
        if (echoes && _echoLeft <= 0) DropEcho();
        _run = run;
        _now = to;
        _cross = cross;
        _sweep = sweepTo;
        Level = level > Level ? level : Level * 0.93f + level * 0.07f;
        _low1.Settle(); _low2.Settle(); _rest1.Settle(); _rest2.Settle(); _mid1.Settle(); _mid2.Settle(); _high1.Settle(); _high2.Settle();
    }
    float _dullL, _dullR;
}

/// <summary>Keeps the sum below the point where it would crackle, by turning it down a moment before a peak comes.</summary>
sealed class Limiter
{
    const int Ahead = 220;
    const float Most = 0.96f, Release = 1f / (Pcm.Rate * 0.12f);
    readonly float[] _wait = new float[Ahead * 2], _need = new float[Ahead], _soft = new float[Ahead];
    readonly int[] _line = new int[Ahead + 1];
    int _at, _count, _head, _tail;
    double _sum = Ahead;
    float _held = 1;

    public Limiter() { Array.Fill(_need, 1); Array.Fill(_soft, 1); }

    public void Run(Span<float> x, int frames)
    {
        for (int i = 0; i < frames; i++)
        {
            float l = x[i * 2], r = x[i * 2 + 1], peak = Math.Max(Math.Abs(l), Math.Abs(r)), need = peak > Most ? Most / peak : 1;
            // The smallest gain that anything in the waiting line needs
            _need[_at] = need;
            while (_count > 0 && _need[_line[(_tail + Ahead) % (Ahead + 1)]] >= need) { _tail = (_tail + Ahead) % (Ahead + 1); _count--; }
            _line[_tail] = _at; _tail = (_tail + 1) % (Ahead + 1); _count++;
            float least = _need[_line[_head]];
            _held = Math.Min(least, _held + Release);
            _sum += _held - _soft[_at];
            _soft[_at] = _held;
            float gain = Math.Min(1, (float)(_sum / Ahead));
            int next = (_at + 1) % Ahead;
            // What went in Ahead samples ago comes out now.
            (x[i * 2], x[i * 2 + 1]) = (_wait[next * 2] * gain, _wait[next * 2 + 1] * gain);
            (_wait[_at * 2], _wait[_at * 2 + 1]) = (l, r);
            if (_line[_head] == next) { _head = (_head + 1) % (Ahead + 1); _count--; }
            _at = next;
        }
    }
}
