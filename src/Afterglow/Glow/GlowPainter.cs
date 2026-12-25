using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using Afterglow.Core;
using Afterglow.Services;

namespace Afterglow.Glow;

/// <summary>Everything that changes from frame to frame.</summary>
/// <param name="Lap">Where the light is around the border, in laps.</param>
/// <param name="Thickness">Of the bright line. For Liquid this and HaloLength are the most that a wave reaches.</param>
/// <param name="Travel">0 for an even border, 1 when the light of Chase, Split or Liquid travels.</param>
/// <param name="Wave">How far the waves of Liquid have run along it.</param>
/// <param name="Bass">Makes the bulges of Liquid larger, 0 to 1.</param>
readonly record struct GlowLook(ColorPair Colors, double Lap, double Thickness, double HaloLength, double Line, double Halo,
    GlowMode Mode = GlowMode.Pulse, double Balance = 0.5, double Travel = 0, double Wave = 0, double Bass = 0);

/// <summary>
/// Computes the light: a bright line on a softly rounded edge, a halo that decays inwards, and a
/// gradient that travels around the border.
///
/// Each pixel is (colour x strength(distance) + white(distance)) x brightness(place on the border). Distances never change, so they are
/// worked out once; strengths come from a small table per frame; and the arithmetic is done on
/// 16-bit channels, eight pixels per step. Away from the corners a row has either one colour (left and right) or
/// one strength (top and bottom), so that one value is reused instead of being written out for every pixel.
///
/// Liquid also changes the thickness along the border. Distances are then divided by the thickness at that place before
/// the strength is looked up: for whole rows on the sides, and every few pixels, straight in between, along the top and bottom.
/// </summary>
sealed unsafe class GlowPainter
{
    const int Steps = 4;            // table entries per pixel of distance
    /// <summary>Rows that share one colour calculation. The light travels along the side strips, so those need finer ones.</summary>
    static int Band(GlowStrip s) => IsSide(s) ? 2 : 8;
    const int Node = 16;            // pixels between exact gradient samples

    /// <summary>Ordered dither, which hides banding in the faint part of the halo.</summary>
    static readonly byte[,] Dither = { { 0, 128, 32, 160 }, { 192, 64, 224, 96 }, { 48, 176, 16, 144 }, { 240, 112, 208, 80 } };

    ulong[] _strength = [], _white = [];             // by distance; the value repeated for B, G, R and A
    ulong[] _rowStrength = [], _rowWhite = [], _rowColor = [];
    readonly ulong[] _oneStrength = new ulong[4], _oneWhite = new ulong[4], _oneColor = new ulong[4];     // the same value four times

    /// <summary>Use 256-bit instructions. Processors from before about 2013 lack them.</summary>
    internal bool Wide = Avx2.IsSupported;

    /// <summary>Distance-table index per pixel: the corner blocks of a top or bottom strip, or one row of a side strip.</summary>
    public static ushort[] Distances(GlowStrip s, double corner)
    {
        int w = s.Width, h = s.Height, sw = s.Display.Width, sh = s.Display.Height;
        bool side = IsSide(s);
        int columns = side ? w : Bend(s), rows = side ? 1 : h;
        var map = new ushort[columns * rows];
        for (int y = 0; y < rows; y++)
        {
            double dy = side ? double.MaxValue : Math.Min(s.Y + y + 0.5, sh - (s.Y + y + 0.5));
            for (int x = 0; x < columns; x++)
            {
                double dx = Math.Min(s.X + x + 0.5, sw - (s.X + x + 0.5)), d = Math.Min(dx, dy);
                if (dx < corner && dy < corner) d = corner - Math.Sqrt((corner - dx) * (corner - dx) + (corner - dy) * (corner - dy));
                map[y * columns + x] = (ushort)(Math.Max(0, d) * Steps);
            }
        }
        return map;
    }

    /// <summary>Side strips start below the corners, so all their rows are alike.</summary>
    static bool IsSide(GlowStrip s) => s.Height > s.Width;
    /// <summary>Width of the end blocks in which a side edge can be nearer than the top or bottom one.</summary>
    static int Bend(GlowStrip s) => Math.Min(s.Height, s.Width / 2);

