using System.Text;
using System.Text.RegularExpressions;

namespace Afterglow.Core;

/// <summary>
/// Tells which of several versions of a song's lyrics is in the language it is sung in. People also add translations,
/// and versions that spell Hindi, Korean or Japanese in Latin letters.
/// </summary>
public static partial class SongLanguage
{
    /// <summary>Latin letters, but no language that is known here: most likely another alphabet spelled out.</summary>
    public const string Spelled = "spelled";
    public const string Nothing = "";

    /// <summary>One version of the lyrics. Away is how far its length is from the song's, in seconds.</summary>
    public readonly record struct Version(string Lrc, double Away, bool Exact = false);

    // Common words that the other languages here, and Hindi or Japanese in Latin letters, hardly use.
    static readonly Dictionary<string, HashSet<string>> Words = new Dictionary<string, string>
    {
        ["english"] = "the you and my your that it was with this just know when what of are don't it's for we i'm can she they have been will never",
        ["spanish"] = "que los las una por para pero como más yo está quiero porque cuando eres tus muy estoy tengo contigo",
        ["french"] = "je les des est pas dans pour une que qui c'est j'ai mais sur moi toi nous vous avec",
        ["german"] = "ich und die der das nicht ist du ein mit auf mir dich wir mich bist",
        ["portuguese"] = "que não você uma pra com mais meu minha eu é quando está estou tudo",
        ["italian"] = "che non per una sono come più mio della perché anche questo quando sei",
        ["dutch"] = "het een niet van ik je dat voor maar wat mijn jij",
        ["indonesian"] = "yang aku kau dan tak dengan untuk dalam ini itu kamu tidak cinta",
        ["turkish"] = "bir ve için ben sen gibi bu beni seni değil var yok",
        ["swedish"] = "och jag det att inte är du som på mig dig",
        ["polish"] = "nie się że jest jak mnie ciebie tylko gdy jestem",
        ["vietnamese"] = "không em anh và là của yêu một người trong",
        ["filipino"] = "ang ng sa mga ko mo ako ikaw hindi kung",
    }.ToDictionary(p => p.Key, p => p.Value.Split(' ').ToHashSet());

    [GeneratedRegex(@"\[[^\]\n]*\]|<\d+:[^>\n]*>")] private static partial Regex Tags();
    [GeneratedRegex(@"\b(english|spanish|french|german|portuguese|italian|korean|japanese|chinese|mandarin|hindi|punjabi|tamil|telugu|arabic|russian)\s+(ver(sion|\.)?|remix)", RegexOptions.IgnoreCase)] private static partial Regex Asked();

    static string? Script(Rune r) => r.Value switch
    {
        >= 0x0370 and <= 0x03FF => "greek",
        >= 0x0400 and <= 0x052F => "russian",
        >= 0x0530 and <= 0x058F => "armenian",
        >= 0x0590 and <= 0x05FF => "hebrew",
        >= 0x0600 and <= 0x077F or >= 0xFB50 and <= 0xFDFF or >= 0xFE70 and <= 0xFEFF => "arabic",
        >= 0x0900 and <= 0x097F => "hindi",
        >= 0x0980 and <= 0x09FF => "bengali",
        >= 0x0A00 and <= 0x0A7F => "punjabi",
        >= 0x0A80 and <= 0x0AFF => "gujarati",
        >= 0x0B00 and <= 0x0B7F => "odia",
        >= 0x0B80 and <= 0x0BFF => "tamil",
        >= 0x0C00 and <= 0x0C7F => "telugu",
        >= 0x0C80 and <= 0x0CFF => "kannada",
        >= 0x0D00 and <= 0x0D7F => "malayalam",
        >= 0x0D80 and <= 0x0DFF => "sinhala",
        >= 0x0E00 and <= 0x0E7F => "thai",
        >= 0x10A0 and <= 0x10FF => "georgian",
        >= 0x1100 and <= 0x11FF or >= 0x3130 and <= 0x318F or >= 0xAC00 and <= 0xD7AF => "korean",
        >= 0x3040 and <= 0x30FF => "japanese",
        >= 0x3400 and <= 0x9FFF => "chinese",
        _ => null,
    };

    /// <summary>The language of a text, or its alphabet where many languages share one; Spelled or Nothing if it can't be told.</summary>
    public static string Of(string lrc)
    {
        string text = Tags().Replace(lrc, " ").ToLowerInvariant().Replace('\u2019', '\'');
        var scripts = new Dictionary<string, int>();
        int latin = 0, other = 0;
        foreach (var r in text.EnumerateRunes())
        {
            if (Script(r) is { } s) { scripts[s] = scripts.GetValueOrDefault(s) + 1; other++; }
            else if (Rune.IsLetter(r)) latin++;
        }
        if (latin + other == 0) return Nothing;
        // Korean and Japanese songs often have English lines too.
        if (other >= 0.3 * (latin + other))
            // Japanese is written with Chinese characters as well, but Chinese never with Japanese ones.
            return scripts.GetValueOrDefault("japanese") > 0.08 * other ? "japanese" : scripts.MaxBy(p => p.Value).Key;
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(w => w.Trim(',', '.', '!', '?', ';', ':', '"', '(', ')', '-', '\'')).Where(w => w.Length > 0).ToList();
        var (name, hits) = Words.Select(p => (p.Key, words.Count(p.Value.Contains))).MaxBy(p => p.Item2);
        return hits >= Math.Max(1, 0.1 * words.Count) ? name : Spelled;
    }

    public static bool IsLatin(string language) => language is Spelled or Nothing || Words.ContainsKey(language);

    /// <summary>The version in the song's own language; among several of those the exact match, or the one with the closest length.</summary>
    public static string? Pick(IReadOnlyList<Version> versions, string title, string artist)
    {
        if (versions.Count == 0) return null;
        var kinds = versions.GroupBy(v => Of(v.Lrc)).OrderByDescending(g => g.Count()).ThenBy(g => g.Any(v => v.Exact) ? 0 : 1).ToList();
        return Choose().OrderBy(v => v.Exact ? 0 : 1).ThenBy(v => v.Away).First().Lrc;

        IGrouping<string, Version> Choose()
        {
            if (Asked().Match(title) is { Success: true } m)
            {
                string asked = m.Groups[1].Value.ToLowerInvariant() is "mandarin" ? "chinese" : m.Groups[1].Value.ToLowerInvariant();
                if (kinds.FirstOrDefault(k => k.Key == asked) is { } wanted) return wanted;
            }
            var own = kinds.FirstOrDefault(k => !IsLatin(k.Key));
            var latin = kinds.FirstOrDefault(k => IsLatin(k.Key));
            if (own is null || latin is null) return kinds[0];
            // Nobody spells an English song out in another way, so these letters are only a help for reading.
            if (kinds.Any(k => k.Key == Spelled)) return own;
            // One of the two is a translation. The title says which, or else there are more of the original.
            string name = Of(title + " " + artist);
            return name == own.Key || own.Count() >= latin.Count() ? own : latin;
        }
    }
}
