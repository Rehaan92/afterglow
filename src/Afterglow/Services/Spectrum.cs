using NAudio.Wave;

namespace Afterglow.Services;

/// <summary>The last moments of the sound that the speakers play, for anyone who wants to look at its frequencies.</summary>
public sealed class SoundTail
{
    const int Room = 8192;
    readonly float[] _ring = new float[Room];
    readonly object _gate = new();
    int _at, _rate = 48000, _summed;
    float _sum;
    double _heard = double.NegativeInfinity;

    public void Hear(ReadOnlySpan<byte> data, WaveFormat format)
    {
        int channels = format.Channels, bytes = format.BitsPerSample / 8, frame = channels * bytes, frames = data.Length / frame;
        if (frames == 0) return;
        // Studio devices run at up to 192 kHz; here nothing above 13 kHz matters.
        int every = Math.Max(1, format.SampleRate / 44100);
        lock (_gate)
        {
            _rate = format.SampleRate / every;
            for (int i = Math.Max(0, frames - Room * every); i < frames; i++)
            {
                for (int c = 0; c < channels; c++)
                    _sum += bytes == 4 ? BitConverter.ToSingle(data.Slice(i * frame + c * 4, 4)) : BitConverter.ToInt16(data.Slice(i * frame + c * bytes + bytes - 2, 2)) / 32768f;
                if (++_summed < every) continue;
                _ring[_at] = _sum / channels / _summed;
                (_sum, _summed) = (0, 0);
                _at = (_at + 1) % Room;
            }
            _heard = MediaSource.Now();
        }
    }

    /// <summary>The newest samples. False when nothing plays: Windows then sends nothing at all.</summary>
    internal bool Last(double[] into, out int rate)
    {
        lock (_gate)
        {
            rate = _rate;
            if (MediaSource.Now() - _heard > 0.15) return false;
            for (int i = 0, from = _at - into.Length + Room; i < into.Length; i++) into[i] = _ring[(from + i) % Room];
            return true;
        }
    }
}

/// <summary>
/// Splits the sound into bands from deep to high, as many as asked for. Each user has one of their own, because each has its own smoothing.
/// </summary>
/// <param name="tail">Null: a made-up song, for the demo mode.</param>
public sealed class Spectrum(SoundTail? tail)
{
    const int Size = 2048;
    const double Low = 45, High = 13000, Attack = 0.018, Release = 0.20, Range = 40;

    static readonly double[] Window = [.. Enumerable.Range(0, Size).Select(i => 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (Size - 1)))];
    readonly double[] _re = new double[Size], _im = new double[Size], _power = new double[Size / 2];
    double[] _now = [], _level = [];
    double _peak = -50;

    /// <summary>One value from 0 to 1 for each band, lowest first. Called once per frame.</summary>
    public IReadOnlyList<double> Next(int bands, double dt)
    {
        if (_level.Length != bands) (_level, _now) = (new double[bands], new double[bands]);
        if (tail is null) Demo(); else if (tail.Last(_re, out int rate)) Measure(rate, dt); else Array.Clear(_now);
        double up = 1 - Math.Exp(-dt / Attack), down = 1 - Math.Exp(-dt / Release);
        for (int i = 0; i < bands; i++) _level[i] += (_now[i] - _level[i]) * (_now[i] > _level[i] ? up : down);
        return _level;
    }

    void Measure(int rate, double dt)
    {
        for (int i = 0; i < Size; i++) (_re[i], _im[i]) = (_re[i] * Window[i], 0);
        Transform(_re, _im);
        for (int i = 0; i < _power.Length; i++) _power[i] = _re[i] * _re[i] + _im[i] * _im[i];
        int n = _now.Length;
        double loudest = -120, bin = (double)rate / Size, top = Math.Min(High, rate * 0.45);
        for (int b = 0; b < n; b++)
        {
            double from = Low * Math.Pow(top / Low, (double)b / n) / bin, to = Low * Math.Pow(top / Low, (b + 1.0) / n) / bin, p;
            if (to - from < 1.5)
            {
                // Down here several bands share one bin, so the value is taken from between the two nearest.
                double mid = (from + to) / 2; int k = (int)mid; double t = mid - k;
                p = _power[k] * (1 - t) + _power[k + 1] * t;
            }
            else { p = 0; for (int k = (int)Math.Ceiling(from); k <= to && k < _power.Length; k++) p = Math.Max(p, _power[k]); }
            // High notes carry less power than deep ones; this makes up for it.
            double octaves = Math.Log2(Low * Math.Pow(top / Low, (b + 0.5) / n) / 100);
            _now[b] = 10 * Math.Log10(p / (Size * Size / 16.0) + 1e-12) + 3.2 * octaves;
            loudest = Math.Max(loudest, _now[b]);
        }
        // The loudest of the last seconds is full height, so quiet songs move too. Near silence does not count.
        _peak = Math.Max(Math.Max(loudest, -52), _peak - 2.5 * dt);
        for (int b = 0; b < n; b++) _now[b] = Math.Pow(Math.Clamp((_now[b] - _peak + Range) / Range, 0, 1), 1.7);
    }

    void Demo()
    {
        double t = MediaSource.Now(), beat = t * 100 / 60 % 1, kick = Math.Exp(-beat * 6), snare = Math.Exp(-((beat + 0.5) % 1) * 9);
        for (int i = 0; i < _now.Length; i++)
        {
            double x = (double)i / _now.Length;
            double tune = 0.5 + 0.5 * Math.Sin(x * 31 + t * 2.1) * Math.Sin(x * 17 - t * 1.3);
            _now[i] = Math.Clamp(kick * Math.Exp(-x * 7) + 0.55 * tune * tune * (1 - 0.5 * x) + 0.45 * snare * Math.Exp(-Math.Pow((x - 0.55) * 4, 2)) + 0.05, 0, 1);
        }
    }

    /// <summary>The fast Fourier transform, in place.</summary>
    static void Transform(double[] re, double[] im)
    {
        int n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
        }
        for (int len = 2; len <= n; len <<= 1)
        {
            double a = -2 * Math.PI / len, wr = Math.Cos(a), wi = Math.Sin(a);
            for (int i = 0; i < n; i += len)
            {
                double cr = 1, ci = 0;
                for (int k = 0; k < len / 2; k++)
                {
                    int p = i + k, q = p + len / 2;
                    double xr = re[q] * cr - im[q] * ci, xi = re[q] * ci + im[q] * cr;
                    (re[q], im[q]) = (re[p] - xr, im[p] - xi);
                    (re[p], im[p]) = (re[p] + xr, im[p] + xi);
                    (cr, ci) = (cr * wr - ci * wi, cr * wi + ci * wr);
                }
            }
        }
    }
}