    /// <param name="reach">Distance at which the light has faded to nothing.</param>
    public void Paint(GlowStrip s, in GlowLook look, double reach)
    {
        BuildTables(look, reach);
        int w = s.Width, h = s.Height;
        if (_rowColor.Length < w + 8) (_rowColor, _rowStrength, _rowWhite) = (new ulong[w + 8], new ulong[w + 8], new ulong[w + 8]);

        if (look.Mode == GlowMode.Liquid) { Pour(s); return; }
        int band = Band(s);
        fixed (ulong* color = _rowColor, strength = _rowStrength, white = _rowWhite, oneColor = _oneColor, oneStrength = _oneStrength, oneWhite = _oneWhite)
        {
            if (IsSide(s))
            {
                Look(s.Distances, 0, w, false, 0);
                for (int y = 0; y < h; y++)
                {
                    if (y % band == 0) Array.Fill(_oneColor, Pack(OnRing(s.Perimeter[y / band * Nodes(s)])));
                    Blend(s.Pixels + (long)y * w, 0, w, y & 3, oneColor, 0, strength, white, 1);
                }
                return;
            }
            // The ends go up to a multiple of four pixels, because the dither pattern repeats every four.
            int bend = Bend(s), left = Math.Min(w, bend + 3 & ~3), right = Math.Max(left, w - bend & ~3);
            for (int y = 0; y < h; y++)
            {
                if (y % band == 0) ColorRow(s, y / band);
                double dy = Math.Min(s.Y + y + 0.5, s.Display.Height - (s.Y + y + 0.5));
                int middle = Math.Min((int)(dy * Steps), _strength.Length - 1);
                Array.Fill(_oneStrength, _strength[middle]);
                Array.Fill(_oneWhite, _white[middle]);
                for (int x = bend; x < left; x++) (strength[x], white[x]) = (_strength[middle], _white[middle]);
                for (int x = right; x < w - bend; x++) (strength[x], white[x]) = (_strength[middle], _white[middle]);
                Look(s.Distances, y * bend, bend, false, 0);
                Look(s.Distances, y * bend, bend, true, w - 1);      // the far end mirrors the near one
                uint* row = s.Pixels + (long)y * w;
                Blend(row, 0, left, y & 3, color, 1, strength, white, 1);
                Blend(row, left, right, y & 3, color, 1, oneStrength, oneWhite, 0);
                Blend(row, right, w, y & 3, color, 1, strength, white, 1);
            }
        }
    }

