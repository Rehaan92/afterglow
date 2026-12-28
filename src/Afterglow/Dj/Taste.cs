using System.Globalization;
using System.Text;

namespace Afterglow.Dj;

/// <summary>Something that songs can be, such as sad, rock, or from the nineties.</summary>
/// <param name="Kind">Tastes of one kind are alternatives ("rock or metal"); different kinds are wanted together ("sad rock").</param>
/// <param name="Name">For sentences: "sad songs".</param>
/// <param name="Short">For a reason: "sad".</param>
public sealed record Taste(string Kind, string Name, string Short, Func<DjSong, bool> Fits)
{
    public string Id => Kind + ":" + Short;

    /// <summary>One of each kind fits.</summary>
    public static bool All(IReadOnlyList<Taste> list, DjSong s)
    {
        foreach (var t in list) { bool any = false; foreach (var u in list) if (u.Kind == t.Kind && u.Fits(s)) { any = true; break; } if (!any) return false; }
        return true;
    }
    public static bool Any(IReadOnlyList<Taste> list, DjSong s) { foreach (var t in list) if (t.Fits(s)) return true; return false; }
}

/// <summary>What was asked for in words and goes on until it is forgotten.</summary>
public sealed record Rules
{
    public static readonly Rules None = new();
    public IReadOnlyList<Taste> Never { get; init; } = [];
    public IReadOnlyList<Taste> Only { get; init; } = [];
    public IReadOnlyList<Taste> Like { get; init; } = [];
    public IReadOnlyList<Taste> Less { get; init; } = [];
    /// <summary>The energy that was asked for, instead of the mood's.</summary>
    public double? Energy { get; init; }

    public bool Allows(DjSong s) => !Taste.Any(Never, s) && Taste.All(Only, s);

    public double Bonus(DjSong s)
    {
        double b = 0;
        if (Never.Count > 0 && Taste.Any(Never, s)) b -= 8;
        if (Only.Count > 0 && !Taste.All(Only, s)) b -= 6;
        if (Like.Count > 0) b += 1.1 * Like.Count(t => t.Fits(s)) / Like.Count;
        if (Less.Count > 0 && Taste.Any(Less, s)) b -= 0.9;
        return b;
    }

    /// <summary>What it is, for the screen. Empty when nothing was asked for.</summary>
    public string Text => string.Join("  \u00B7  ", Only.Select(t => "only " + t.Name).Concat(Never.Select(t => "no " + t.Name)).Concat(Like.Select(t => "more " + t.Name)).Concat(Less.Select(t => "fewer " + t.Name))
        .Append(Energy switch { null => "", < 0.4 => "calm", > 0.66 => "lively", _ => "medium energy" }).Where(x => x.Length > 0));
}

/// <summary>Judges songs by what was measured, and by what their files say.</summary>
public sealed class Ear
{
    readonly double _calm = 0.4, _lively = 0.62, _slow = 92, _fast = 128, _sad = -0.2, _happy = 0.15;

    /// <summary>In a library full of metal, the calm songs are the calmest of those.</summary>
    public Ear(IEnumerable<DjSong> songs)
    {
        var f = songs.Select(s => s.Facts).OfType<SongFacts>().ToList();
        if (f.Count < 8) return;
        static double At(IEnumerable<double> v, double part) { var l = v.Order().ToList(); return l.Count == 0 ? double.NaN : l[(int)(part * (l.Count - 1))]; }
        double Or(double v, double other, Func<double, double, double> pick) => double.IsNaN(v) ? other : pick(v, other);
        _calm = Math.Max(_calm, At(f.Select(x => x.Energy), 0.2)); _lively = Math.Min(_lively, At(f.Select(x => x.Energy), 0.8));
        _slow = Or(At(f.Where(x => x.HasBeat).Select(Pace), 0.2), _slow, Math.Max); _fast = Or(At(f.Where(x => x.HasBeat).Select(Pace), 0.8), _fast, Math.Min);
        _sad = Math.Max(_sad, At(f.Select(Glad), 0.2)); _happy = Math.Min(_happy, At(f.Select(Glad), 0.8));
    }

    /// <summary>The speed as it is felt: a quiet song at 150 is mostly one at 75.</summary>
    internal static double Pace(SongFacts f) => f.Bpm > 135 && f.Energy < 0.35 ? f.Bpm / 2 : f.Bpm < 85 && f.Energy > 0.7 ? f.Bpm * 2 : f.Bpm;
    static double Glad(SongFacts f) => (f.Key < 0 ? 0 : f.Minor ? -0.25 : 0.25) + 0.8 * (f.Energy - 0.5) + 0.3 * (f.Brightness - 0.5);

    static Taste Sound(string kind, string name, Func<SongFacts, bool> fits) => new(kind, name + " songs", name, s => s.Facts is { } f && fits(f));
    public Taste Sad => Sound("glad", "sad", f => Glad(f) <= _sad);
    public Taste Happy => Sound("glad", "happy", f => Glad(f) >= _happy);
    public Taste Calm => Sound("energy", "calm", f => f.Energy <= _calm);
    public Taste Lively => Sound("energy", "lively", f => f.Energy >= _lively);
    public Taste Slow => Sound("pace", "slow", f => f.HasBeat ? Pace(f) <= _slow : f.Energy <= _calm);
    public Taste Fast => Sound("pace", "fast", f => f.HasBeat && Pace(f) >= _fast);
    public static Taste Wordless => new("voice", "songs without singing", "no singing", s => s.Facts is { } f && f.Voice.Sum(v => v.Length) < 0.12 * Math.Max(1, f.Duration));
    public static Taste Sung => new("voice", "songs with singing", "with singing", s => s.Facts is { } f && f.Voice.Sum(v => v.Length) > 0.25 * Math.Max(1, f.Duration));

