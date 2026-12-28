using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Afterglow.Core;

namespace Afterglow.Services;

/// <summary>Chooses the space background that suits a song, from the colours of its cover and from what it sings about. All of it on this PC.</summary>
public static partial class SpaceMatch
{
    /// <summary>What a cover looks like as a whole. Light is 0..1.</summary>
    public readonly record struct Cover(ColorPair Colors, double Light)
    {
        public bool Grey => Colors == Palette.Grey;
        public static Cover Of(Artwork art)
        {
            var small = new FormatConvertedBitmap(art.Blurred, PixelFormats.Bgra32, null, 0);
            var px = new byte[small.PixelWidth * small.PixelHeight * 4];
            small.CopyPixels(px, small.PixelWidth * 4, 0);
            double sum = 0;
            for (int i = 0; i < px.Length; i += 4) sum += Math.Max(px[i], Math.Max(px[i + 1], px[i + 2]));
            return new(art.Colors, sum / (px.Length / 4) / 255);
        }
    }

    /// <param name="Motion">Null leaves it as it is.</param>
    /// <param name="Why">For the user, such as: the song mentions "moon".</param>
    /// <param name="Sure">The words name it clearly, not only the colours.</param>
    public sealed record Choice(SpaceBody Body, SpaceAngle View, SpaceFilter Filter, double Strength, SpaceMotion? Motion, string Why, bool Sure);

    /// <param name="Hue">The cover colour it goes with, in degrees.</param>
    /// <param name="Colour">How strong its colour is; a grey cover goes with a grey world.</param>
    /// <param name="Strong">Words that name it.</param>
    /// <param name="Weak">Words that only go with it.</param>
    sealed record World(SpaceBody Body, double Hue, double Colour, double Light, string Strong, string Weak)
    {
        /// <summary>Whether the picture has that colour itself. The nebula is orange and blue, the Milky Way and the Moon are grey.</summary>
        public bool Coloured => Colour >= 0.3 && Body is not (SpaceBody.Nebula or SpaceBody.MilkyWay);
    }

    static readonly World[] Worlds =
    [
        new(SpaceBody.Sun, 28, 1, 0.8, "sun sunshine sunlight sunrise sunset soleil sonne sol suraj sooraj सूरज 太陽", "fire flame burn burning summer hot heat golden gold morning light shine bright fuego feu feuer aag"),
        new(SpaceBody.Mercury, 30, 0.1, 0.5, "mercury quicksilver", "run running fast speed silver metal machine race drive"),
        new(SpaceBody.Venus, 44, 0.7, 0.75, "venus", "beautiful beauty honey sweet sugar girl lady kiss lips"),
        new(SpaceBody.Earth, 205, 0.7, 0.55, "earth world ocean sea terre mundo monde welt duniya mar 世界", "river rain water home green tree garden mountain island wind"),
        new(SpaceBody.Moon, 225, 0.05, 0.4, "moon moonlight luna lune mond chand chaand chanda चाँद चांद 月", "midnight night tonight alone shadow silence sleep dark"),
        new(SpaceBody.Mars, 8, 1, 0.45, "mars", "red blood war fight anger rage devil hell gun desert enemy"),
        new(SpaceBody.Jupiter, 26, 0.45, 0.6, "jupiter", "storm thunder giant king power big crown"),
        new(SpaceBody.Saturn, 40, 0.5, 0.55, "saturn", "ring rings time dance dancing round circle spin slow"),
        new(SpaceBody.Uranus, 184, 0.65, 0.75, "uranus", "ice frozen snow winter crystal glass breeze air"),
        new(SpaceBody.Neptune, 224, 1, 0.4, "neptune", "blue deep drown drowning wave waves cold underwater tide tears cry"),
        new(SpaceBody.Pluto, 16, 0.25, 0.35, "pluto", "goodbye far away lost lonely forgotten distance gone empty small"),
        new(SpaceBody.SolarSystem, 32, 0.5, 0.25, "planet planets orbit solar gravity", "around centre center everything"),
        new(SpaceBody.MilkyWay, 262, 0.35, 0.2, "galaxy galaxies universe cosmos cosmic infinity milky", "space heaven forever eternal angel infinite soul"),
        new(SpaceBody.Nebula, 318, 0.9, 0.6, "nebula supernova", "love heart dream dreams colour colours color colors magic paint rainbow purple violet pink corazon amor dil pyaar pyar ishq"),
        new(SpaceBody.Stars, 244, 0.6, 0.25, "star stars starlight starry estrella estrellas etoile etoiles sterne sitara sitare taare tara तारे 星", "sky skies cielo ciel himmel aasman आसमान night constellation shine"),
        new(SpaceBody.ShootingStars, 242, 0.6, 0.3, "meteor comet comets", "wish wishes fall falling fly flying fell sparks fireworks"),
    ];

