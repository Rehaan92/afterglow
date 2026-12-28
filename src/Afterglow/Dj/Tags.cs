using System.Buffers.Binary;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace Afterglow.Dj;

/// <summary>What a music file says about itself.</summary>
public sealed record SongTags(string Title, string Artist, string Album, byte[]? Cover, string? Lrc, string Genre = "", int Year = 0);

/// <summary>Reads title, artist, album, cover and synced lyrics from MP3, M4A, FLAC and WAV files. A damaged file only loses its details.</summary>
public static partial class Tags
{
    const int MostText = 1 << 20, MostCover = 24 << 20;

    sealed class Found { public string? Title, Artist, AlbumArtist, Album, Lyrics, Genre, Date; public byte[]? Cover; public bool Front; }

    /// <param name="cover">Without it the picture is skipped, which is quicker for a list.</param>
    public static SongTags Read(string path, bool cover = true)
    {
        var t = new Found();
        try
        {
            using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16);
            var head = new byte[12];
            int got = f.ReadAtLeast(head, 12, false);
            string first = Encoding.Latin1.GetString(head, 0, got);
            f.Position = 0;
            if (first.StartsWith("ID3")) { Id3(f, t, cover); if (Four(f) == "fLaC") Flac(f, t, cover); }
            else if (first.StartsWith("fLaC")) { f.Position = 4; Flac(f, t, cover); }
            else if (first.StartsWith("RIFF")) Riff(f, t, cover);
            else if (first.Length >= 8 && first[4..8] == "ftyp") Mp4(f, 0, f.Length, t, cover, 0);
            if (t.Title is null && f.Length > 128) Id3v1(f, t);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or OverflowException or IndexOutOfRangeException) { }