    /// <summary>Paints a strip of the Liquid light.</summary>
    void Pour(GlowStrip s)
    {
        int w = s.Width, h = s.Height, band = Band(s), nodes = Nodes(s), last = _strength.Length - 1;
        if (_thin.Length < w + Node) _thin = new float[w + Node];
        fixed (ulong* color = _rowColor, strength = _rowStrength, white = _rowWhite, oneColor = _oneColor)
        fixed (float* thin = _thin)
        fixed (ushort* distances = s.Distances)
        {
            if (IsSide(s))
            {
                for (int y = 0; y < h; y += band)
                {
                    int rows = Math.Min(band, h - y);
                    ulong c = Pack(OnRing(s.Perimeter[y / band * nodes]));
                    if (c == 0) { new Span<uint>(s.Pixels + (long)y * w, rows * w).Clear(); continue; }
                    Array.Fill(_oneColor, c);
                    float by = Thin(s.Perimeter[y / band * nodes]);
                    // Only as far inwards as the light reaches here
                    int deep = Math.Min(w, (int)(last / by / Steps) + 5 & ~3), start = s.X == 0 ? 0 : w - deep & ~3, stop = s.X == 0 ? deep : w;
                    new Span<float>(thin + start, stop - start).Fill(by);
                    Shades(strength, white, start, stop, distances + start, 1, thin);
                    for (int k = 0; k < rows; k++)
                    {
                        uint* side = s.Pixels + (long)(y + k) * w;
                        new Span<uint>(side, start).Clear();
                        new Span<uint>(side + stop, w - stop).Clear();
                        Blend(side, start, stop, y + k & 3, oneColor, 0, strength, white, 1);
                    }
                }
                return;
            }
            int bend = Bend(s), from = w, to = 0;
            for (int y = 0; y < h; y++)
            {
                if (y % band == 0)
                {
                    ColorRow(s, y / band);
                    // The part of the row that has any light in it, in whole steps between samples
                    (from, to) = (w, 0);
                    int at = y / band * nodes;
                    float a = Thin(s.Perimeter[at]);
                    bool lit = Pack(OnRing(s.Perimeter[at])) != 0;
                    for (int x = 0; x < w; x += Node)
                    {
                        float b = Thin(s.Perimeter[++at]);
                        bool next = Pack(OnRing(s.Perimeter[at])) != 0;
                        for (int i = 0; i < Node; i++) thin[x + i] = a + (b - a) * i / Node;
                        if (lit || next) (from, to) = (Math.Min(from, x), Math.Min(w, x + Node));
                        (a, lit) = (b, next);
                    }
                }
                uint* row = s.Pixels + (long)y * w;
                new Span<uint>(row, w).Clear();
                float middle = (float)(Math.Min(s.Y + y + 0.5, s.Display.Height - (s.Y + y + 0.5)) * Steps);
                float Near(int x) => x < bend ? s.Distances[y * bend + x] : w - 1 - x < bend ? s.Distances[y * bend + w - 1 - x] : middle;
                int run = -1;                       // where the lit part being collected began
                for (int x = from; x < to; x += Node)
                {
                    int end = Math.Min(x + Node, to);
                    float near = Math.Min(Near(x), Near(end - 1)), thinnest = Math.Min(thin[x], thin[end - 1]);
                    if (near * thinnest >= last)
                    {
                        // The light does not reach this far in here.
                        if (run >= 0) { Blend(row, run, x, y & 3, color, 1, strength, white, 1); run = -1; }
                        continue;
                    }
                    if (run < 0) run = x;
                    if (x >= bend && end <= w - bend && end - x == Node)
                    {
                        // Between two samples the strength runs straight from one to the other.
                        int d0 = Math.Min((int)(middle * thin[x]), last), d1 = Math.Min((int)(middle * (end < w ? thin[end] : thin[x])), last);
                        Ramp(strength + x, _strength[d0], _strength[d1]);
                        Ramp(white + x, _white[d0], _white[d1]);
                        continue;
                    }
                    if (end <= bend) { Shades(strength, white, x, end, distances + y * bend + x, 1, thin); continue; }
                    if (x >= w - bend) { Shades(strength, white, x, end, distances + y * bend + w - 1 - x, -1, thin); continue; }
                    for (int i = x; i < end; i++)
                    {
                        int d = Math.Min((int)(Near(i) * thin[i]), last);
                        (strength[i], white[i]) = (_strength[d], _white[d]);
                    }
                }
                if (run >= 0) Blend(row, run, to, y & 3, color, 1, strength, white, 1);
            }
        }
    }

    float[] _thin = [];

    /// <summary>Looks up the strengths from one place in a row to another, for distances that are read forwards or backwards.</summary>
    void Shades(ulong* strength, ulong* white, int from, int to, ushort* distance, int step, float* thin)
    {
        int x = from, last = _strength.Length - 1;
        fixed (ulong* s = _strength, w = _white)
        {
            if (Wide)
            {
                var end = Vector256.Create(last);
                var turn = Vector256.Create(7, 6, 5, 4, 3, 2, 1, 0);
                for (; x + 8 <= to; x += 8, distance += 8 * step)
                {
                    var near = Avx2.ConvertToVector256Int32(step > 0 ? distance : distance - 7);
                    if (step < 0) near = Avx2.PermuteVar8x32(near, turn);
                    var d = Avx2.Min(Avx.ConvertToVector256Int32WithTruncation(Avx.Multiply(Avx.ConvertToVector256Single(near), Avx.LoadVector256(thin + x))), end);
                    Vector128<int> a = d.GetLower(), b = d.GetUpper();
                    Avx.Store(strength + x, Avx2.GatherVector256(s, a, 8));
                    Avx.Store(strength + x + 4, Avx2.GatherVector256(s, b, 8));
                    Avx.Store(white + x, Avx2.GatherVector256(w, a, 8));
                    Avx.Store(white + x + 4, Avx2.GatherVector256(w, b, 8));
                }
            }
            for (; x < to; x++, distance += step)
            {
                int d = Math.Min((int)(*distance * thin[x]), last);
                (strength[x], white[x]) = (s[d], w[d]);
            }
        }
    }