    [GeneratedRegex(@"[\p{L}\p{M}]+")] private static partial Regex Word();

    static IEnumerable<string> Words(string text) => Word().Matches(text.ToLowerInvariant()).Select(m => m.Value.Normalize());

    static readonly Dictionary<string, List<(int World, double Weight)>> Meaning = Index();
    static Dictionary<string, List<(int, double)>> Index()
    {
        var d = new Dictionary<string, List<(int, double)>>();
        for (int i = 0; i < Worlds.Length; i++)
            foreach (var (list, weight) in new[] { (Worlds[i].Strong, 1.0), (Worlds[i].Weak, 0.35) })
                foreach (var w in Words(list))
                    (d.TryGetValue(w, out var at) ? at : d[w] = []).Add((i, weight));
        return d;
    }

    /// <param name="before">Of the song before this one. Only the words can make it stay, so that an album is more than one planet.</param>
    /// <param name="lyrics">Null when there are none, or not yet.</param>
    public static Choice Choose(Track track, Cover? cover, LyricsTimeline? lyrics, bool still, SpaceBody? before = null)
    {
        // What it sings about: a name in the title counts for much, a word sung again and again for more than one sung once.
        var said = new double[Worlds.Length];
        var hinted = new double[Worlds.Length];       // words that only go with it; every other song has a night or a heart
        var best = new (string Word, double Points)[Worlds.Length];
        void Hear(string word, double times)
        {
            if (!Meaning.TryGetValue(word, out var worlds)) return;
            foreach (var (i, weight) in worlds)
            {
                (weight < 1 ? hinted : said)[i] += weight * times;
                if (weight * times > best[i].Points) best[i] = (word, weight * times);
            }
        }
        // "(feat. Bruno Mars)" is not about Mars.
        string title = Regex.Replace(track.Title, @"[\(\[].*?[\)\]]|\s+-\s+.*$|\b(feat|ft)\b.*$", " ", RegexOptions.IgnoreCase);
        var named = Words(title).ToHashSet();
        foreach (var w in named) Hear(w, 9);
        double rate = 0;
        if (lyrics is not null)
        {
            var sung = lyrics.Phrases.SelectMany(p => p.Words).SelectMany(w => Words(w.Text)).GroupBy(w => w).ToList();
            foreach (var w in sung) Hear(w.Key, Math.Sqrt(w.Count()) * 1.3);
            double time = lyrics.Phrases.Sum(p => p.End - p.Start);
            if (time > 5) rate = lyrics.Phrases.Sum(p => p.Words.Count) / time;
        }

        int first = -1; double top = double.MinValue;
        for (int i = 0; i < Worlds.Length; i++)
        {
            var w = Worlds[i];
            if (still && w.Body == SpaceBody.ShootingStars) continue;     // they would stand still
            if (w.Body == before && said[i] < 3) continue;
            double score = 1.6 * (1 - Math.Exp(-(said[i] + Math.Min(2, hinted[i])) / 4)) + (cover is { } c ? Suits(w, c) : 0.4);
            // Songs of one album look alike, so a little chance, the same each time, gives them different skies.
            score += 0.32 * Chance(track.Title + "|" + track.Artist + "|" + w.Body);
            if (score > top) (top, first) = (score, i);
        }
        var world = Worlds[first];

        double light = cover?.Light ?? 0.4;
        var view = !world.Body.IsPlanet() || world.Body == SpaceBody.Sun ? SpaceAngle.Horizon
            : light < 0.2 ? SpaceAngle.NightSide : light > 0.7 ? SpaceAngle.FullPlanet
            : Chance(track.Title + "|view") < 0.3 ? SpaceAngle.CloseUp : SpaceAngle.Horizon;

        // The picture takes on the colours of the cover, less so where it has them already.
        var (filter, strength) = (SpaceFilter.Natural, 1.0);
        if (cover is { Grey: true }) filter = SpaceFilter.BlackAndWhite;
        else if (cover is { } k)
        {
            double far = Palette.HueDistance(Hue(k.Colors.A), world.Hue);
            if (far > 18 || !world.Coloured) (filter, strength) = (SpaceFilter.AlbumColours, far > 60 || !world.Coloured ? 0.8 : 0.55);
        }

        SpaceMotion? motion = still || rate == 0 ? null : rate > 2.7 ? SpaceMotion.BeatPulse : rate < 1.4 ? SpaceMotion.SlowDrift : SpaceMotion.SlowSpin;
        string why = best[first].Points >= 0.6 ? named.Contains(best[first].Word) ? $"for the word \u201c{best[first].Word}\u201d in the title" : $"because the song sings \u201c{best[first].Word}\u201d"
            : cover is null ? "" : "for the colours of the cover";
        return new(world.Body, view, filter, strength, motion, why, said[first] >= 3);
    }

