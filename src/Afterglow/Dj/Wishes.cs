namespace Afterglow.Dj;

/// <summary>Finds the songs for a request, from the queue and the library.</summary>
public static class Wishes
{
    /// <param name="Rules">What goes on after the songs that were chosen.</param>
    public sealed record Plan(List<(DjSong Song, string Reason)> Songs, Rules Rules, Mood? Mood, List<string> Notes);

    const int Most = 60;

    /// <param name="left">Seconds until the song that plays is over.</param>
    /// <param name="recent">Ids of the songs that were played, newest last.</param>
    public static Plan Choose(Request r, DjSong? now, double left, IReadOnlyList<DjSong> queue, IReadOnlyList<DjSong> library, IReadOnlyList<string> recent, PickWish w, Rules old)
    {
        var notes = new List<string>();
        var asked = r.Stages.SelectMany(s => s.Want).ToList();
        Mood? mood = r.Stages.LastOrDefault()?.Mood;

        // What still counts of the earlier requests: "no rap" until somebody asks for rap.
        var before = r.Forget ? Rules.None : old;
        bool feels = r.Stages.Any(s => s.Asks);
        static IReadOnlyList<Taste> Join(IEnumerable<Taste> a, IEnumerable<Taste> b) => [.. a.Concat(b).DistinctBy(t => t.Id)];
        var wantedIds = asked.Concat(r.Only).Select(t => t.Id).ToHashSet();
        var bans = r.Never.Concat(r.Less).Select(t => t.Id).ToHashSet();
        var onlyKinds = r.Only.Select(t => t.Kind).ToHashSet();
        // A new "sad songs" also ends "only happy songs".
        var rules = new Rules
        {
            Never = Join(before.Never.Where(t => !wantedIds.Contains(t.Id)), r.Never),
            Only = Join(before.Only.Where(t => !onlyKinds.Contains(t.Kind) && !bans.Contains(t.Id) && (wantedIds.Contains(t.Id) || !asked.Any(a => a.Kind == t.Kind))), r.Only),
            Less = Join(before.Less.Where(t => !wantedIds.Contains(t.Id)), r.Less),
            Like = asked.Count > 0 || mood is not null ? [] : [.. before.Like.Where(t => !bans.Contains(t.Id))],
            Energy = mood is not null ? null : before.Energy,
        };

        var pool = queue.Concat(library).Where(s => s.Problem is null && s.Id != now?.Id).DistinctBy(s => s.Id).ToList();
        var queued = queue.Select(s => s.Id).ToHashSet();
        var old2 = new Dictionary<string, int>();
        for (int i = 0; i < recent.Count; i++) old2[recent[i]] = recent.Count - 1 - i;
        var picked = new List<(DjSong Song, string Reason)>();
        var used = new HashSet<string>();
        DjSong? last = now;

        // Songs that were asked for by name come first.
        foreach (var s in r.Play.DistinctBy(s => s.Id))
        {
            if (s.Id == now?.Id) { notes.Add($"\u201C{s.Title}\u201D is playing already."); continue; }
            if (s.Problem is { } why) { notes.Add($"\u201C{s.Title}\u201D can\u2019t be played: {char.ToLowerInvariant(why[0])}{why[1..]}."); continue; }
            picked.Add((s, "you asked for it"));
            used.Add(s.Id);
            last = s;
        }

        double at = now?.Facts?.Energy ?? Picker.Target(w with { Rules = before }, w.Played, 15);
        double level = before.Energy is { } e0 && r.Stages.Count > 0 && r.Stages[0].Push is var p0 && p0 != 0 ? p0 < 0 ? Math.Min(at, e0) : Math.Max(at, e0) : at;
        double waited = left;
        // Emptied by "no ...": there has to be something to play all the same.
        var stages = r.Stages.ToList();
        if (stages.Count == 0 && (r.Only.Count > 0 || (r.Never.Count > 0 || r.Less.Count > 0) && queue.Count(rules.Allows) < 2)) stages.Add(new Stage { Songs = Picker.Ahead });

        for (int n = 0; n < stages.Count && picked.Count < Most; n++)
        {
            var g = stages[n];
            bool final = n == stages.Count - 1;
            var m = g.Mood ?? w.Mood;
            // Where the energy goes in this part
            double from = level, to = level;
            if (g.Mood is { } gm) from = to = g.Energy ?? Picker.Target(new PickWish(Mood: gm, From: level), 0, 15);
            else if (g.Energy is { } ge) from = to = ge;
            if (g.Push != 0) from = to = Math.Clamp(to + 0.65 * g.Push, 0.08, 0.95);
            if (g.Ramp == EnergyPlan.BuildUp) { from = Math.Min(from, 0.6); to = g.RampTo ?? Math.Clamp(from + 0.35, 0.72, 0.95); }
            else if (g.Ramp == EnergyPlan.CoolDown) to = g.RampTo ?? Math.Clamp(from - 0.35, 0.1, 0.34);
            level = to;

            // "sad rock": both, if there is any; otherwise as near as it gets
            var fit = pool.Where(s => !used.Contains(s.Id) && rules.Allows(s)).ToList();
            bool strict = g.Want.Count > 0;
            if (strict)
            {
                var all = fit.Where(s => Taste.All(g.Want, s)).ToList();
                if (all.Count == 0)
                {
                    foreach (var kind in g.Want.GroupBy(t => t.Kind))
                        if (!pool.Any(s => kind.Any(t => t.Fits(s)))) notes.Add(None(string.Join(" or ", kind.Select(t => t.Name)), kind.Key, pool));
                    if (notes.Count == 0) notes.Add($"I found no songs that are all of that: {string.Join(", ", g.Want.Select(t => t.Name))}.");
                    if (g.Want.Count == 1 || !fit.Any(s => Taste.Any(g.Want, s))) { if (!g.Asks || g.Push == 0 && g.Energy is null && g.Ramp is null && g.Pace == 0 && g.Mood is null) continue; strict = false; }
                    else fit = [.. fit.Where(s => Taste.Any(g.Want, s))];
                }
                else fit = all;
            }
            if (fit.Count == 0)
            {
                if (rules.Only.Count > 0) foreach (var kind in rules.Only.GroupBy(t => t.Kind)) if (!pool.Any(s => kind.Any(t => t.Fits(s)))) notes.Add(None(string.Join(" or ", kind.Select(t => t.Name)), kind.Key, pool));
                if (notes.Count == 0) notes.Add("I found nothing in your library for that.");
                continue;
            }
            // Songs that are still being measured: only if nothing else is there, or if their files say what they are
            if (fit.Count(s => s.Facts is not null) >= 3) fit.RemoveAll(s => s.Facts is null);

            int many = g.Songs ?? (g.Seconds is not null ? Most : !final ? 4 : strict || g.Ramp is not null || rules.Only.Count > 0 ? 8 : Picker.Ahead);
            // The change begins before a song is over, so each fills a little less than its length.
            static double Fills(DjSong s) => Math.Max(20, (s.Facts is { } f ? f.End - f.Start : 210) - 10);
            double length = g.Seconds ?? 0, sum = n == 0 ? Math.Min(waited, length * 0.5) : 0;
            double pace = last?.Facts is { HasBeat: true } lf ? Ear.Pace(lf) : 0;
            // One artist was asked for, so the rule about the same one twice does not count.
            bool same = g.Want.Concat(rules.Only).Any(t => t.Kind is "artist" or "album");
            var how = w with { Mood = m, Plan = EnergyPlan.Steady, Nudge = 0, Rules = null };
            int first = picked.Count;
            for (int k = 0; k < many && fit.Count > 0 && picked.Count < Most && (g.Seconds is null || sum < length); k++)
            {
                double part = g.Seconds is not null ? Math.Clamp(sum / length, 0, 1) : k / Math.Max(1.0, Math.Min(many, fit.Count + k) - 1), target = from + (to - from) * part;
                double Value(DjSong s)
                {
                    double v = Picker.Score(last, s, how, target, same) + rules.Bonus(s) + (queued.Contains(s.Id) ? 0.2 : 0);
                    if (s.Facts is { } f)
                    {
                        v -= 1.5 * Math.Abs(f.Energy - target);
                        if (g.Pace != 0 && pace > 0) v -= f.HasBeat ? Math.Clamp(6 * (g.Pace > 0 ? pace * 1.03 - Ear.Pace(f) : Ear.Pace(f) - pace * 0.97) / pace, 0, 1.2) : 0.6;
                    }
                    if (old2.TryGetValue(s.Id, out int ago)) v -= 2 / (1 + ago / 12.0);
                    return v;
                }
                var best = fit.MaxBy(Value)!;
                string why = Picker.Reason(last, best, how);
                if (strict && g.Want.Where(t => t.Kind is not ("artist" or "album") && t.Fits(best)).Select(t => t.Short).FirstOrDefault() is { } word) why = word + ", " + why.Split(", ")[0];
                picked.Add((best, why));
                used.Add(best.Id);
                fit.Remove(best);
                sum += Fills(best);
                last = best;
            }
            int got = picked.Count - first;
            if (g.Seconds is not null && sum < length * 0.9) notes.Add($"Only {Count(got)} {(got == 1 ? "fits" : "fit")}, which is about {Math.Max(1, Math.Round(sum / 60))} minutes.");
            else if (g.Songs is { } want && got < want) notes.Add($"Only {Count(got)} {(got == 1 ? "fits" : "fit")}.");
            if (g.Seconds is null) waited = 0;
            // "Calmer", but this is the calmest already
            if (n == 0 && g.Push != 0 && got > 0 && now?.Facts is { } nf && picked.Skip(first).Select(x => x.Song.Facts).OfType<SongFacts>().ToList() is { Count: > 0 } them && (g.Push < 0 ? them.Min(f => f.Energy) > nf.Energy - 0.02 : them.Max(f => f.Energy) < nf.Energy + 0.02))
                notes.Add($"This song is already one of the {(g.Push < 0 ? "calmest" : "liveliest")} here, so I chose the closest ones.");
        }

        // How it goes on afterwards: like the last part.
        if (r.Stages.LastOrDefault(s => s.Asks) is { } end)
        {
            bool feeling = end.Energy is not null || end.Push != 0 || end.Ramp is not null || r.Stages.Count > 1 && end.Mood is null;
            rules = rules with { Energy = feeling && (end.Mood is null || end.Energy is not null) ? level : rules.Energy, Like = [.. end.Want.Where(t => t.Kind is not ("artist" or "album" or "song" or "heard") && !r.Only.Any(o => o.Id == t.Id) && pool.Any(t.Fits))] };
        }
        // Nothing fits, so it must not hold up everything else.
        rules = rules with { Only = [.. rules.Only.Where(t => pool.Any(t.Fits) || now is not null && t.Fits(now))] };
        return new(picked, rules, mood, [.. notes.Distinct()]);
    }