    /// <summary>Sixteen values in a straight line from one to another.</summary>
    static void Ramp(ulong* to, ulong a, ulong b)
    {
        const ulong all = 0x0001_0001_0001_0001;
        int v = (int)(a & 0xFFFF), step = (int)(b & 0xFFFF) - v;
        for (int i = 0; i < Node; i++) to[i] = (ulong)(v + (step * i >> 4)) * all;
    }

    /// <summary>One pixel worked out directly, to check the fast way against.</summary>
    internal uint Slowly(GlowStrip s, in GlowLook look, double reach, int x, int y)
    {
        double sx = s.X + x + 0.5, sy = s.Y + y + 0.5, w = s.Display.Width, h = s.Display.Height, corner = 14 * s.Display.Scale;
        double dx = Math.Min(sx, w - sx), dy = Math.Min(sy, h - sy), d = Math.Min(dx, dy);
        if (dx < corner && dy < corner) d = corner - Math.Sqrt((corner - dx) * (corner - dx) + (corner - dy) * (corner - dy));
        d = Math.Floor(Math.Max(0, d) * Steps) / Steps;
        if (look.Mode == GlowMode.Liquid)
        {
            int node = y / Band(s) * Nodes(s) + x / Node;
            d *= Thin(s.Perimeter[node]) + (Thin(s.Perimeter[node + 1]) - Thin(s.Perimeter[node])) * ((float)(x % Node) / Node);
        }
        double line = Math.Clamp(1.5 - d / look.Thickness, 0, 1) * look.Line, fade = Math.Clamp(1 - d / reach, 0, 1);
        double alpha = Math.Clamp(line + look.Halo * Math.Pow(2, -d / look.HaloLength) * fade * fade, 0, 1), white = alpha * line * 0.45;
        int at = y / Band(s) * Nodes(s) + x / Node;
        var c = OnRing(s.Perimeter[at]) + (OnRing(s.Perimeter[at + 1]) - OnRing(s.Perimeter[at])) * ((float)(x % Node) / Node);
        uint pixel = 0;
        for (int i = 0; i < 4; i++)
            pixel |= (uint)Math.Min(255, (c[i] * (alpha - white) + c[3] * white + Dither[y & 3, x & 3]) / 256) << 8 * i;
        return pixel;
    }

    void Look(ushort[] map, int from, int count, bool mirrored, int at)
    {
        int step = mirrored ? -1 : 1, last = _strength.Length - 1;
        for (int i = 0; i < count; i++, at += step)
        {
            int d = Math.Min(map[from + i], last);
            _rowStrength[at] = _strength[d];
            _rowWhite[at] = _white[d];
        }
    }

    void BuildTables(in GlowLook k, double reach)
    {
        int n = (int)(reach * Steps) + 2;
        if (_strength.Length != n) (_strength, _white) = (new ulong[n], new ulong[n]);
        const ulong all = 0x0001_0001_0001_0001;
        double decay = Math.Pow(2, -1 / (k.HaloLength * Steps)), halo = k.Halo;
        for (int i = 0; i < n; i++, halo *= decay)
        {
            double d = (double)i / Steps;
            double line = Math.Clamp(1.5 - d / k.Thickness, 0, 1) * k.Line;
            double fade = Math.Clamp(1 - d / reach, 0, 1);
            double alpha = Math.Clamp(line + halo * fade * fade, 0, 1) * 65535, heat = line * 0.45;   // the line runs a little whiter
            ulong white = (ulong)(alpha * heat);
            _white[i] = white * all;
            _strength[i] = ((ulong)alpha - white) * all;
        }
    }

