namespace Afterglow.Core;

public enum Page { Cover, Lyrics }
public enum LyricsState { Looking, Found, None, Offline }

/// <summary>Decides whether the full-screen view shows the cover or the lyrics. Knows nothing about windows, so it can be tested with a pretend clock.</summary>
public sealed class CoverFlow(Func<double> now)
{
    /// <summary>A song that the user chose needs a moment to start.</summary>
    const double Starting = 6;
    double _since = double.NegativeInfinity, _chosen = double.NegativeInfinity;
    bool _playing, _asked;

    /// <summary>How long the cover stays before its lyrics.</summary>
    public double CoverSeconds { get; set; } = 2;
    public LyricsState Lyrics { get; set; }
    /// <summary>The cover was opened on purpose during a song, so it stays until lyrics are asked for.</summary>
    public bool Pinned { get; private set; }

    /// <summary>Leave out pauses shorter than half a second (see MediaSource.SteadyPlaying).</summary>
    public void SetPlaying(bool playing)
    {
        if (playing == _playing) return;
        _playing = playing;
        if (playing) _since = now(); else _asked &= Chose && (_since < _chosen || now() - _since < 1.5);          // the gap before a chosen song starts is no pause
    }

    /// <summary>Something was asked for. Windows that are not drawing just now need to know.</summary>
    public event Action? Changed;

    bool Chose => now() - _chosen < Starting;

    public void NewSong() { (_since, _asked, Lyrics) = (now(), Chose, LyricsState.Looking); Changed?.Invoke(); }
    /// <summary>The user changes the song, which leads straight to its lyrics.</summary>
    public void Chosen() { _chosen = now(); AskLyrics(); }
    public void AskLyrics() { (_asked, Pinned) = (true, false); Changed?.Invoke(); }
    public void AskCover() { (_asked, Pinned, _chosen) = (false, _playing, double.NegativeInfinity); Changed?.Invoke(); }
    /// <summary>The view was opened by itself, for example when the app starts.</summary>
    public void Opened() { (_since, _asked, Pinned) = (now(), false, false); Changed?.Invoke(); }

    public Page Page =>
        Lyrics is LyricsState.None or LyricsState.Offline ? Page.Cover
        : _asked ? Page.Lyrics
        : _playing && !Pinned && Lyrics == LyricsState.Found && now() - _since >= CoverSeconds ? Page.Lyrics
        : Page.Cover;
}