    static string Count(int n) => n switch { 0 => "none", 1 => "one song", _ => $"{n} songs" };

    static string None(string what, string kind, List<DjSong> pool) => kind switch
    {
        "genre" => $"I found no {what}. {(pool.Count(s => s.Genre is { Length: > 0 }) is var n && n == 0 ? "Your files do not say their genre." : $"I can only go by the genre in the files; {n} of your {pool.Count} songs have one.")}",
        "year" => $"I found no {what}. {(pool.Count(s => s.Year > 0) is var n && n == 0 ? "Your files do not say their year." : $"{n} of your {pool.Count} songs say their year.")}",
        _ => $"I found no {what} in your library.",
    };

    static readonly string[] Ideas = ["make it calmer", "no sad songs", "only songs from the 90s", "faster than 120 BPM", "build up for 20 minutes, then slow down"];
    public static string Help => "Tell me the mood, energy, speed, artist, genre or years you want. For example: " + string.Join("; ", Ideas.Select(i => $"\u201C{i}\u201D")) + ".";

    /// <summary>Does what was asked for, and says what that was.</summary>
    /// <param name="save">The settings have changed.</param>
    public static string Do(string wish, DjPlayer p, Library lib, DjSettings s, Action save)
    {
        var now = p.Current?.Song;
        var r = Request.Read(wish, lib.Songs, now, p.History.Select(h => h.Id).ToList());
        if (!r.Understood)
        {
            if (r.Missing.Count > 0) return $"I can\u2019t find \u201C{r.Missing[0]}\u201D in your library. Add the folder with the songs first, or check the spelling.";
            if (r.NeedsSong) return "Nothing is playing yet, so I don\u2019t know which song you mean.";
            return (r.Unknown.Count > 0 ? $"I did not understand \u201C{r.Unknown[0]}\u201D. " : "I did not understand that. ") + Help;
        }
        string Next() => p.Queue.Count > 0 ? $"Next is \u201C{p.Queue[0].Song.Label}\u201D." : "Nothing is waiting in the queue.";
        switch (r.Do)
        {
            case Order.Skip: p.Skip(); return "On to the next song.";
            case Order.MixNow: p.MixNow(); return "Mixing into the next song.";
            case Order.Pause: p.Pause(); return "Paused.";
            case Order.Play: p.Play(); return p.Playing || p.Queue.Count > 0 ? "Playing." : "Add some songs to the queue first.";
            case Order.Previous: p.Previous(); return "Back.";
            case Order.Undo: if (!p.CanUndo) return "There is nothing to undo."; p.UndoPick(); return "It is as it was before.";
            case Order.Clear: p.Clear(); return "The queue is empty. Undo brings it back.";
            case Order.Other: if (p.Queue.Count == 0) return "Nothing is waiting in the queue."; p.ChangeNext(); return Next();
            case Order.WhatNext: return Next();
            case Order.WhatNow: return now is null ? "Nothing is playing." : $"This is \u201C{now.Label}\u201D.";
            case Order.Help: return Help;
        }

        if (lib.Songs.Count == 0 && r.Set.Count == 0) return "Your library is empty. Add a folder with songs first.";
        var had = (s.Mode, s.Mood, s.Plan, s.Adventure);
        if (r.Set.Count > 0) { foreach (var change in r.Set) change(s); s.Clamp(); }
        if (r.Plan is { } plan) s.Plan = plan;
        bool songs = r.Stages.Count > 0 || r.Never.Count > 0 || r.Only.Count > 0 || r.Less.Count > 0 || r.Play.Count > 0 || r.Forget;
        var notes = new List<string>();
        string done = "";
        if (songs)
        {
            var made = Choose(r, now, p.Current is { } c ? Math.Max(0, c.End - p.Position) : 0, [.. p.Queue.Select(q => q.Song)], lib.Songs, [.. p.History.TakeLast(200).Select(h => h.Id)], p.Wish, p.Rules);
            bool order = r.Stages.Count > 0 || made.Songs.Count > 0 && r.Play.Count == 0;
            if (order && s.Mode == PickMode.Keep) { s.Mode = PickMode.Smart; notes.Add("The DJ chooses the order again."); }
            if (made.Mood is { } mood) s.Mood = mood;
            var (added, removed) = p.Follow(made.Songs, made.Rules);
            notes.AddRange(made.Notes);
            if (added > 0) notes.Add(added == 1 ? "One song came from your library." : $"{added} songs came from your library.");
            if (removed > 0) notes.Add((removed == 1 ? "One song left the queue." : $"{removed} songs left the queue.") + " Undo brings back what was there.");
            if (made.Songs.Count == 0 && made.Notes.Count > 0 && r.Set.Count == 0 && r.Plan is null && r.Never.Count == 0 && r.Less.Count == 0) return string.Join(" ", made.Notes) + " The DJ goes on as before.";
            if (r.Play.Where(x => made.Songs.Any(y => y.Song.Id == x.Id)).ToList() is { Count: > 0 } named) done = $"{string.Join(", ", named.Select(x => $"\u201C{x.Label}\u201D"))} {(named.Count == 1 ? "comes" : "come")} next. ";
        }
        // The songs of this request keep their places.
        if (r.Set.Count > 0 || r.Plan is not null) p.SettingsChanged(!songs && had != (s.Mode, s.Mood, s.Plan, s.Adventure));
        save();
        if (r.Missing.Count > 0) notes.Add($"I can\u2019t find \u201C{r.Missing[0]}\u201D in your library.");
        if (r.Unknown.Count > 0) notes.Add($"I did not understand \u201C{string.Join("\u201D and \u201C", r.Unknown.Take(2))}\u201D.");
        if (r.NeedsSong) notes.Add("Nothing is playing yet, so I left out the part about this song.");
        string said = r.Said.Count > 0 ? "OK: " + string.Join(", ", r.Said) + ". " : "";
        return (done + said + string.Join(" ", notes)).Trim();
    }
}
