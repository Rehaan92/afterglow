namespace Afterglow.Core;

/// <summary>
/// Turns the level of the bass into soft flashes on strong beats. There are never more than two in a second, whatever the music does,
/// and each one rises and sinks smoothly, so that it is comfortable to look at.
/// </summary>
public sealed class BeatFlash
{
    /// <summary>The least time between the starts of two flashes.</summary>
    public const double Apart = 0.5;
    /// <summary>A flash that has to wait this long would be off the beat, so it is left out; fast songs flash on every other beat.</summary>
    const double Late = 0.045;
    const double Rise = 0.09, Sink = 0.42, Strong = 0.55, Jump = 0.22;

    double _since = double.PositiveInfinity, _beat = double.PositiveInfinity, _usual, _from, _level;
    bool _armed = true;

    /// <summary>The strength of the flash that is showing, 0 to 1.</summary>
    /// <param name="bass">Loudness of the bass now, 0 to 1.</param>
    public double Next(double bass, double dt)
    {
        _since += dt;
        // A beat stands out from what the bass has been doing; a long deep note is only one beat.
        if (bass < Math.Max(0.35, _usual)) _armed = true;
        _beat += dt;
        if (_armed && bass > Strong && bass > _usual + Jump) (_beat, _armed) = (0, false);
        if (_beat <= Late && _since >= Apart) (_since, _from, _beat) = (0, _level, Late + 1);
        _usual += (bass - _usual) * (1 - Math.Exp(-dt / 0.45));
        double t = _since / Rise;
        _level = t < 1 ? _from + (1 - _from) * t * t * (3 - 2 * t) : Math.Exp(-Math.Pow((_since - Rise) / Sink, 1.5) * 2);
        return _level < 0.002 ? _level = 0 : _level;
    }
}
