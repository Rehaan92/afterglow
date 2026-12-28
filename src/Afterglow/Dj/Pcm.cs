using System.IO;
using NAudio.MediaFoundation;
using NAudio.Wave;

namespace Afterglow.Dj;

/// <summary>A song, unpacked: 16-bit stereo at 44.1 kHz, left and right in turn.</summary>
public sealed class Pcm(short[] data, int frames)
{
    public const int Rate = 44100;
    /// <summary>A longer file is a whole mix or an audiobook, and would take too much memory.</summary>
    public const double LongestMinutes = 30;

    public readonly short[] Data = data;
    public readonly int Frames = frames;
    public double Seconds => (double)Frames / Rate;

    public static readonly string[] Kinds = [".mp3", ".m4a", ".flac", ".wav"];

    static readonly Lazy<bool> Ready = new(() => { MediaFoundationApi.Startup(); return true; });

    /// <summary>Unpacks a file with the decoders that are part of Windows. Throws when it can't be played.</summary>
    public static Pcm Load(string path, CancellationToken cancel = default)
    {
        _ = Ready.Value;
        using var reader = new MediaFoundationReader(path, new MediaFoundationReader.MediaFoundationReaderSettings { RequestFloatOutput = true });
        var from = reader.WaveFormat;
        if (reader.TotalTime.TotalMinutes > LongestMinutes) throw new NotSupportedException($"longer than {LongestMinutes:0} minutes");
        if (from.Channels is < 1 or > 8) throw new NotSupportedException("this kind of file can't be played");
        IWaveProvider source = reader;
        MediaFoundationResampler? resampler = null;
        if (from.SampleRate != Rate)
            source = resampler = new MediaFoundationResampler(reader, WaveFormat.CreateIeeeFloatWaveFormat(Rate, from.Channels)) { ResamplerQuality = 60 };
        try
        {
            int channels = from.Channels, frame = channels * 4, at = 0;
            var all = GC.AllocateUninitializedArray<short>(checked((int)((reader.TotalTime.TotalSeconds + 2) * Rate) * 2));
            var bytes = new byte[frame * 8192];
            int held = 0;
            for (int n; (n = source.Read(bytes, held, bytes.Length - held)) > 0;)
            {
                cancel.ThrowIfCancellationRequested();
                int have = held + n, frames = have / frame;
                var f = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(bytes.AsSpan(0, frames * frame));
                if (at + frames * 2 > all.Length)
                {
                    if (at / 2 / (double)Rate / 60 > LongestMinutes) throw new NotSupportedException($"longer than {LongestMinutes:0} minutes");
                    Array.Resize(ref all, all.Length + Math.Max(all.Length / 2, frames * 2));
                }
                for (int i = 0; i < frames; i++)
                {
                    float l, r;
                    if (channels == 1) l = r = f[i];
                    else (l, r) = (f[i * channels], f[i * channels + 1]);
                    // The middle and the back of a film sound go to both sides.
                    if (channels > 2) { float c = f[i * channels + 2] * 0.7f; l += c; r += c; if (channels >= 6) { l += f[i * channels + 4] * 0.5f; r += f[i * channels + 5] * 0.5f; } }
                    all[at++] = Short(l);
                    all[at++] = Short(r);
                }
                held = have - frames * frame;
                if (held > 0) Buffer.BlockCopy(bytes, frames * frame, bytes, 0, held);
            }
            if (at < Rate / 2) throw new NotSupportedException("there is no sound in this file");
            return new Pcm(all, at / 2);
        }
        finally { resampler?.Dispose(); }
    }

    static short Short(float x) => (short)Math.Clamp((int)MathF.Round(x * 32767f), -32768, 32767);
}

/// <summary>The fast Fourier transform for one size.</summary>
public sealed class Fft
{
    readonly int _n;
    readonly float[] _cos, _sin;
    readonly int[] _swap;

    public Fft(int n)
    {
        _n = n;
        (_cos, _sin, _swap) = (new float[n / 2], new float[n / 2], new int[n]);
        for (int i = 0; i < n / 2; i++) (_cos[i], _sin[i]) = ((float)Math.Cos(2 * Math.PI * i / n), (float)-Math.Sin(2 * Math.PI * i / n));
        int bits = int.Log2(n);
        for (int i = 0; i < n; i++) { int r = 0; for (int b = 0; b < bits; b++) r |= (i >> b & 1) << bits - 1 - b; _swap[i] = r; }
    }

    public void Run(float[] re, float[] im)
    {
        for (int i = 0; i < _n; i++) if (_swap[i] is var j && i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
        for (int half = 1; half < _n; half <<= 1)
        {
            int step = _n / (half * 2);
            for (int i = 0; i < _n; i += half * 2)
                for (int k = 0, w = 0; k < half; k++, w += step)
                {
                    int p = i + k, q = p + half;
                    float xr = re[q] * _cos[w] - im[q] * _sin[w], xi = re[q] * _sin[w] + im[q] * _cos[w];
                    (re[q], im[q]) = (re[p] - xr, im[p] - xi);
                    (re[p], im[p]) = (re[p] + xr, im[p] + xi);
                }
        }
    }
}
