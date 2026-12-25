using System.Diagnostics;
using System.Runtime.Intrinsics;
using Afterglow.Core;
using Afterglow.Glow;
using Afterglow.Services;

static class Bench
{
    public static void Run()
    {
        var d = Display.All()[0];
        int depth = 189;
        GlowStrip[] strips = [new(d, 0, 0, d.Width, depth), new(d, 0, d.Height - depth, d.Width, depth), new(d, 0, depth, depth, d.Height - 2 * depth), new(d, d.Width - depth, depth, depth, d.Height - 2 * depth)];
        var painter = new GlowPainter();
        Console.WriteLine($"AVX {Vector256.IsHardwareAccelerated}, {d.Width}x{d.Height} at {d.Scale}");
        foreach (var s in strips) s.Show(true);
        foreach (var mode in new[] { GlowMode.Chase, GlowMode.Liquid })
        for (int round = 0; round < 3; round++)
        {
            GlowLook Look(int i) => mode == GlowMode.Chase ? new(ColorPair.Default, i * 0.01, 4, 40, 0.004, 0.003, mode, 0.6, 1) : new(ColorPair.Default, i * 0.01, 14, 60, 0.004, 0.003, mode, 0.6, 1, i * 0.02, 0.5);
            double paint = 0, present = 0; int n = 60;
            for (int i = 0; i < n; i++)
                foreach (var s in strips)
                {
                    if (s == strips[0]) { long z = Stopwatch.GetTimestamp(); painter.Prepare(Look(i)); paint += (Stopwatch.GetTimestamp() - z) * 1000.0 / Stopwatch.Frequency; }
                    long a = Stopwatch.GetTimestamp();
                    painter.Paint(s, Look(i), depth);
                    long b = Stopwatch.GetTimestamp();
                    s.Present();
                    long c = Stopwatch.GetTimestamp();
                    paint += (b - a) * 1000.0 / Stopwatch.Frequency; present += (c - b) * 1000.0 / Stopwatch.Frequency;
                }
            Console.WriteLine($"{mode}, per frame: paint {paint / n:0.00} ms, present {present / n:0.00} ms");
        }
        var sw = Stopwatch.StartNew(); double x = 1; for (int i = 0; i < 200_000_000; i++) x = x * 1.0000001 + 1e-9; 
        Console.WriteLine($"200M multiply-adds: {sw.ElapsedMilliseconds} ms ({x:0})  (about 270 ms at 3 GHz)");
        foreach (var s in strips) s.Dispose();
    }
}