    /// <summary>
    /// How far around the border each sample point is, 0 to 1, clockwise from the top left. Corners are treated as
    /// arcs, so a light travelling along this number turns them at an even speed and without a crease.
    /// </summary>
    public static float[] Around(GlowStrip s)
    {
        double w = s.Display.Width, h = s.Display.Height, r = Math.Min(s.Width, s.Height), arc = Math.PI / 2 * r;
        double top = w - 2 * r, side = h - 2 * r, all = 2 * top + 2 * side + 4 * arc;
        double At(double x, double y)
        {
            if (IsSide(s)) return x > w / 2 ? top + arc + (y - r) : 2 * top + side + 3 * arc + (h - r - y);
            bool upper = y < h / 2;
            y = upper ? Math.Min(y, r) : Math.Max(y, h - r);
            if (x >= r && x <= w - r) return upper ? x - r : top + side + 2 * arc + (w - r - x);
            bool right = x > w / 2;
            return (right, upper) switch
            {
                (true, true) => top + r * Math.Atan2(x - (w - r), r - y),
                (true, false) => top + arc + side + r * Math.Atan2(y - (h - r), x - (w - r)),
                (false, false) => 2 * top + side + 2 * arc + r * Math.Atan2(r - x, y - (h - r)),
                _ => 2 * top + 2 * side + 3 * arc + r * Math.Atan2(r - y, r - x),
            };
        }
        int nodes = Nodes(s), band = Band(s), bands = (s.Height + band - 1) / band;
        var map = new float[nodes * bands];
        for (int b = 0; b < bands; b++)
            for (int n = 0; n < nodes; n++) map[b * nodes + n] = (float)(At(Math.Min(s.X + n * Node + 0.5, w), s.Y + b * band + band / 2.0) / all);
        return map;
    }

    static int Nodes(GlowStrip s) => (s.Width - 1) / Node + 2;

    const int RingSize = 2048;
    /// <summary>Colour around the border, already multiplied by its brightness, which is also the fourth channel.</summary>
    readonly Vector128<float>[] _ring = new Vector128<float>[RingSize + 1];

    /// <summary>Works out this frame's colours. Call once, then Paint each strip.</summary>
    public void Prepare(in GlowLook k)
    {
        var a = Vector128.Create(k.Colors.A.B, k.Colors.A.G, k.Colors.A.R, 255f) * 257f;
        var b = Vector128.Create(k.Colors.B.B, k.Colors.B.G, k.Colors.B.R, 255f) * 257f;
        // The curves of Liquid take longer to work out, so every fourth point is exact and the rest lie straight in between.
        int step = k.Mode == GlowMode.Liquid ? 4 : 1;
        for (int i = 0; i < RingSize; i += step)
        {
            var (level, second) = Ring((double)i / RingSize, k);
            _ring[i] = (a + (b - a) * (float)second) * (float)level;
            if (k.Mode == GlowMode.Liquid) _thinner[i] = (float)(1 / Swell((double)i / RingSize, k));
        }
        _ring[RingSize] = _ring[0];
        _thinner[RingSize] = _thinner[0];
        for (int i = 0; step > 1 && i < RingSize; i += step)
            for (int j = 1; j < step; j++)
            {
                float p = (float)j / step;
                _ring[i + j] = _ring[i] + (_ring[i + step] - _ring[i]) * p;
                _thinner[i + j] = _thinner[i] + (_thinner[i + step] - _thinner[i]) * p;
            }
    }

    /// <summary>What to multiply distances with at each place, which is 1 over the thickness there.</summary>
    readonly float[] _thinner = new float[RingSize + 1];

    float Thin(float around)
    {
        float p = around * RingSize;
        int i = Math.Clamp((int)p, 0, RingSize - 1);
        return _thinner[i] + (_thinner[i + 1] - _thinner[i]) * (p - i);
    }

    /// <summary>Length of the Liquid light, in laps, and its thickness where it is at rest.</summary>
    const double Body = 0.66, Calm = 0.30;

