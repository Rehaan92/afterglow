using System.Text.Json.Serialization;

namespace Afterglow.Dj;

[JsonConverter(typeof(JsonStringEnumConverter))] public enum PickMode { Smart, Keep, Endless }
[JsonConverter(typeof(JsonStringEnumConverter))] public enum Mood { Surprise, Chill, Party, Workout, LateNight, Focus }
[JsonConverter(typeof(JsonStringEnumConverter))] public enum EnergyPlan { Steady, BuildUp, Wave, CoolDown }

/// <summary>A song that waits for its turn.</summary>
public sealed class QueueItem(DjSong song)
{
    public DjSong Song { get; } = song;
    /// <summary>Keeps its place; the picker works around it.</summary>
    public bool Locked { get; set; }
    /// <summary>The DJ has added it from the library.</summary>
    public bool Added { get; init; }
    /// <summary>Why it is here, in a few words.</summary>
    public string Reason { get; set; } = "";
    /// <summary>It is at its place because of a request in words, so the next request may move it again.</summary>
    public bool Asked { get; set; }
    public QueueItem Copy() => new(Song) { Locked = Locked, Added = Added, Reason = Reason, Asked = Asked };
}

/// <param name="Nudge">More or less energy, from the buttons: -1 to 1.</param>
/// <param name="Played">How many songs the set has had.</param>
/// <param name="From">The energy that the set began with.</param>
/// <param name="Rules">What was asked for in words.</param>
public sealed record PickWish(PickMode Mode = PickMode.Smart, Mood Mood = Mood.Surprise, EnergyPlan Plan = EnergyPlan.Steady, double Nudge = 0, double Adventure = 0.4, int Played = 0, double From = 0.5, Rules? Rules = null);

/// <summary>Chooses the order of the songs, without any help from the internet.</summary>
public static class Picker
{
    public const int Ahead = 5;
    /// <summary>How many beginnings of an order are followed at once.</summary>
    const int Width = 8;

    public static string Name(this Mood m) => m switch { Mood.LateNight => "Late Night", Mood.Surprise => "Surprise Me", _ => m.ToString() };
    public static string Name(this EnergyPlan p) => p switch { EnergyPlan.BuildUp => "Build Up", EnergyPlan.CoolDown => "Cool Down", _ => p.ToString() };
    public static string Name(this PickMode m) => m switch { PickMode.Smart => "Smart Order", PickMode.Keep => "Keep My Order", _ => "Endless" };

    /// <summary>The energy that a mood asks for, and the speeds that suit it.</summary>
    static (double Energy, double Slow, double Fast) Of(Mood m) => m switch
    {
        Mood.Chill => (0.32, 60, 112), Mood.Party => (0.72, 100, 134), Mood.Workout => (0.85, 118, 180), Mood.LateNight => (0.40, 70, 118), Mood.Focus => (0.36, 60, 126), _ => (0.55, 60, 180),
    };

    /// <summary>The energy that the song with this number should have, 0..1.</summary>
    /// <param name="n">Counted from the beginning of the set.</param>
    /// <param name="length">How many songs the set will have, as far as is known.</param>
    public static double Target(PickWish w, int n, int length)
    {
        double middle = w.Rules?.Energy ?? (w.Mood == Mood.Surprise ? w.From : Of(w.Mood).Energy), t = Math.Clamp(n / (double)Math.Max(1, length - 1), 0, 1);
        double v = w.Plan switch
        {
            EnergyPlan.BuildUp => middle - 0.22 + 0.44 * t, EnergyPlan.CoolDown => middle + 0.22 - 0.44 * t, EnergyPlan.Wave => middle + 0.2 * Math.Sin(n * 2 * Math.PI / 6), _ => middle,
        };
        return Math.Clamp(v + 0.35 * w.Nudge, 0.02, 0.98);
    }

