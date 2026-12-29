namespace Afterglow.Dj;

/// <param name="Why">In a few words for the user.</param>
public sealed record SpotifyPick(SpotifyCard Song, string Why)
{
    /// <summary>The user wants it at this place.</summary>
    public bool Asked { get; init; }
}

/// <summary>Chooses the next song from what the user has said and done. Plain sums on this PC; nothing is sent anywhere.</summary>
public static class SpotifyBrain
{
    /// <summary>Lower is stricter, higher is more surprising.</summary>
    const double Surprise = 0.55;

    public static string Name(this Vibe t) => t == Vibe.LateNight ? "Late Night" : t.ToString();
    public static readonly Vibe[] All = [Vibe.Chill, Vibe.Party, Vibe.Hype, Vibe.Sad, Vibe.LateNight];

    /// <summary>What suits the time of day.</summary>
    public static (string Name, Vibe Fits, double Energy) TimeOf(DateTime now) => now.Hour switch
    {
        >= 5 and < 11 => ("the morning", Vibe.Chill, 2.5),
        >= 11 and < 17 => ("the afternoon", Vibe.Hype | Vibe.Chill, 3),
        >= 17 and < 22 => ("the evening", Vibe.Party | Vibe.Hype, 4),
        _ => ("late at night", Vibe.LateNight | Vibe.Chill, 2),
    };

    static double EnergyOf(Vibe mood) => mood switch { Vibe.Party => 4, Vibe.Hype => 4.7, Vibe.Chill or Vibe.Sad => 2, _ => 2.2 };

    /// <summary>With too little to go on, every song gets the same chance.</summary>
    public static bool Knows(IReadOnlyCollection<SpotifyCard> songs) => songs.Count(s => s.Told || s.Skips > 0 || s.Plays > 1) is var n && n >= Math.Min(4, Math.Max(2, songs.Count / 3));

    /// <param name="mood">None goes by the time of day.</param>
    internal static (double Score, string Why) Rate(SpotifyCard s, SpotifyCard? before, Vibe mood, DateTime now)
    {
        var time = TimeOf(now);
        var (fits, energy, place) = mood == Vibe.None ? (time.Fits, time.Energy, "fits " + time.Name) : (mood, EnergyOf(mood), mood.Name());
        if (place == "fits late at night") place = "fits the night";
        var reasons = new List<(double Weight, string Text)>();
        double sum = 0;
        void Say(double weight, string text) { sum += weight; if (weight > 0) reasons.Add((weight, text)); }
        if (s.Rating > 0) Say((s.Rating - 3) * 0.95, $"you gave it {s.Rating} stars");
        if (s.Vibes != Vibe.None) Say((s.Vibes & fits) != 0 ? (mood == Vibe.None ? 1.2 : 2.6) : mood == Vibe.None ? -0.3 : -1.6, place);
        if (s.Energy > 0)
        {
            Say(0.8 - 0.55 * Math.Abs(s.Energy - energy), $"energy {s.Energy}");
            // From one song to the next no big jumps
            if (before is { Energy: > 0 }) sum -= 0.35 * Math.Max(0, Math.Abs(s.Energy - before.Energy) - 1);
        }
        if (s.Skips > 0) sum -= 2.4 * s.Skips / (s.Skips + s.Plays + 1.0);
        if (s.Last is { } last)
        {
            double hours = Math.Max(0, (now - last).TotalHours);
            sum -= 2.2 * Math.Exp(-hours / 10);
            if (hours > 72) Say(0.4, "not heard for a while");
        }
        else if (s.Plays == 0) Say(0.3, "new to the DJ");
        return (sum, reasons.Count > 0 ? reasons.MaxBy(r => r.Weight).Text : "for a change");
    }

    /// <summary>The next songs, one after the other.</summary>
    /// <param name="played">Of this evening, the newest last.</param>
    /// <param name="keep">Already chosen; the rest comes after them.</param>
    public static List<SpotifyPick> Plan(IReadOnlyList<SpotifyCard> songs, IReadOnlyList<SpotifyCard> played, IReadOnlyList<SpotifyPick> keep, Vibe mood, DateTime now, Random dice, int count)
    {
        var made = new List<SpotifyPick>(keep);
        bool knows = Knows(songs);
        // Every song once before one comes again
        var round = new HashSet<SpotifyCard>(Round(songs, played));
        foreach (var k in keep) round.Add(k.Song);
        while (made.Count < Math.Min(count, Math.Max(1, songs.Count - 1)))
        {
            var before = made.Count > 0 ? made[^1].Song : played.Count > 0 ? played[^1] : null;
            var free = songs.Where(s => !round.Contains(s) && s.Rating != 1).ToList();
            if (free.Count == 0) free = [.. songs.Where(s => !round.Contains(s))];
            if (free.Count == 0)
            {
                // A new round, but not with the songs that have only just been
                var just = played.Concat(made.Select(m => m.Song)).Reverse().Distinct().Take(Math.Min(songs.Count / 2, 12)).ToHashSet();
                round = [.. just];
                free = [.. songs.Where(s => !just.Contains(s))];
                if (free.Count == 0) break;
            }
            if (before is not null && free.Where(s => !s.SameArtist(before)).ToList() is { Count: > 0 } others) free = others;
            var rated = free.Select(s => (Song: s, Of: Rate(s, before, mood, now))).ToList();
            double top = rated.Max(r => r.Of.Score);
            var weights = rated.Select(r => knows || r.Song.Told ? Math.Exp((r.Of.Score - top) / Surprise) : 1).ToList();
            double at = dice.NextDouble() * weights.Sum();
            int n = 0;
            while (n < rated.Count - 1 && (at -= weights[n]) > 0) n++;
            made.Add(new(rated[n].Song, knows ? rated[n].Of.Why : rated[n].Song.Rating > 3 ? rated[n].Of.Why : "smart shuffle"));
            round.Add(rated[n].Song);
        }
        return made;
    }

    /// <summary>The songs that have already had their turn since every song was played last.</summary>
    static IEnumerable<SpotifyCard> Round(IReadOnlyList<SpotifyCard> songs, IReadOnlyList<SpotifyCard> played)
    {
        var mine = songs.ToHashSet();
        var had = new HashSet<SpotifyCard>();
        foreach (var p in played.Where(mine.Contains))
        {
            had.Add(p);
            // Songs with one star don't hold up a new round.
            if (mine.All(m => had.Contains(m) || m.Rating == 1)) had = [.. played.Reverse().Distinct().Take(Math.Min(songs.Count / 2, 12)).Where(mine.Contains)];
        }
        return had;
    }
}
