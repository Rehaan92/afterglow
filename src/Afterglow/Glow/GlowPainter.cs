using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using Afterglow.Core;
using Afterglow.Services;

namespace Afterglow.Glow;

/// <summary>Everything that changes from frame to frame.</summary>
/// <param name="Lap">Where the light is around the border, in laps.</param>
/// <param name="Travel">0 for an even border, 1 when the light of Chase or Split travels.</param>
readonly record struct GlowLook(ColorPair Colors, double Lap, double Thickness, double HaloLength, double Line, double Halo,
    GlowMode Mode = GlowMode.Pulse, double Balance = 0.5, double Travel = 0);

/// <summary>
/// Computes the light: a bright line on a softly rounded edge, a halo that decays inwards, and a
/// gradient that travels around the border.
///
/// Each pixel is (colour x strength(distance) + white(distance)) x brightness(place on the border). Distances never change, so they are
/// worked out once; strengths come from a small table per frame; and the arithmetic is done on
/// 16-bit channels, eight pixels per step.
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

        bool side = IsSide(s);
        int band = Band(s);
        if (side) Look(s.Distances, 0, w, false, 0);
        for (int y = 0; y < h; y++)
        {
            if (y % band == 0) ColorRow(s, y / band);
            if (!side)
            {
                int bend = Bend(s);
                double dy = Math.Min(s.Y + y + 0.5, s.Display.Height - (s.Y + y + 0.5));
                int middle = Math.Min((int)(dy * Steps), _strength.Length - 1);
                Look(s.Distances, y * bend, bend, false, 0);
                Array.Fill(_rowStrength, _strength[middle], bend, w - 2 * bend);
                Array.Fill(_rowWhite, _white[middle], bend, w - 2 * bend);
                Look(s.Distances, y * bend, bend, true, w - 1);      // the far end mirrors the near one
            }
            Blend(s.Pixels + (long)y * w, w, y & 3);
        }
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
        for (int i = 0; i < RingSize; i++)
        {
            var (level, second) = Ring((double)i / RingSize, k);
            _ring[i] = (a + (b - a) * (float)second) * (float)level;
        }
        _ring[RingSize] = _ring[0];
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
        if (k.Mode == GlowMode.Chase)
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

    /// <summary>The colours along one row, exact every few pixels and straight in between.</summary>
    void ColorRow(GlowStrip s, int band)
    {
        int w = s.Width, at = band * Nodes(s);
        Vector128<float> Next()
        {
            float p = s.Perimeter[at++] * RingSize;
            int i = Math.Clamp((int)p, 0, RingSize - 1);
            return _ring[i] + (_ring[i + 1] - _ring[i]) * (p - i);
        }
        fixed (ulong* color = _rowColor)
        {
            var c = Next();
            for (int x = 0; x < w; x += Node)
            {
                var next = Next();
                var step = (next - c) * (1f / Node);
                for (int i = x, end = Math.Min(x + Node, w); i < end; i++, c += step)
                {
                    var v = Vector128.ConvertToInt32(c);
                    color[i] = Vector128.Narrow(v.AsUInt32(), v.AsUInt32()).AsUInt64().ToScalar();
                }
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

    void Blend(uint* row, int w, int ditherRow)
    {
        ulong Spread(int i) => Dither[ditherRow, i] * 0x0001_0001_0001_0001UL;
        var d0 = Vector128.Create(Spread(0), Spread(1)).AsUInt16();
        var d1 = Vector128.Create(Spread(2), Spread(3)).AsUInt16();
        fixed (ulong* color = _rowColor, strength = _rowStrength, white = _rowWhite)
        {
            int x = 0;
            for (; x + 4 <= w; x += 4)
                Sse2.PackUnsignedSaturate(Two(color + x, strength + x, white + x, d0).AsInt16(), Two(color + x + 2, strength + x + 2, white + x + 2, d1).AsInt16()).AsUInt32().Store(row + x);
            if (x == w) return;
            // The row buffers are longer than the row, so reading past its end is safe; writing is not.
            var rest = Sse2.PackUnsignedSaturate(Two(color + x, strength + x, white + x, d0).AsInt16(), Two(color + x + 2, strength + x + 2, white + x + 2, d1).AsInt16()).AsUInt32();
            for (int i = 0; x + i < w; i++) row[x + i] = rest[i];
        }
    }
}