        var (title, artist) = FromName(path);
        if (cover && t.Cover is null) t.Cover = Beside(path);
        string by = Clean(t.Artist) ?? Clean(t.AlbumArtist) ?? (Clean(t.Title) is null ? artist : "");
        return new SongTags(Clean(t.Title) ?? title, by, Clean(t.Album) ?? "", t.Cover, Lyrics(path, t.Lyrics), Genre(t.Genre), Year(t.Date));
    }

    // The numbers that old files have instead of a name
    static readonly string[] Genres = ("Blues|Classic Rock|Country|Dance|Disco|Funk|Grunge|Hip-Hop|Jazz|Metal|New Age|Oldies|Other|Pop|R&B|Rap|Reggae|Rock|Techno|Industrial|Alternative|Ska|Death Metal|Pranks|Soundtrack|Euro-Techno|" +
        "Ambient|Trip-Hop|Vocal|Jazz Funk|Fusion|Trance|Classical|Instrumental|Acid|House|Game|Sound Clip|Gospel|Noise|Alternative Rock|Bass|Soul|Punk|Space|Meditative|Instrumental Pop|Instrumental Rock|Ethnic|Gothic|Darkwave|" +
        "Techno-Industrial|Electronic|Pop Folk|Eurodance|Dream|Southern Rock|Comedy|Cult|Gangsta|Top 40|Christian Rap|Pop Funk|Jungle|Native American|Cabaret|New Wave|Psychedelic|Rave|Showtunes|Trailer|Lo-Fi|Tribal|Acid Punk|Acid Jazz|" +
        "Polka|Retro|Musical|Rock & Roll|Hard Rock").Split('|');
    [GeneratedRegex(@"\(?(\d{1,3})\)?")] private static partial Regex GenreNumber();
    [GeneratedRegex(@"(19|20)\d\d")] private static partial Regex FourDigits();

    internal static string Genre(string? s)
    {
        if (Clean(s) is not { } g) return "";
        // "(17)", "17", or "(17)Rock"
        g = GenreNumber().Replace(g, m => (m.Length == g.Length || m.Value[0] == '(' && m.Value[^1] == ')') && int.Parse(m.Groups[1].Value) is var n && n < Genres.Length ? Genres[n] + " " : m.Value).Trim();
        return g.Length > 80 ? g[..80] : g;
    }
    internal static int Year(string? s) => s is not null && FourDigits().Match(s) is { Success: true } m ? int.Parse(m.Value) : 0;

    static string? Clean(string? s) => s?.Replace('\0', ' ').Trim() is { Length: > 0 } x ? x : null;

    [GeneratedRegex(@"^\s*\d{1,3}\s*[-._)]\s*|^\s*\d{2}\s+")] private static partial Regex Number();
    [GeneratedRegex(@"\[\d+:\d{1,2}")] private static partial Regex Timed();

    /// <summary>"03 - Artist - Title.mp3"</summary>
    internal static (string Title, string Artist) FromName(string path)
    {
        string name = Path.GetFileNameWithoutExtension(path).Replace('_', ' ').Trim(), bare = Number().Replace(name, "").Trim();
        if (bare.Length == 0) bare = name;
        int dash = bare.IndexOf(" - ", StringComparison.Ordinal);
        return dash > 0 ? (bare[(dash + 3)..].Trim(), bare[..dash].Trim()) : (bare, "");
    }

    /// <summary>An .lrc file beside the song comes first, because someone has put it there on purpose.</summary>
    static string? Lyrics(string path, string? inside)
    {
        try
        {
            string file = Path.ChangeExtension(path, ".lrc");
            if (File.Exists(file) && new FileInfo(file).Length < MostText && File.ReadAllText(file) is var text && Timed().IsMatch(text)) return text;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return inside is not null && Timed().IsMatch(inside) ? inside : null;
    }

    static byte[]? Beside(string path)
    {
        try
        {
            string folder = Path.GetDirectoryName(path)!;
            foreach (var n in new[] { "cover.jpg", "folder.jpg", "cover.png", "folder.png", "front.jpg" })
                if (Path.Combine(folder, n) is var file && File.Exists(file) && new FileInfo(file).Length < MostCover) return File.ReadAllBytes(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return null;
    }

    static byte[] Take(Stream f, long n)
    {
        if (n < 0 || n > f.Length - f.Position) throw new IOException("cut off");
        var b = new byte[n];
        f.ReadExactly(b);
        return b;
    }

    static string Four(Stream f) => f.Length - f.Position >= 4 ? Encoding.Latin1.GetString(Take(f, 4)) : "";

    // ---- MP3 ----

    static int Safe(ReadOnlySpan<byte> b) => (b[0] & 127) << 21 | (b[1] & 127) << 14 | (b[2] & 127) << 7 | b[3] & 127;

    static byte[] Synced(byte[] b)
    {
        var o = new List<byte>(b.Length);
        for (int i = 0; i < b.Length; i++) { o.Add(b[i]); if (b[i] == 0xFF && i + 1 < b.Length && b[i + 1] == 0) i++; }
        return [.. o];
    }

    static void Id3(Stream f, Found t, bool cover)
    {
        var head = Take(f, 10);
        int version = head[3], size = Safe(head.AsSpan(6));
        long end = f.Position + size;
        if (size > 64 << 20) { f.Position = Math.Min(end, f.Length); return; }
        var all = Take(f, Math.Min(size, f.Length - f.Position));
        if ((head[5] & 0x80) != 0 && version < 4) all = Synced(all);
        int at = 0;
        if ((head[5] & 0x40) != 0 && version >= 3) at = version == 4 ? Safe(all) : BinaryPrimitives.ReadInt32BigEndian(all) + 4;
        int named = version == 2 ? 3 : 4, header = version == 2 ? 6 : 10;
        while (at + header < all.Length && all[at] != 0)
        {
            string id = Encoding.Latin1.GetString(all, at, named);
            int n = version == 2 ? all[at + 3] << 16 | all[at + 4] << 8 | all[at + 5] : version == 4 ? Safe(all.AsSpan(at + 4)) : BinaryPrimitives.ReadInt32BigEndian(all.AsSpan(at + 4));
            int flags = version == 2 ? 0 : all[at + 9];
            at += header;
            if (n <= 0 || at + n > all.Length) break;
            var data = all[at..(at + n)];
            at += n;
            if (version == 4)
            {
                if ((flags & 0x0C) != 0) continue;                       // compressed or encrypted
                if ((flags & 1) != 0) data = data[4..];
                if ((flags & 2) != 0) data = Synced(data);
            }
            switch (id)
            {
                case "TIT2" or "TT2": t.Title ??= Text(data[0], data.AsSpan(1)); break;
                case "TPE1" or "TP1": t.Artist ??= Text(data[0], data.AsSpan(1)).Replace("\0", ", "); break;
                case "TPE2" or "TP2": t.AlbumArtist ??= Text(data[0], data.AsSpan(1)); break;
                case "TALB" or "TAL": t.Album ??= Text(data[0], data.AsSpan(1)); break;
                case "TCON" or "TCO": t.Genre ??= Text(data[0], data.AsSpan(1)).Replace("\0", ", "); break;
                // The year it first came out says more than that of a new edition.
                case "TDOR" or "TORY" or "TOR": if (Year(Text(data[0], data.AsSpan(1))) > 0) t.Date = Text(data[0], data.AsSpan(1)); break;
                case "TDRC" or "TYER" or "TYE" or "TDRL": t.Date ??= Text(data[0], data.AsSpan(1)); break;
                case "USLT" or "ULT" when data.Length > 5: { int a = After(data, 4, data[0]); t.Lyrics ??= Text(data[0], data.AsSpan(a)); break; }
                case "SYLT" or "SLT" when data.Length > 8 && data[4] == 2: t.Lyrics = Timeline(data) ?? t.Lyrics; break;
                case "APIC" when cover:
                {
                    int m = Array.IndexOf(data, (byte)0, 1);
                    if (m < 0) break;
                    Picture(t, data[m + 1] == 3, data[After(data, m + 2, data[0])..]);
                    break;
                }
                case "PIC" when cover: Picture(t, data[4] == 3, data[After(data, 5, data[0])..]); break;
            }
        }
        f.Position = Math.Min(end, f.Length);
    }

    static void Picture(Found t, bool front, byte[] data)
    {
        if (data.Length < 100 || data.Length > MostCover || t.Cover is not null && (t.Front || !front)) return;
        (t.Cover, t.Front) = (data, front);
    }

    /// <summary>The first byte after a text that ends with a zero.</summary>
    static int After(byte[] b, int from, byte kind)
    {
        if (kind is 1 or 2) { for (int i = from; i + 1 < b.Length; i += 2) if (b[i] == 0 && b[i + 1] == 0) return i + 2; }
        else for (int i = from; i < b.Length; i++) if (b[i] == 0) return i + 1;
        return b.Length;
    }

    static string Text(byte kind, ReadOnlySpan<byte> b)
    {
        string s = kind switch
        {
            1 when b.Length >= 2 && b[0] == 0xFE => Encoding.BigEndianUnicode.GetString(b[2..]),
            1 => Encoding.Unicode.GetString(b.Length >= 2 && b[0] == 0xFF ? b[2..] : b),
            2 => Encoding.BigEndianUnicode.GetString(b),
            3 => Encoding.UTF8.GetString(b),
            _ => Encoding.Latin1.GetString(b),
        };
        return s.TrimEnd('\0');
    }

    /// <summary>Synced lyrics inside the file, as an .lrc text.</summary>
    static string? Timeline(byte[] d)
    {
        if (d[0] > 3) return null;                    // times in milliseconds
        var text = new StringBuilder();
        for (int at = After(d, 6, d[0]); at < d.Length;)
        {
            int next = After(d, at, d[0]);
            if (next + 4 > d.Length) break;
            uint ms = BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(next));
            text.Append(System.Globalization.CultureInfo.InvariantCulture, $"[{ms / 60000:00}:{ms % 60000 / 1000.0:00.00}]{Text(d[0], d.AsSpan(at, next - at)).Trim()}\n");
            at = next + 4;
        }
        return text.Length > 0 ? text.ToString() : null;
    }

    static void Id3v1(Stream f, Found t)
    {
        f.Position = f.Length - 128;
        var b = Take(f, 128);
        if (b[0] != 'T' || b[1] != 'A' || b[2] != 'G') return;
        string Part(int at) => Encoding.Latin1.GetString(b, at, 30).Split('\0')[0];
        (t.Title, t.Artist, t.Album) = (Part(3), t.Artist ?? Part(33), t.Album ?? Part(63));
        t.Date ??= Encoding.Latin1.GetString(b, 93, 4);
        if (b[127] < Genres.Length) t.Genre ??= Genres[b[127]];
    }

    // ---- FLAC ----

    static void Flac(Stream f, Found t, bool cover)
    {
        while (true)
        {
            var h = Take(f, 4);
            int kind = h[0] & 127, n = h[1] << 16 | h[2] << 8 | h[3];
            long next = f.Position + n;
            if (kind == 4) Comments(Take(f, n), t);
            else if (kind == 6 && cover)
            {
                var b = Take(f, n);
                int Big(int at) => BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(at));
                int mime = Big(4), about = Big(8 + mime), at = 12 + mime + about + 16;
                Picture(t, Big(0) == 3, b[(at + 4)..(at + 4 + Big(at))]);
            }
            f.Position = next;
            if ((h[0] & 128) != 0) return;
        }
    }

    static void Comments(byte[] b, Found t)
    {
        int Little(int at) => BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(at));
        int at = 4 + Little(0), many = Little(at);
        at += 4;
        for (int i = 0; i < many && at + 4 <= b.Length; i++)
        {
            int n = Little(at);
            string s = Encoding.UTF8.GetString(b, at + 4, n);
            at += 4 + n;
            int eq = s.IndexOf('=');
            if (eq < 0) continue;
            string value = s[(eq + 1)..];
            switch (s[..eq].ToUpperInvariant())
            {
                case "TITLE": t.Title ??= value; break;
                case "ARTIST": t.Artist = t.Artist is null ? value : t.Artist + ", " + value; break;
                case "ALBUMARTIST": t.AlbumArtist ??= value; break;
                case "ALBUM": t.Album ??= value; break;
                case "GENRE": t.Genre = t.Genre is null ? value : t.Genre + ", " + value; break;
                case "ORIGINALDATE" or "ORIGINALYEAR": if (Year(value) > 0) t.Date = value; break;
                case "DATE" or "YEAR": t.Date ??= value; break;
                case "SYNCEDLYRICS": t.Lyrics = value; break;
                case "LYRICS" or "UNSYNCEDLYRICS": t.Lyrics ??= value; break;
            }
        }
    }

    // ---- WAV ----

    static void Riff(Stream f, Found t, bool cover)
    {
        f.Position = 12;
        while (f.Position + 8 <= f.Length)
        {
            string id = Four(f);
            long n = BinaryPrimitives.ReadUInt32LittleEndian(Take(f, 4)), next = f.Position + n + (n & 1);
            if (id is "id3 " or "ID3 ") Id3(f, t, cover);
            else if (id == "LIST" && n < MostText && Take(f, Math.Min(n, f.Length - f.Position)) is { Length: > 4 } b && Encoding.Latin1.GetString(b, 0, 4) == "INFO")
                for (int at = 4; at + 8 <= b.Length;)
                {
                    int m = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(at + 4));
                    if (m < 0 || at + 8 + m > b.Length) break;
                    string value = Encoding.UTF8.GetString(b, at + 8, m).Split('\0')[0];
                    switch (Encoding.Latin1.GetString(b, at, 4)) { case "INAM": t.Title ??= value; break; case "IART": t.Artist ??= value; break; case "IPRD": t.Album ??= value; break; case "IGNR": t.Genre ??= value; break; case "ICRD": t.Date ??= value; break; }
                    at += 8 + m + (m & 1);
                }
            if (next > f.Length) return;
            f.Position = next;
        }
    }

    // ---- M4A ----

    static void Mp4(Stream f, long from, long to, Found t, bool cover, int depth)
    {
        f.Position = from;
        while (f.Position + 8 <= to)
        {
            long start = f.Position, size = BinaryPrimitives.ReadUInt32BigEndian(Take(f, 4));
            string id = Four(f);
            if (size == 1) size = BinaryPrimitives.ReadInt64BigEndian(Take(f, 8)); else if (size == 0) size = to - start;
            if (size < 8 || start + size > to) return;
            if (id is "moov" or "udta" or "ilst" && depth < 6) Mp4(f, f.Position, start + size, t, cover, depth + 1);
            else if (id == "meta") Mp4(f, f.Position + 4, start + size, t, cover, depth + 1);
            else if (depth > 2 && id is "\u00A9nam" or "\u00A9ART" or "aART" or "\u00A9alb" or "\u00A9lyr" or "\u00A9gen" or "\u00A9day" or "gnre" or "covr" && size < MostCover)
            {
                var b = Take(f, start + size - f.Position);
                if (b.Length > 16 && Encoding.Latin1.GetString(b, 4, 4) == "data")
                {
                    int n = Math.Min(b.Length, BinaryPrimitives.ReadInt32BigEndian(b));
                    if (id == "covr") { if (cover) Picture(t, true, b[16..n]); }
                    else if (id == "gnre") { if (n >= 18 && (b[16] << 8 | b[17]) - 1 is >= 0 and var g && g < Genres.Length) t.Genre ??= Genres[g]; }
                    else
                    {
                        string s = Encoding.UTF8.GetString(b, 16, n - 16);
                        switch (id) { case "\u00A9nam": t.Title ??= s; break; case "\u00A9ART": t.Artist ??= s; break; case "aART": t.AlbumArtist ??= s; break; case "\u00A9alb": t.Album ??= s; break; case "\u00A9gen": t.Genre ??= s; break; case "\u00A9day": t.Date ??= s; break; default: t.Lyrics ??= s; break; }
                    }
                }
            }
            f.Position = start + size;
        }
    }
}
