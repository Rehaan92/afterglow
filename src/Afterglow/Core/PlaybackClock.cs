namespace Afterglow.Core;

/// <summary>
/// Turns the sparse position reports players send into a smooth, monotonic song clock.
/// Small corrections are blended in; large ones (seeks) jump immediately.
/// </summary>
public sealed class PlaybackClock(Func<double> now)
{
    const double SnapThreshold = 0.5, BlendTime = 0.6;
    double _anchorPos, _anchorTime = now(), _error, _rate = 1;

    public bool Playing { get; private set; }
    public double Duration { get; set; }

    public double Position
    {
        get
        {
            double p = _anchorPos;
            if (Playing)
            {
                double dt = now() - _anchorTime;
                p += dt * _rate + _error * Math.Exp(-dt / BlendTime);
            }
            return Math.Max(0, Duration > 0 ? Math.Min(p, Duration) : p);
        }
    }

    public void Report(double position, double rate = 1)
    {
        double diff = Position - position;
        _error = Playing && Math.Abs(diff) < SnapThreshold ? diff : 0;
        _anchorPos = position;
        _anchorTime = now();
        _rate = rate > 0 ? rate : 1;
    }

    public void SetPlaying(bool playing)
    {
        if (playing == Playing) return;
        double p = Position;
        Playing = playing;
        _anchorPos = p;
        _anchorTime = now();
        _error = 0;
    }

    public void Reset(double position = 0)
    {
        _anchorPos = position;
        _anchorTime = now();
        _error = 0;
    }
}