    static bool SameArtist(DjSong a, DjSong b)
    {
        static string First(string s) { s = s.ToLowerInvariant(); foreach (string cut in new[] { " feat", " ft", " & ", ", ", ";", " x ", "/" }) { int i = s.IndexOf(cut, StringComparison.Ordinal); if (i > 0) s = s[..i]; } return s.Trim(); }
        return a.Artist.Length > 0 && First(a.Artist) == First(b.Artist);
    }

    /// <summary>How well a song follows another one; higher is better.</summary>
    /// <param name="same">The same artist twice in a row is fine.</param>
    public static double Score(DjSong? before, DjSong next, PickWish w, double target, bool same = false)
    {
        double wild = w.Adventure + (w.Mood == Mood.Surprise ? 0.2 : 0), s = 0.25 * wild * Planner.Chance(before?.Id + next.Id + "pick");
        if (w.Rules is { } rules) s += rules.Bonus(next);
        if (!same && before is not null && SameArtist(before, next)) s -= 3;
        // Not scanned yet: it is played when nothing better is known.
        if (next.Facts is not { } f) return s - (next.Problem is null ? 1.4 : 50);
        s -= 1.5 * Math.Abs(f.Energy - target);
        var (_, slow, fast) = Of(w.Mood);
        if (w.Mood != Mood.Surprise)
        {
            if (f.HasBeat) s -= Math.Min(0.35, 0.012 * Math.Max(0, Math.Max(slow - f.Bpm, f.Bpm - fast)));
            else s += w.Mood is Mood.Party or Mood.Workout ? -0.35 : 0;
            if (w.Mood == Mood.LateNight) s += 0.12 * ((f.Minor ? 1 : 0) - f.Brightness);
            // Words distract
            if (w.Mood == Mood.Focus) s -= 0.5 * f.Voice.Sum(v => v.Length) / Math.Max(1, f.Duration);
        }
        if (before?.Facts is not { } b) return s;
        double off = b.HasBeat && f.HasBeat ? Math.Abs(Tempo.Ratio(b.Bpm, f.Bpm, out _) - 1) : 0.12;
        s += (1 - 0.4 * wild) * (off <= Tempo.Most ? 0.5 - 2.5 * off : off <= 2 * Tempo.Most ? 0.12 : -0.15 * Math.Min(2, off / 0.2));
        s += 0.45 * (1 - 0.3 * wild) * (Keys.Match(b, f) - 0.6);
        return s;
    }

    /// <summary>A few words that say why.</summary>
    public static string Reason(DjSong? before, DjSong next, PickWish w)
    {
        if (next.Facts is not { } f) return next.Problem ?? "still being scanned";
        if (before?.Facts is not { } b) return w.Mood == Mood.Surprise ? "a good start" : $"a good start for {w.Mood.Name()}";
        var words = new List<string>();
        if (b.HasBeat && f.HasBeat)
        {
            double r = Tempo.Ratio(b.Bpm, f.Bpm, out double fold), off = Math.Abs(r - 1);
            string how = off < 0.006 ? "same speed" : off <= Tempo.Most ? "similar speed" : r < 1 ? "faster" : "slower";
            words.Add(fold == 1 || off > Tempo.Most ? how : fold < 1 ? "double speed, same beat" : "half speed, same beat");
        }
        else if (!f.HasBeat) words.Add("no clear beat");
        double e = f.Energy - b.Energy;
        if (e > 0.05) words.Add("more energy"); else if (e < -0.05) words.Add("calmer"); else if (words.Count == 0) words.Add("same energy");
        if (words.Count < 2 && b.Key >= 0 && f.Key >= 0 && Keys.Match(b, f) > 0.72) words.Add(b.Key == f.Key && b.Minor == f.Minor ? "same key" : "keys that fit");
        return string.Join(", ", words.Take(2));
    }

