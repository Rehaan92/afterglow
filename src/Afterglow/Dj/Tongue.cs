using System.Text.RegularExpressions;
using Afterglow.Services;

namespace Afterglow.Dj;

/// <summary>
/// Whether a song that Spotify found really is in the language it was looked for in. Spotify doesn't say what language a song has, so this
/// goes by what its title and its artists give away.
/// </summary>
static class Tongue
{
    /// <summary>Words in titles and names that tell a language.</summary>
    static readonly Dictionary<string, string> Marks = new()
    {
        ["Hindi"] = "hindi|bollywood|filmi|desi|indian?|bharat|arijit|atif|badshah|honey singh|jubin|tum|tera|tere|teri|mera|mere|meri|dil|ishq|pyaa?r|tujhe|jaana?|hai|hain|shayari",
        ["Punjabi"] = "punjabi|panjabi|bhangra|desi|sidhu|diljit|jatt|munde|kudi",
        ["Tamil"] = "tamil|kollywood|kuthu", ["Telugu"] = "telugu|tollywood", ["Malayalam"] = "malayalam|mollywood",
        ["Kannada"] = "kannada|sandalwood", ["Bengali"] = "bengali|bangla|bangladeshi?", ["Marathi"] = "marathi", ["Gujarati"] = "gujarati|garba|dandiya",
        ["Urdu"] = "urdu|qawwali|pakistani?|ghazal|coke studio",
        ["Spanish"] = "spanish|espanol|latin[oa]?s?|reg+aeton|cumbia|bachata|salsa|perreo|popurri",
        ["Portuguese"] = "portugues|brasil(?:eir[oa]s?)?|brazil(?:ian)?|sertanej[oa]|pagode|forro|baile funk|funk carioca",
        ["French"] = "french|francais(?:es?)?", ["German"] = "german|deutsch(?:e[rsn]?)?|schlager", ["Italian"] = "italian[oaie]?",
        ["Turkish"] = "turkish|turkce|turk", ["Arabic"] = "arabic|arab|khaleeji", ["Persian"] = "persian|iranian|irani|farsi",
        ["Korean"] = "korean|k-?pop", ["Japanese"] = "japanese|j-?pop|anime", ["Chinese"] = "chinese|mandopop|cantopop|c-?pop",
        ["Indonesian"] = "indonesian?|dangdut", ["Filipino"] = "filipino|opm|tagalog|pinoy", ["Russian"] = "russian", ["Swahili"] = "swahili|bongo",
    };
    /// <summary>A mashup counts as English only if somebody who sings in English is named in it.</summary>
    static readonly string[] Known = [.. DjLanguage.All.First(l => l.Name == "English").Singers.Except(["Queen"]), "Justin Bieber", "Ariana Grande", "Post Malone", "Drake", "Eminem", "Katy Perry",
        "Lady Gaga", "Adele", "Maroon 5", "Beyonc\u00E9", "Britney Spears", "Doja Cat", "Olivia Rodrigo", "Harry Styles", "Sabrina Carpenter", "Kendrick Lamar", "Travis Scott", "Miley Cyrus",
        "Selena Gomez", "Shawn Mendes", "The Chainsmokers", "David Guetta", "One Direction", "ABBA", "Linkin Park", "Backstreet Boys", "Whitney Houston", "Lana Del Rey", "Charlie Puth", "Sia"];

    static readonly Dictionary<string, Regex> Own = Marks.ToDictionary(m => m.Key, m => Any([m.Value]));
    static readonly Dictionary<string, Regex> Others = DjLanguage.All.ToDictionary(l => l.Name, l => Any(Marks.Where(m => m.Key != l.Name).Select(m => m.Value)));
    static readonly HashSet<string> Foreign = [.. DjLanguage.All.Where(l => l.Name != "English").SelectMany(l => l.Singers).Select(Bare)];
    static readonly Regex ForeignNamed = Any(DjLanguage.All.Where(l => l.Name != "English").SelectMany(l => l.Singers).Where(s => s.Length >= 5).Select(Name)), KnownNamed = Any(Known.Select(Name));

    static string Name(string s) => Regex.Escape(SpotifyDj.Plain(s)).Replace("the\\ ", "(?:the\\ )?");
    static Regex Any(IEnumerable<string> parts) => new($@"(?<![\p{{L}}\p{{Nd}}])(?:{string.Join('|', parts)})(?![\p{{L}}\p{{Nd}}])", RegexOptions.CultureInvariant);

    /// <summary>To search with: somebody new each time, because "mashup" alone finds those of every country.</summary>
    public static string EnglishMashup(Random dice) => Known[dice.Next(Known.Length)] + " mashup";

    /// <summary>Only its letters and digits, small and without accents.</summary>
    public static string Bare(string name) => string.Concat(SpotifyDj.Plain(name).Where(char.IsLetterOrDigit));

    /// <summary>One of its artists is this one.</summary>
    public static bool By(Spotify.Song song, string singer) => song.Artist.Split(", ").Any(a => Bare(a) == Bare(singer));

    /// <summary>The artists are written in letters that can't be compared with a name in ours.</summary>
    public static bool OtherLetters(string text) => text.Any(char.IsLetter) && !text.Any(char.IsAsciiLetter);

    public static bool Fits(Spotify.Song song, DjLanguage language, bool mashup)
    {
        string all = SpotifyDj.Plain(song.Title + " | " + song.Artist);
        if (language.Name != "English") return !mashup || Own[language.Name].IsMatch(all) || !Others[language.Name].IsMatch(all);
        // Letters beyond Latin ones, for example \u0939\u093F\u0928\u094D\u0926\u0940.
        if (all.Any(c => char.IsLetter(c) && c > '\u024F') || song.Artist.Split(", ").Any(a => Foreign.Contains(Bare(a))) || ForeignNamed.IsMatch(all)) return false;
        return !Others["English"].IsMatch(all) && (!mashup || KnownNamed.IsMatch(all));
    }
}