    /// <summary>0 at both ends of the Liquid light, 1 in between.</summary>
    static double Ends(double x) => x is <= 0 or >= 1 ? 0 : Smooth(x / 0.24) * Smooth((1 - x) / 0.42);

    /// <summary>Thickness of the Liquid light at one point of the border, as a share of the most it reaches.</summary>
    internal static double Swell(double p, in GlowLook k)
    {
        double x = Behind(p, k.Lap) / Body, ends = Ends(x);
        // Three waves of different lengths and speeds never quite repeat.
        double w = k.Wave * 2 * Math.PI;
        double wave = 0.5 + 0.26 * Math.Sin(x * 25 + w) + 0.16 * Math.Sin(x * 41 - w * 0.62 + 1.3) + 0.08 * Math.Sin(x * 69 + w * 1.7 + 4);
        double bulge = Math.Pow(Math.Clamp(0.5 + 0.5 * Math.Sin(x * 19 + w * 0.8 + 2), 0, 1), 3);
        double thick = (0.13 + 0.50 * wave * wave * (1.6 - 0.6 * wave) + 0.44 * k.Bass * (0.20 + 0.80 * bulge)) * (0.30 + 0.70 * ends);
        double t = Smooth(k.Travel);
        return Math.Clamp(Calm + (thick - Calm) * t, 0.05, 1);
    }

    static double Smooth(double x) { x = Math.Clamp(x, 0, 1); return x * x * (3 - 2 * x); }

    /// <summary>Brightness and share of the second colour at one point of the border.</summary>
    internal static (double Level, double Second) Ring(double p, in GlowLook k)
    {
        // A-B-A-B around the border, shifted towards the favoured colour
        double wave = 0.5 + 0.5 * Math.Cos(4 * Math.PI * (p - k.Lap));
        double evenly = Math.Clamp(wave + (0.5 - k.Balance) * 1.25, 0, 1);
        if (k.Travel <= 0) return (1, evenly);

        double level, second;
        if (k.Mode == GlowMode.Liquid)
        {
            double x = Behind(p, k.Lap) / Body;
            level = Ends(x);
            // From one colour to the other along its length, with an edge that sways as if the two were mixing
            second = Smooth((x - k.Balance + 0.30 + 0.05 * Math.Sin(k.Wave * 2 * Math.PI + x * 9)) / 0.60);
        }
        else if (k.Mode == GlowMode.Chase)
        {
            double behind = Behind(p, k.Lap), tail = Tail(behind, 0.46);
            level = Dark + (1 - Dark) * tail;
            second = Smooth((behind / 0.46 - k.Balance + 0.25) / 0.5) * (behind < 0.5 ? 1 : 0);
        }
        else
        {
            double one = Tail(Behind(p, k.Lap), 0.14 + 0.24 * k.Balance), two = Tail(Behind(p, k.Lap + 0.5), 0.38 - 0.24 * k.Balance);
            level = Dark + (1 - Dark) * Math.Max(one, two);
            second = (two + 0.001) / (one + two + 0.002);
        }
        // Eases between an even border (paused) and the travelling light
        double t = Smooth(k.Travel);
        return (1 + (level - 1) * t, evenly + (second - evenly) * t);
    }

    const double Dark = 0.05, Front = 0.035;
    static double Behind(double p, double head) { double d = (head - p) % 1; return d < 0 ? d + 1 : d; }
    /// <summary>Full at the head, a long soft tail behind it, and a short soft front.</summary>
    static double Tail(double behind, double length)
    {
        if (behind > 1 - Front) return Smooth(1 - (1 - behind) / Front);
        double x = Math.Max(0, 1 - behind / length);
        return x * x;
    }

    /// <summary>The colour at one place around the border.</summary>
    Vector128<float> OnRing(float around)
    {
        float p = around * RingSize;
        int i = Math.Clamp((int)p, 0, RingSize - 1);
        return _ring[i] + (_ring[i + 1] - _ring[i]) * (p - i);
    }

    static ulong Pack(Vector128<float> color)
    {
        var v = Vector128.ConvertToInt32(color).AsUInt32();
        return Vector128.Narrow(v, v).AsUInt64().ToScalar();
    }

