namespace Afterglow.Core;

/// <summary>
/// A song that was chosen here is shown at once, before the player has changed to it. Until then the player still
/// names the song before, and this decides whether its report is old, confirms the guess, or is something else.
/// </summary>
public sealed class SongGuess(Func<double> now)
{
    /// <summary>After this the player is believed whatever it says.</summary>
    public const double Patience = 6;
    readonly HashSet<string> _left = [], _passing = new(StringComparer.OrdinalIgnoreCase);
    double _until;

    public Track? Song { get; private set; }

    /// <param name="current">The song that is shown now, which may be a guess itself when songs are skipped quickly.</param>
    /// <param name="passing">Titles that the player goes through on its way there.</param>
    public void Start(Track song, Track? current, IEnumerable<string>? passing = null)
    {
        if (Song is null) { _left.Clear(); _passing.Clear(); }
        foreach (var title in passing ?? []) _passing.Add(title.Trim());
        if (current is not null) _left.Add(current.Key);
        _left.Remove(song.Key);
        (Song, _until) = (song, now() + Patience);
    }

    public void Stop() => Song = null;

    public enum Answer { None, Old, Right, Wrong }

    public Answer Hear(Track reported)
    {
        if (Song is not { } song) return Answer.None;
        // Players name the artists differently, so the title is enough.
        bool right = string.Equals(reported.Title.Trim(), song.Title.Trim(), StringComparison.OrdinalIgnoreCase);
        if (!right && now() < _until && (_left.Contains(reported.Key) || _passing.Contains(reported.Title.Trim()))) return Answer.Old;
        Song = null;
        return right ? Answer.Right : Answer.Wrong;
    }
}