    static double Hue(Color c) => Palette.ToHsv(c.R, c.G, c.B).H;

    /// <summary>How well a picture goes with a cover, 0..1.</summary>
    static double Suits(World w, Cover c)
    {
        double light = 1 - Math.Abs(w.Light - c.Light);
        if (c.Grey) return 0.75 * (1 - w.Colour) + 0.25 * light;
        double Near(Color x) { double d = Palette.HueDistance(Hue(x), w.Hue); return Math.Exp(-d * d / 1800); }
        return (0.55 * Near(c.Colors.A) + 0.2 * Near(c.Colors.B)) * (0.4 + 0.6 * w.Colour) + 0.25 * light;
    }

    /// <summary>0..1, always the same for the same text, also after a restart.</summary>
    static double Chance(string text)
    {
        uint h = 2166136261;
        foreach (char c in text) h = (h ^ c) * 16777619;
        h ^= h >> 15; h *= 0x85EBCA6B; h ^= h >> 13;
        return h / (double)uint.MaxValue;
    }
}

/// <summary>Sets the background of each new song as soon as its cover is there. Its words come later, and correct that only when they are clear.</summary>
public sealed class SongSpace
{
    /// <summary>Without a cover by then, the background is chosen from what is known.</summary>
    const double Patience = 1.2;
    /// <summary>Songs that are skipped quickly do not each get a background of their own.</summary>
    const double Apart = 0.6;
    /// <summary>Words that come later than this change nothing any more.</summary>
    const double Late = 8;

    readonly Settings _s;
    readonly MediaSource _media;
    readonly LookHistory _history;
    readonly DispatcherTimer _soon = new(DispatcherPriority.Normal);
    LyricsTimeline? _lyrics;
    bool _art, _done, _on, _artUsed, _fly;
    SpaceBody? _before, _chosen;
    double _started, _last = double.NegativeInfinity;

    public SongSpace(Settings settings, MediaSource media, LookHistory history)
    {
        (_s, _media, _history) = (settings, media, history);
        _soon.Tick += (_, _) => { _soon.Stop(); Set(); };
        _on = On;
        media.ArtSettled += () =>
        {
            _art = true;
            if (!_done || !_artUsed) In(0);
        };
        settings.Changed += () =>
        {
            bool was = _on;
            _on = On;
            // Later, so that everyone has heard of the switch before the next change comes.
            if (_on && !was) _soon.Dispatcher.BeginInvoke(Set);
        };
    }

    bool On => _s.SpaceMatch && _s.Background == LyricsBackground.Space;

    void In(double seconds)
    {
        seconds = Math.Max(seconds, _last + Apart - MediaSource.Now());
        _soon.Stop();
        if (seconds <= 0) { Set(); return; }
        _soon.Interval = TimeSpan.FromSeconds(seconds);
        _soon.Start();
    }

    /// <param name="fly">The DJ flies from one planet to another, so it can't be the same one again.</param>
    public void NewSong(bool fly = false)
    {
        (_art, _done, _artUsed, _lyrics, _started, _fly) = (false, false, false, null, MediaSource.Now(), fly);
        _before = _chosen;
        In(Patience);
    }

    public void SetLyrics(LyricsTimeline? lyrics, LyricsState state)
    {
        _lyrics = lyrics;
        if (lyrics is null || !_done || !On || MediaSource.Now() - _started > Late || Choose() is not { } c) return;
        if (c.Sure && c.Body != _chosen && !_fly) In(0);
        else if (c.Motion is { } m && m != _s.SpaceMotion) _history.Quietly(() => _s.SpaceMotion = m);
    }

    SpaceMatch.Choice? Choose() => (_media.Coming ?? _media.Track) is { } track
        ? SpaceMatch.Choose(track, _media.Art is { } art ? SpaceMatch.Cover.Of(art) : null, _lyrics, _s.SpaceMotion == SpaceMotion.Still, _before) : null;

    void Set()
    {
        if (Choose() is not { } c) return;
        // Until the new cover is announced, Art can still be that of the song before.
        (_done, _artUsed) = (true, _art);
        _soon.Stop();
        if (!On) return;
        if (_fly && c.Body == (_before ?? _s.Space)) c = c with { Body = Sky.Another(c.Body, Random.Shared), Why = "to fly somewhere new" };
        (_chosen, _last) = (c.Body, MediaSource.Now());
        _s.MatchNote = $"{c.Body.Name()}{(c.Why.Length > 0 ? ", " + c.Why : "")}.";
        _history.Quietly(() =>
        {
            (_s.Space, _s.SpaceFocus, _s.SpaceView, _s.SpaceFilter, _s.FilterStrength) = (c.Body, null, c.View, c.Filter, c.Strength);
            if (c.Motion is { } m) _s.SpaceMotion = m;
        });
    }
}
