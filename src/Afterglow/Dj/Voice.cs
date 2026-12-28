using System.IO;
using Afterglow.Services;
using Windows.Media.SpeechSynthesis;

namespace Afterglow.Dj;

/// <summary>A voice that comes with Windows, as sound for the desk. Nothing leaves this PC.</summary>
public static class Voice
{
    public static bool Available { get { try { return SpeechSynthesizer.AllVoices.Count > 0; } catch (Exception ex) { Log.Write("Voices", ex); return false; } } }

    public static async Task<float[]?> SayAsync(string text)
    {
        using var speaker = new SpeechSynthesizer();
        using var said = await speaker.SynthesizeTextToStreamAsync(text);
        using var copy = new MemoryStream();
        await said.AsStreamForRead().CopyToAsync(copy);
        return await Task.Run(() => FromWave(copy.ToArray()));
    }

    /// <summary>16-bit PCM of any rate to one channel at the rate of the desk, without silence at the ends and at an even loudness.</summary>
    internal static float[]? FromWave(byte[] b)
    {
        if (b.Length < 44 || BitConverter.ToUInt32(b, 0) != 0x46464952) return null;
        int channels = 0, rate = 0, bits = 0, from = 0, size = 0;
        for (int at = 12; at + 8 <= b.Length;)
        {
            uint name = BitConverter.ToUInt32(b, at);
            int length = Math.Max(0, Math.Min(BitConverter.ToInt32(b, at + 4), b.Length - at - 8));
            if (name == 0x20746D66 && length >= 16) (channels, rate, bits) = (BitConverter.ToInt16(b, at + 10), BitConverter.ToInt32(b, at + 12), BitConverter.ToInt16(b, at + 22));
            if (name == 0x61746164) { (from, size) = (at + 8, length); break; }
            at += 8 + length + (length & 1);
        }
        if (channels < 1 || rate < 8000 || bits != 16 || size == 0) return null;
        int count = size / 2 / channels;
        float Of(int i) { float sum = 0; for (int c = 0; c < channels; c++) sum += BitConverter.ToInt16(b, from + (i * channels + c) * 2) / 32768f; return sum / channels; }
        var one = new float[count];
        for (int i = 0; i < count; i++) one[i] = Of(i);
        int first = Array.FindIndex(one, v => Math.Abs(v) > 0.01f), last = Array.FindLastIndex(one, v => Math.Abs(v) > 0.01f);
        if (first < 0 || last - first < rate / 10) return null;
        (first, last) = (Math.Max(0, first - rate / 50), Math.Min(count - 1, last + rate / 20));
        double power = 0;
        for (int i = first; i <= last; i++) power += one[i] * one[i];
        float gain = (float)Math.Min(0.16 / Math.Sqrt(power / (last - first + 1)), 0.85 / one.Max(Math.Abs));
        var made = new float[(int)((last - first) * (double)Pcm.Rate / rate)];
        for (int i = 0; i < made.Length; i++)
        {
            double at = first + i * (double)rate / Pcm.Rate;
            int k = (int)at;
            float t = (float)(at - k);
            float p0 = one[Math.Max(0, k - 1)], p1 = one[k], p2 = one[Math.Min(count - 1, k + 1)], p3 = one[Math.Min(count - 1, k + 2)];
            made[i] = gain * (p1 + 0.5f * t * (p2 - p0 + t * (2 * p0 - 5 * p1 + 4 * p2 - p3 + t * (3 * (p1 - p2) + p3 - p0))));
        }
        int soft = Math.Min(400, made.Length / 4);
        for (int i = 0; i < soft; i++) { made[i] *= i / (float)soft; made[^(i + 1)] *= i / (float)soft; }
        return made;
    }
}