    /// <summary>The colours along one row, exact every few pixels and straight in between.</summary>
    void ColorRow(GlowStrip s, int band)
    {
        int w = s.Width, at = band * Nodes(s);
        Vector128<float> Next() => OnRing(s.Perimeter[at++]);
        fixed (ulong* color = _rowColor)
        {
            var c = Next();
            for (int x = 0; x < w; x += Node)
            {
                var next = Next();
                var step = (next - c) * (1f / Node);
                for (int i = x, end = Math.Min(x + Node, w); i < end; i++, c += step)
                    color[i] = Pack(c);
                c = next;
            }
        }
    }

    /// <summary>Two pixels, as eight 16-bit channels already reduced to 0..255.</summary>
    static Vector128<ushort> Two(ulong* color, ulong* strength, ulong* white, Vector128<ushort> dither)
    {
        var c = Vector128.Load(color).AsUInt16();
        // The fourth channel is the brightness at this point of the border; the white in the line follows it.
        var level = Sse2.ShuffleHigh(Sse2.ShuffleLow(c, 0xFF), 0xFF);
        return Sse2.ShiftRightLogical(Sse2.AddSaturate(Sse2.Add(
            Sse2.MultiplyHigh(c, Vector128.Load(strength).AsUInt16()),
            Sse2.MultiplyHigh(level, Vector128.Load(white).AsUInt16())), dither), 8);
    }

    /// <summary>Four pixels, the same way.</summary>
    static Vector256<ushort> Four(ulong* color, ulong* strength, ulong* white, Vector256<ushort> dither)
    {
        var c = Vector256.Load(color).AsUInt16();
        var level = Avx2.ShuffleHigh(Avx2.ShuffleLow(c, 0xFF), 0xFF);
        return Avx2.ShiftRightLogical(Avx2.AddSaturate(Avx2.Add(
            Avx2.MultiplyHigh(c, Vector256.Load(strength).AsUInt16()),
            Avx2.MultiplyHigh(level, Vector256.Load(white).AsUInt16())), dither), 8);
    }

    /// <summary>Draws the pixels from one place in a row up to another; the first must be a multiple of four.</summary>
    /// <param name="colors">1 if there is a colour for every pixel, 0 if four equal ones serve them all.</param>
    /// <param name="shades">The same for the strengths and whites.</param>
    void Blend(uint* row, int from, int to, int ditherRow, ulong* color, int colors, ulong* strength, ulong* white, int shades)
    {
        ulong Spread(int i) => Dither[ditherRow, i] * 0x0001_0001_0001_0001UL;
        Vector128<ushort> d0 = Vector128.Create(Spread(0), Spread(1)).AsUInt16(), d1 = Vector128.Create(Spread(2), Spread(3)).AsUInt16();
        int x = from;
        if (Wide)
        {
            var d = Vector256.Create(d0, d1);
            for (; x + 8 <= to; x += 8)
            {
                int c = x * colors, k = x * shades, c2 = (x + 4) * colors, k2 = (x + 4) * shades;
                var packed = Avx2.PackUnsignedSaturate(Four(color + c, strength + k, white + k, d).AsInt16(), Four(color + c2, strength + k2, white + k2, d).AsInt16());
                Avx2.Permute4x64(packed.AsUInt64(), 0b11_01_10_00).AsUInt32().Store(row + x);      // packing works on each half separately
            }
        }
        Vector128<uint> Next()
        {
            int c = x * colors, k = x * shades, c2 = (x + 2) * colors, k2 = (x + 2) * shades;
            return Sse2.PackUnsignedSaturate(Two(color + c, strength + k, white + k, d0).AsInt16(), Two(color + c2, strength + k2, white + k2, d1).AsInt16()).AsUInt32();
        }
        for (; x + 4 <= to; x += 4) Next().Store(row + x);
        if (x >= to) return;
        // The row buffers are longer than the row, so reading past its end is safe; writing is not.
        var rest = Next();
        for (int i = 0; x + i < to; i++) row[x + i] = rest[i];
    }
}