    /// <summary>Puts the queue in order. Locked songs keep their places.</summary>
    /// <param name="keep">This many at the front stay as they are, for example because they are on a deck already.</param>
    /// <param name="not">Songs that are not wanted first right now.</param>
    public static List<QueueItem> Order(DjSong? now, IReadOnlyList<QueueItem> queue, PickWish w, int keep = 0, IReadOnlySet<string>? not = null)
    {
        var list = queue.ToList();
        if (w.Mode != PickMode.Keep && list.Count > 0)
        {
            int depth = Math.Min(Ahead, list.Count), length = w.Mode == PickMode.Endless ? 15 : w.Played + list.Count;
            bool Fixed(int i) => i < keep || list[i].Locked;
            // The best few beginnings are followed further, so that a good next song does not lead into a dead end.
            var ways = new List<(double Score, List<int> Order)> { (0, []) };
            var free = Enumerable.Range(0, list.Count).Where(i => !Fixed(i)).ToList();
            for (int place = 0; place < depth; place++)
            {
                double target = Target(w, w.Played + place, length);
                var next = new List<(double Score, List<int> Order)>();
                foreach (var (score, order) in ways)
                {
                    var before = order.Count > 0 ? list[order[^1]].Song : now;
                    foreach (int i in Fixed(place) ? [place] : free)
                        if (!order.Contains(i)) next.Add((score + (Score(before, list[i].Song, w, target) - (place == 0 && not?.Contains(list[i].Song.Id) == true ? 4 : 0)) * (1 - 0.1 * place), [.. order, i]));
                }
                if (next.Count == 0) break;
                ways = [.. next.OrderByDescending(x => x.Score).Take(Width)];
            }
            var best = ways[0].Order;
            var rest = Enumerable.Range(0, list.Count).Except(best).ToList();
            var done = new QueueItem?[list.Count];
            for (int i = 0; i < best.Count; i++) done[i] = list[best[i]];
            foreach (int i in rest.Where(i => list[i].Locked)) done[i] ??= list[i];
            foreach (int i in rest.Where(i => !done.Contains(list[i]))) done[Array.IndexOf(done, null)] = list[i];
            list = [.. done.Select(x => x!)];
        }
        var last = now;
        for (int i = 0; i < list.Count; i++)
        {
            if (i < Ahead) list[i].Reason = Reason(last, list[i].Song, w);
            last = list[i].Song;
        }
        return list;
    }

    /// <summary>Songs from the library for a queue that is nearly empty.</summary>
    /// <param name="recent">What was played lately, newest last.</param>
    public static List<DjSong> More(DjSong? last, IEnumerable<DjSong> library, IEnumerable<DjSong> queued, IReadOnlyList<string> recent, PickWish w, int count)
    {
        var used = queued.Select(s => s.Id).ToHashSet();
        if (last is not null) used.Add(last.Id);
        var all = library.Where(s => s.Problem is null && !used.Contains(s.Id)).ToList();
        // Only what was asked for, as long as there is any of it.
        if (w.Rules is { } rules && all.Any(rules.Allows)) all.RemoveAll(s => !rules.Allows(s));
        bool same = w.Rules?.Only.Any(t => t.Kind is "artist" or "album") == true;
        // Scanned songs first; the others only if there is nothing else.
        if (all.Count(s => s.Facts is not null) >= count) all.RemoveAll(s => s.Facts is null);
        var picked = new List<DjSong>();
        while (picked.Count < count && all.Count > 0)
        {
            double target = Target(w, w.Played + queued.Count() + picked.Count, 15);
            // What was heard a short while ago comes last, however well it fits.
            double Old(DjSong s) { int i = -1; for (int k = recent.Count - 1; k >= 0; k--) if (recent[k] == s.Id) { i = recent.Count - 1 - k; break; } return i < 0 ? 0 : -2.5 / (1 + i / 12.0); }
            var best = all.MaxBy(s => Score(last, s, w, target, same) + Old(s))!;
            picked.Add(best);
            all.Remove(best);
            last = best;
        }
        return picked;
    }
}
