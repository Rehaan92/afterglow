using System.Windows.Media;

namespace Afterglow.Core;

public readonly record struct ColorPair(Color A, Color B)
{
    public static readonly ColorPair Default = new(Color.FromRgb(0x8B, 0x7B, 0xFF), Color.FromRgb(0x38, 0xD6, 0xE8));
}

/// <summary>Finds two vivid, clearly different colours in a picture.</summary>
public static class Palette
{
    const int Bins = 36;
    /// <summary>For covers without colour.</summary>
    public static readonly ColorPair Grey = new(Color.FromRgb(0xC9, 0xD6, 0xFF), Color.FromRgb(0x7E, 0x8C, 0xC4));

    /// <param name="bgra">32-bit BGRA pixels, tightly packed.</param>
    public static ColorPair Extract(byte[] bgra)
    {
        var weight = new double[Bins];
        var sinSum = new double[Bins];
        var cosSum = new double[Bins];
        var satSum = new double[Bins];
        int total = 0;

        for (int i = 0; i + 3 < bgra.Length; i += 4)
        {
            if (bgra[i + 3] < 128) continue;
            total++;
            var (h, s, v) = ToHsv(bgra[i + 2], bgra[i + 1], bgra[i]);
            if (s < 0.18 || v < 0.15) continue;
            // Saturated, bright pixels count for more than large dull areas.
            double w = s * s * v;
            int bin = (int)(h / 360 * Bins) % Bins;
            double rad = h * Math.PI / 180;
            weight[bin] += w;
            sinSum[bin] += Math.Sin(rad) * w;
            cosSum[bin] += Math.Cos(rad) * w;
            satSum[bin] += s * w;
        }

        double sum = weight.Sum();
        if (total == 0 || sum < total * 0.004)   // black-and-white cover
            return Grey;

        double Score(int b) => weight[b] + 0.5 * (weight[(b + 1) % Bins] + weight[(b + Bins - 1) % Bins]);
        double Hue(int b) => (Math.Atan2(sinSum[b], cosSum[b]) * 180 / Math.PI + 360) % 360;

        int first = Enumerable.Range(0, Bins).Where(b => weight[b] > 0).MaxBy(Score);
        double h1 = Hue(first), s1 = satSum[first] / weight[first];

        int second = Enumerable.Range(0, Bins)
            .Where(b => weight[b] > 0 && HueDistance(Hue(b), h1) >= 35)
            .OrderByDescending(b => Score(b) * (0.6 + HueDistance(Hue(b), h1) / 180))
            .Cast<int?>().FirstOrDefault() ?? -1;

        double h2, s2;
        if (second >= 0 && Score(second) > sum * 0.015)
        {
            h2 = Hue(second);
            s2 = satSum[second] / weight[second];
        }
        else
        {
            h2 = (h1 + 48) % 360;                // single-hue cover: use a neighbouring hue
            s2 = s1;
        }
        return new ColorPair(Vivid(h1, s1), Vivid(h2, s2));
    }

    static Color Vivid(double h, double s) => FromHsv(h, Math.Clamp(s * 1.15, 0.62, 0.95), 1.0);

    public static double HueDistance(double a, double b)
    {
        double d = Math.Abs(a - b) % 360;
        return d > 180 ? 360 - d : d;
    }

    /// <summary>Lightens a colour until it reads well on black (and black reads well on it).</summary>
    public static Color ForText(Color c)
    {
        for (int i = 0; i < 20 && Luminance(c) < 0.30; i++)
            c = Lerp(c, Colors.White, 0.08);
        return c;
    }

    /// <summary>Lighter still, for words on top of a darkened cover.</summary>
    public static Color OnPicture(Color c)
    {
        c = ForText(c);
        double lift = 0.35;
        var light = Lerp(c, Colors.White, lift);
        while (Luminance(light) < 0.53 && lift < 1) light = Lerp(c, Colors.White, lift += 0.03);
        return light;
    }

    public static double Luminance(Color c)
    {
        static double Lin(byte b) { double v = b / 255.0; return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4); }
        return 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B);
    }

    public static Color Lerp(Color a, Color b, double t) => Color.FromRgb(
        (byte)Math.Round(a.R + (b.R - a.R) * t),
        (byte)Math.Round(a.G + (b.G - a.G) * t),
        (byte)Math.Round(a.B + (b.B - a.B) * t));

    public static (double H, double S, double V) ToHsv(byte r, byte g, byte b)
    {
        double R = r / 255.0, G = g / 255.0, B = b / 255.0;
        double max = Math.Max(R, Math.Max(G, B)), min = Math.Min(R, Math.Min(G, B)), d = max - min;
        double h = d == 0 ? 0 : max == R ? 60 * ((G - B) / d % 6) : max == G ? 60 * ((B - R) / d + 2) : 60 * ((R - G) / d + 4);
        return ((h + 360) % 360, max == 0 ? 0 : d / max, max);
    }

    public static Color FromHsv(double h, double s, double v)
    {
        double F(double n) { double k = (n + h / 60) % 6; return v - v * s * Math.Max(0, Math.Min(k, Math.Min(4 - k, 1))); }
        return Color.FromRgb((byte)Math.Round(F(5) * 255), (byte)Math.Round(F(3) * 255), (byte)Math.Round(F(1) * 255));
    }
}

/// <summary>A colour pair that glides to its next value over about a second. Safe to read from any thread.</summary>
public sealed class ColorFade(Func<double> now, ColorPair initial)
{
    const double Seconds = 1.0;
    readonly object _gate = new();
    ColorPair _from = initial, _to = initial;
    double _start = double.NegativeInfinity, _share, _left;
    bool _driven;

    /// <summary>While this gives a number, a change that begins follows it instead of taking its usual second.</summary>
    public Func<double?>? Drive { get; set; }

    public bool Active => _driven ? _share < 1 : now() - _start < Seconds;

    /// <summary>How far the change is.</summary>
    double Share()
    {
        if (!_driven) return Math.Clamp((now() - _start) / Seconds, 0, 1);
        double t = now(), dt = Math.Clamp(t - _left, 0, 0.1), goal = Drive?.Invoke() ?? 1;
        _left = t;
        // Never a jump, whatever it follows
        if (goal > _share) _share = Math.Min(goal, _share + dt / 0.35);
        return _share;
    }

    public ColorPair Current
    {
        get
        {
            lock (_gate)
            {
                double t = Share();
                t = t * t * (3 - 2 * t);
                return new ColorPair(Palette.Lerp(_from.A, _to.A, t), Palette.Lerp(_from.B, _to.B, t));
            }
        }
    }

    public void To(ColorPair next)
    {
        lock (_gate)
        {
            if (next == _to) return;
            _from = Current;
            _to = next;
            _start = now();
            (_driven, _share, _left) = (Drive?.Invoke() is not null, 0, _start);
        }
    }
}
