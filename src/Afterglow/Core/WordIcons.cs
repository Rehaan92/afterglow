namespace Afterglow.Core;

/// <summary>
/// Words that get a small picture. Every code point exists in both Segoe Fluent Icons
/// (Windows 11) and Segoe MDL2 Assets (Windows 10).
/// </summary>
public static class WordIcons
{
    public const string FontFamily = "Segoe Fluent Icons, Segoe MDL2 Assets";
    public const string MusicNote = "\uEC4F";

    static readonly Dictionary<string, string> Map = Build(
        ("\uE77B", "me myself you yourself he she him her man woman boy girl baby friend lover stranger somebody someone"),
        ("\uE716", "we us people everybody everyone together friends crowd"),
        ("\uEB52", "heart hearts love loved loving loves"),
        ("\uE709", "fly flying flew plane airplane flight wings"),
        ("\uE708", "moon moonlight night nights midnight tonight"),
        ("\uE706", "sun sunshine sunlight sunrise summer morning"),
        ("\uE735", "star stars starlight"),
        ("\uE753", "cloud clouds sky skies"),
        ("\uE945", "lightning thunder electric electricity power energy"),
        ("\uE80F", "home house"),
        ("\uE717", "phone call calling called telephone"),
        ("\uE804", "car cars drive driving drove"),
        ("\uE7C0", "train trains"),
        ("\uE805", "walk walking walked run running"),
        ("\uE774", "world earth globe planet"),
        ("\uE823", "time clock hour hours minute minutes"),
        ("\uE722", "picture pictures photo photograph camera"),
        ("\uE715", "letter letters mail message"),
        ("\uE72E", "lock locked secret secrets"),
        ("\uE7B3", "eye eyes see watching"),
        ("\uE8D6", "music song songs sing singing melody"),
        ("\uEA80", "light lights idea"),
        ("\uE707", "road map lost place"));

    static Dictionary<string, string> Build(params (string Glyph, string Words)[] rows) =>
        rows.SelectMany(r => r.Words.Split(' ').Select(w => (w, r.Glyph))).ToDictionary(x => x.w, x => x.Glyph);

    public static IEnumerable<string> AllGlyphs => Map.Values.Append(MusicNote).Distinct();

    public static string? For(string word)
    {
        var key = new string(word.Where(c => char.IsLetter(c) || c is '\'' or '\u2019').ToArray()).ToLowerInvariant();
        int apostrophe = key.IndexOfAny(['\'', '\u2019']);
        if (apostrophe > 0) key = key[..apostrophe];   // "heart's" -> "heart", "you're" -> "you"
        return Map.GetValueOrDefault(key);
    }
}
