using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using Afterglow.Core;

namespace Afterglow.Glow;

/// <summary>Everything that changes from frame to frame.</summary>
readonly record struct GlowLook(ColorPair Colors, double Angle, double Thickness, double HaloLength, double Line, double Halo);

/// <summary>
/// Computes the light: a bright line on a softly rounded edge, a halo that decays inwards, and a
/// gradient that travels around the border.
///
/// Each pixel is colour x strength(distance) + white(distance). Distances never change, so they are
/// worked out once; strengths come from a small table per frame; and the arithmetic is done on
/// 16-bit channels, eight pixels per step.
/// </summary>
sealed unsafe class GlowPainter
{
    const int Steps = 4;            // table entries per pixel of distance
    const int Band = 8;             // rows that share one colour calculation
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
        if (side) Look(s.Distances, 0, w, false, 0);
        for (int y = 0; y < h; y++)
        {
            if (y % Band == 0) ColorRow(s, y + Band / 2.0, look);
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

    /// <summary>The gradient along one row, exact every few pixels and straight in between.</summary>
    void ColorRow(GlowStrip s, double row, in GlowLook k)
    {
        var (a, b) = k.Colors;
        var from = Vector128.Create(a.B, a.G, a.R, 255f) * 257f;
        var delta = Vector128.Create(b.B, b.G, b.R, 255f) * 257f - from;
        double midX = s.Display.Width / 2.0, midY = s.Display.Height / 2.0;
        double cos = Math.Cos(2 * k.Angle), sin = Math.Sin(2 * k.Angle);
        double uy = (s.Y + row - midY) / midY;

        // Doubled angles give an A-B-A-B gradient around the border without a seam.
        Vector128<float> At(int x)
        {
            double ux = (s.X + x + 0.5 - midX) / midX, x2 = ux * ux, y2 = uy * uy;
            return from + delta * (float)(0.5 + 0.5 * ((x2 - y2) * cos + 2 * ux * uy * sin) / (x2 + y2));
        }

        int w = s.Width;
        fixed (ulong* color = _rowColor)
        {
            var c = At(0);
            for (int x = 0; x < w; x += Node)
            {
                var next = At(x + Node);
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
    static Vector128<ushort> Two(ulong* color, ulong* strength, ulong* white, Vector128<ushort> dither) =>
        Sse2.ShiftRightLogical(Sse2.AddSaturate(Sse2.Add(
            Sse2.MultiplyHigh(Vector128.Load(color).AsUInt16(), Vector128.Load(strength).AsUInt16()),
            Vector128.Load(white).AsUInt16()), dither), 8);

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
