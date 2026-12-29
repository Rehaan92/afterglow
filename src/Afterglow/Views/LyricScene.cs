using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Afterglow.Core;

namespace Afterglow.Views;

/// <summary>What a scene needs to know about the place it is drawn in.</summary>
/// <param name="Unit">1.0 on a 1080-high screen, so proportions hold on any monitor.</param>
/// <param name="Free">Clear of the clock and the side buttons.</param>
/// <param name="Taken">The clock and the controls themselves.</param>
/// <param name="TextSize">The user's choice, 1 is normal.</param>
/// <param name="Moved">The user has put the lyrics somewhere, so everything stays inside Free.</param>
sealed record StageLayout(double Width, double Height, double Unit, Rect Free, double MiddleY, IReadOnlyList<Rect> Taken, TextFace Face, double TextSize, bool Moved = false)
{
    /// <summary>The part of the free space that has this middle. Near an edge it gets narrower, but never too narrow to read, and it never leaves the free space.</summary>
    public static Rect Around(Rect free, double x, double y, double leastWidth, double leastHeight)
    {
        double w = Math.Min(free.Width, Math.Max(leastWidth, 2 * Math.Min(x - free.X, free.Right - x))), h = Math.Min(free.Height, Math.Max(leastHeight, 2 * Math.Min(y - free.Y, free.Bottom - y)));
        return new Rect(Within(x - w / 2, free.X, free.Right - w), Within(y - h / 2, free.Y, free.Bottom - h), w, h);
    }

    /// <summary>Like Math.Clamp, for limits that are calculated. Rounding can put them the wrong way round by a hair, and Math.Clamp makes an error of that.</summary>
    public static double Within(double value, double least, double most) => Math.Max(least, Math.Min(value, most));
}

/// <summary>One moment of a song.</summary>
/// <param name="T">Song time, already a little ahead so that words have arrived when they are sung.</param>
/// <param name="Now">Clock time, for things that move while nothing is sung.</param>
/// <param name="Drawing">False when only this one frame is drawn, so nothing may be left half-way.</param>
readonly record struct Moment(double T, double Now, Color Color, ColorPair Colors, bool Drawing);

/// <summary>
/// Something on the lyrics stage. A scene follows from the song time alone, so seeking, pausing and
/// showing it on several screens at once just work.
/// </summary>
abstract class LyricScene : Canvas
{
    public abstract void Update(in Moment m);

    /// <summary>Seconds it takes to fade when the next scene has come, and whether it rises meanwhile.</summary>
    internal virtual double ExitTime => 0.28;
    internal virtual bool Lifts => true;

    protected static double Smooth(double x) { x = Math.Clamp(x, 0, 1); return x * x * (3 - 2 * x); }
    protected static double Mix(double a, double b, double p) => a + (b - a) * p;

    /// <summary>For the checks: everything on screen, with its place now.</summary>
    internal virtual IEnumerable<(int Index, Rect Where, double Opacity)> Shown => [];
}