    public static Taste Speed(double from, double to)
    {
        string name = to >= 1000 ? $"{from:0} BPM and more" : from <= 0 ? $"{to:0} BPM and less" : $"{from:0} to {to:0} BPM";
        return new("bpm", "songs at " + name, name, s => s.Facts is { HasBeat: true } f && f.Bpm >= from - 0.5 && f.Bpm <= to + 0.5);
    }

    public static Taste Years(int from, int to)
    {
        string name = to >= 3000 ? $"since {from}" : from <= 0 ? $"before {to + 1}" : to - from == 9 && from % 10 == 0 ? from < 2000 ? $"{from % 100}s" : $"{from}s" : from == to ? $"{from}" : $"{from} to {to}";
        return new("year", to >= 3000 || from <= 0 ? "songs from " + name : from == to || to - from != 9 ? "songs from " + name : name + " songs", name, s => s.Year > 0 && s.Year >= from && s.Year <= to);
    }

    public static Taste Length(double from, double to)
    {
        string name = to >= 10000 ? $"longer than {from / 60:0.#} minutes" : $"shorter than {to / 60:0.#} minutes";
        return new("length", "songs " + name, name, s => s.Facts is { } f && f.End - f.Start >= from && f.End - f.Start <= to);
    }

    public static Taste Genre(string name, params string[] words) => new("genre", name + " songs", name, s => s.Genre is { Length: > 0 } g && Names.Fold(g) is var t && words.Any(w => $" {t} ".Contains($" {w} ")));

    public static Taste Artist(string name) { string id = Names.Fold(name); return new("artist", "songs by " + name, name, s => Names.Artists(s).Any(a => Names.Fold(a) == id)); }
    public static Taste Album(DjSong of) => new("album", $"songs from \u201C{of.Album}\u201D", of.Album, s => s.Album == of.Album);
    public static Taste Song(DjSong of) => new("song", $"\u201C{of.Title}\u201D", of.Title, s => s.Id == of.Id);

    /// <summary>Close to the song that plays: energy, and speed or genre.</summary>
    public static Taste Like(DjSong of) => new("like", $"songs like \u201C{of.Title}\u201D", "similar", s => of.Facts is { } a && s.Facts is { } b && Math.Abs(a.Energy - b.Energy) < 0.13
        && (a.HasBeat && b.HasBeat && Math.Abs(Tempo.Ratio(a.Bpm, b.Bpm, out _) - 1) < 0.08 || s.Genre is { Length: > 0 } g && g == of.Genre));
}

/// <summary>Names as people type them: without capitals, accents and signs.</summary>
public static class Names
{
    public static string Fold(string s)
    {
        var b = new StringBuilder(s.Length + 4);
        // Half a character, as in a damaged tag, would stop Normalize.
        if (s.Any(char.IsSurrogate)) s = string.Concat(s.EnumerateRunes());
        foreach (char c in s.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark || c is '\'' or '\u2019' or '\u2018' or '`' or '.' or '!') continue;
            if (c == '&') b.Append(" and "); else if (c == '$') b.Append('s'); else b.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ');
        }
        return string.Join(' ', b.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    static readonly string[] Cuts = [" feat. ", " feat ", " ft. ", " ft ", " featuring ", ", ", "; ", ";", " / ", " x ", " & ", " vs. ", " vs "];
    /// <summary>The whole name first, since "Simon &amp; Garfunkel" is one, then those in it.</summary>
    public static IEnumerable<string> Artists(DjSong s)
    {
        if (s.Artist.Length == 0) yield break;
        yield return s.Artist;
        var parts = s.Artist.Split(Cuts, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length > 1) foreach (string p in parts) yield return p;
    }

    /// <summary>"Song (feat. Somebody) - Remastered 2011" is asked for as "Song".</summary>
    public static string Title(string s)
    {
        int cut = s.IndexOfAny(['(', '[']);
        if (cut > 1) s = s[..cut];
        cut = s.IndexOf(" - ", StringComparison.Ordinal);
        return Fold(cut > 1 ? s[..cut] : s);
    }

    /// <summary>How many letters are wrong, missing, too many or swapped. More than most counts as most + 1.</summary>
    public static int Away(string a, string b, int most)
    {
        if (Math.Abs(a.Length - b.Length) > most) return most + 1;
        int[] before = new int[b.Length + 1], last = new int[b.Length + 1], row = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) last[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            row[0] = i;
            int least = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int v = Math.Min(Math.Min(row[j - 1], last[j]) + 1, last[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) v = Math.Min(v, before[j - 2] + 1);
                row[j] = v;
                least = Math.Min(least, v);
            }
            if (least > most) return most + 1;
            (before, last, row) = (last, row, before);
        }
        return last[b.Length];
    }
}
