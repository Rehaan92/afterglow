using System.IO;
using Afterglow.Core;
using Afterglow.Services;
using Afterglow.Views;

static class Emojis
{
    static List<TimedWord> Words(EmojiBook b, string lrc, EmojiLevel level = EmojiLevel.Maximum) => b.Decorate(LrcParser.Parse(lrc, 999), level).SelectMany(l => l.Words).ToList();

    public static void Logic(Action<string, bool, string> check)
    {
        using var s = typeof(EmojiArt).Assembly.GetManifestResourceStream("emojis.json")!;
        var book = EmojiBook.Parse(new StreamReader(s).ReadToEnd());
        void Is(string name, bool ok, string detail = "") => check("emojis: " + name, ok, detail);
        string Line(string text) => string.Join(" ", Words(book, "[00:01.00]" + text).Select(w => w.Text + (w.Icon is null ? "" : ":" + w.Icon)));
        string? One(string word) => Words(book, "[00:01.00]" + word)[0].Icon;

        Is("at least 500 words and phrases", book.Count >= 500, book.Count.ToString());
        Is("run, running, runs, ran, runnin'", new[] { "run", "running", "Runs,", "ran", "runnin'", "runnin\u2019" }.All(w => One(w) == "\U0001F3C3"));
        Is("doubled letters, -y and -e words", One("babies") == One("baby") && One("dancing") == One("dance") && One("swimming") == One("swim") && One("cried") == One("cry") && One("heart's") == One("heart"));
        Is("phrases before words", Line("my broken heart") == "my broken heart:\U0001F494", Line("my broken heart"));
        Is("phrases in other forms", Line("they broke my heart").EndsWith("heart:\U0001F494"), Line("they broke my heart"));
        Is("filler words get none when something else fits", Line("the fire and the rain") == "the fire:\U0001F525 and the rain:\U0001F327\uFE0F", Line("the fire and the rain"));
        var sad = Words(book, "[00:01.00]never without them"); var plain = Words(book, "[00:01.00]of the and");
        Is("a line without a match gets one for its mood, on the last word", sad.Count(w => w.Icon is not null) == 1 && sad[^1].Icon == "\U0001F940" && plain[^1].Icon == "\U0001F3B5", sad[^1].Icon + plain[^1].Icon);
        var many = Words(book, string.Join("\n", Enumerable.Range(0, 8).Select(i => $"[00:{i * 5:00}.00]fire")));
        Is("alternatives take turns", many.Zip(many.Skip(1)).All(z => z.First.Icon != z.Second.Icon), string.Join("", many.Select(w => w.Icon)));
        var some = Words(book, DemoMedia.Lyrics, EmojiLevel.Some).Where(w => w.Icon is not null).ToList(); var max = Words(book, DemoMedia.Lyrics).Where(w => w.Icon is not null).ToList();
        Is("Off, Some and Maximum differ", Words(book, DemoMedia.Lyrics, EmojiLevel.Off).All(w => w.Icon is null) && some.Count >= 2 && max.Count > some.Count * 1.5 && some.Zip(some.Skip(1)).All(z => z.Second.Start - z.First.Start >= 7), $"{some.Count} and {max.Count}");
        Is("odd words don't match by accident", new[] { "thing", "being", "during", "corner stone".Split(' ')[1] + "r", "never" }.All(w => One(w) is null or "\U0001F3B5" or "\U0001F940"));
        var tl = LyricsTimeline.FromLrc(DemoMedia.Lyrics, 48, book)!;
        Is("they reach the screen", tl.Phrases.SelectMany(p => p.Words).Count(w => w.Icon is not null) == max.Count);
        Console.WriteLine("       " + string.Join(" ", tl.Phrases.SelectMany(p => p.Words).Select(w => w.Text + w.Icon)));
        bool failed = false; try { EmojiBook.Parse("{ oops"); } catch { failed = true; }
        Is("a broken list is noticed", failed);
    }
}
