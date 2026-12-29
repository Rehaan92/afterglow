using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Afterglow.Services;

namespace Afterglow.Dj;

public enum SpotifyMix { Both, Songs, Mashups }

/// <summary>A language to choose songs from: artists who sing in it, and the words under which its mashups are found.</summary>
public sealed record DjLanguage(string Name, string Artists, string Mashups)
{
    public string[] Singers { get; } = Artists.Split(", ");
    public string[] Words { get; } = Mashups.Split(", ");

    public static readonly DjLanguage[] All =
    [
        new("Hindi", "Arijit Singh, Shreya Ghoshal, Pritam, Atif Aslam, Neha Kakkar, Badshah, KK, Sonu Nigam, Jubin Nautiyal, Vishal-Shekhar, Mohit Chauhan, Sunidhi Chauhan", "bollywood mashup, hindi mashup, hindi love mashup, 90s bollywood mashup, bollywood megamix"),
        new("Punjabi", "Diljit Dosanjh, AP Dhillon, Karan Aujla, Sidhu Moose Wala, Guru Randhawa, Ammy Virk, Jasmine Sandlas, Jassie Gill, B Praak, Shubh", "punjabi mashup, bhangra mashup, punjabi megamix"),
        new("Tamil", "Anirudh Ravichander, A.R. Rahman, Sid Sriram, Harris Jayaraj, Yuvan Shankar Raja, Ilaiyaraaja, Dhanush, Santhosh Narayanan, G. V. Prakash", "tamil mashup, kollywood mashup, tamil medley"),
        new("Telugu", "Devi Sri Prasad, Thaman S, Sid Sriram, M.M. Keeravani, Mani Sharma, Anurag Kulkarni, Mangli, Ram Miriyala", "telugu mashup, tollywood mashup, telugu medley"),
        new("Malayalam", "Vineeth Sreenivasan, K. S. Harisankar, Sushin Shyam, Hesham Abdul Wahab, Gopi Sundar, Shaan Rahman, K. J. Yesudas, Vidhu Prathap", "malayalam mashup, malayalam medley"),
        new("Kannada", "Vijay Prakash, Arjun Janya, Sanjith Hegde, V. Harikrishna, Charan Raj, B. Ajaneesh Loknath, Raghu Dixit", "kannada mashup, kannada medley"),
        new("Bengali", "Anupam Roy, Rupam Islam, Fossils, Nachiketa Chakraborty, Iman Chakraborty, Shironamhin, Tahsan, Habib Wahid", "bengali mashup, bangla mashup"),
        new("Marathi", "Ajay-Atul, Avadhoot Gupte, Swapnil Bandodkar, Vaishali Samant, Adarsh Shinde, Mahesh Kale", "marathi mashup, marathi nonstop"),
        new("Gujarati", "Aditya Gadhvi, Kinjal Dave, Geeta Rabari, Osman Mir, Parthiv Gohil, Jigardan Gadhavi", "gujarati mashup, garba nonstop, gujarati medley"),
        new("Urdu", "Nusrat Fateh Ali Khan, Rahat Fateh Ali Khan, Ali Zafar, Ali Sethi, Abida Parveen, Junoon, Strings, Young Stunners, Hasan Raheem", "urdu mashup, qawwali mashup, pakistani mashup"),
        new("English", "The Weeknd, Dua Lipa, Taylor Swift, Bruno Mars, Coldplay, Rihanna, Ed Sheeran, Imagine Dragons, Billie Eilish, Queen, Michael Jackson, Calvin Harris", "pop mashup, mashup, party mashup, dance megamix, 80s medley"),
        new("Spanish", "Bad Bunny, Shakira, KAROL G, J Balvin, Rosal\u00EDa, Juanes, Man\u00E1, Enrique Iglesias, Feid, Rauw Alejandro, Luis Miguel", "mashup latino, reggaeton mashup, latin megamix, popurri"),
        new("Portuguese", "Anitta, Marisa Monte, Jorge Ben Jor, Ivete Sangalo, Seu Jorge, Luan Santana, Tim Maia, IZA, Matu\u00EA", "funk mashup brasil, sertanejo medley, mashup brasileiro, pagode pot-pourri"),
        new("French", "Stromae, Ang\u00E8le, Aya Nakamura, Indila, GIMS, Zaz, Orelsan, Christine and the Queens, Edith Piaf", "french mashup, mashup fran\u00E7ais, medley fran\u00E7ais"),
        new("German", "Apache 207, Nena, AnnenMayKantereit, Peter Fox, Mark Forster, Helene Fischer, Sarah Connor, Die \u00C4rzte, CRO", "deutsch mashup, schlager medley, deutsch megamix"),
        new("Italian", "M\u00E5neskin, Laura Pausini, Eros Ramazzotti, Annalisa, Mahmood, Jovanotti, Ultimo, Elodie, Tiziano Ferro", "italian mashup, italo disco megamix, medley italiano"),
        new("Turkish", "Tarkan, Sezen Aksu, Mabel Matiz, Sertab Erener, Edis, Hadise, Duman, Mor ve \u00D6tesi, Sefo", "turkish mashup, t\u00FCrk\u00E7e mashup, turkish megamix"),
        new("Arabic", "Amr Diab, Nancy Ajram, Fairuz, Elissa, Mohamed Hamaki, Saad Lamjarred, Sherine, Cairokee, Wegz, Balqees", "arabic mashup, arabic medley, arabic megamix"),
        new("Persian", "Ebi, Googoosh, Mohsen Yeganeh, Shadmehr Aghili, Sirvan Khosravi, Hayedeh, Arash", "persian mashup, persian megamix, iranian medley"),
        new("Korean", "BTS, BLACKPINK, IU, NewJeans, Stray Kids, TWICE, SEVENTEEN, aespa, EXO, BIGBANG, ZICO", "kpop mashup, k-pop mashup, kpop megamix"),
        new("Japanese", "YOASOBI, Kenshi Yonezu, Ado, Official HIGE DANdism, Aimyon, LiSA, Fujii Kaze, RADWIMPS, Hikaru Utada, King Gnu", "anime mashup, jpop mashup, j-pop medley"),
        new("Chinese", "Jay Chou, Eason Chan, G.E.M., JJ Lin, Mayday, Teresa Teng, Jolin Tsai, Joker Xue", "mandopop mashup, chinese mashup, cantopop medley"),
        new("Indonesian", "Tulus, Raisa, NOAH, Sheila On 7, Afgan, Isyana Sarasvati, Dewa 19, Mahalini", "indonesia mashup, dangdut nonstop, indonesia medley"),
        new("Filipino", "SB19, Ben&Ben, BINI, Eraserheads, Moira Dela Torre, December Avenue, Sarah Geronimo", "opm mashup, opm medley"),
        new("Russian", "Zemfira, Kino, Monetochka, Zivert, Miyagi & Andy Panda, Polina Gagarina, Molchat Doma", "russian mashup, russian megamix"),
        new("Swahili", "Diamond Platnumz, Sauti Sol, Zuchu, Harmonize, Rayvanny, Ali Kiba, Nandy", "bongo flava mashup, bongo mix, east africa mashup"),
    ];
}

/// <summary>A song that the DJ has picked, and why it is there.</summary>
public sealed record DjPick(Spotify.Song Song, string Language, bool Mashup)
{
    public string Reason => Mashup ? $"{Language} mashup" : Language;
}

/// <summary>
/// Picks random songs and finished mashups on Spotify in the languages that the user likes, and keeps them coming. Spotify itself plays
/// them, one after another: their sound is never read, mixed or changed here, and what is picked is sent to nobody else.
/// </summary>
public sealed partial class SpotifyDj(Spotify spotify, MediaSource system, Settings settings, Random? dice = null)
{
    /// <summary>Songs at the start, songs that are added, and how few may be left before that happens.</summary>
    internal const int First = 24, Again = 12, Low = 3;
    readonly Random _dice = dice ?? Random.Shared;
    readonly HashSet<string> _had = [], _mine = [];
    readonly Queue<DjLanguage> _turns = [];
    List<DjPick> _next = [];
    /// <summary>Songs of an earlier mix that are still in Spotify's queue. They play before anything else, and nobody can take them out again.</summary>
    List<DjPick> _left = [];
    /// <summary>One of those, which is being passed over.</summary>
    DjPick? _passing;
    /// <summary>How many of the next songs are in Spotify's queue, which plays before the rest of its list.</summary>
    int _queued;
    int _strangers, _run;
    bool _adding, _mashupTurn, _listening;
    DateTime _notBefore;

    public Spotify Spotify => spotify;
    public bool On { get; private set; }
    public bool Busy { get; private set; }
    /// <summary>What went wrong, in words for the user.</summary>
    public string? Problem { get; private set; }
    public DjPick? Current { get; private set; }
    public IReadOnlyList<DjPick> Next => _left.Count == 0 ? _next : [.. _left.Where(Wanted), .. _next];
    internal TimeSpan Calm { get; set; } = TimeSpan.FromSeconds(1.2);
    public event Action? Changed;

    IReadOnlyList<DjLanguage> Chosen => DjLanguage.All.Where(l => settings.Dj.Languages.Contains(l.Name)).ToList() is { Count: > 0 } some ? some : DjLanguage.All;

    bool Wanted(DjPick p) => Chosen.Any(l => l.Name == p.Language) && settings.Dj.SpotifyMix switch { SpotifyMix.Songs => !p.Mashup, SpotifyMix.Mashups => p.Mashup, _ => true };

    /// <summary>The user has chosen other languages. If the mix has songs that no longer fit, a new one takes its place, once the user is done choosing.</summary>
    /// <returns>Whether a new mix comes.</returns>
    public bool Rechoose()
    {
        _choices++;
        _turns.Clear();
        if (!On || Current is { } c && Wanted(c) && _next.All(Wanted)) return false;
        _ = Later(_choices);
        return true;
        async Task Later(int mine)
        {
            await Task.Delay(Calm);
            while (Busy) await Task.Delay(50);
            if (mine == _choices && On) await StartAsync();
        }
    }
    int _choices;

    /// <summary>A fresh random mix, which starts playing on Spotify.</summary>
    public async Task StartAsync()
    {
        if (Busy) return;
        if (!spotify.Connected) { Say("Connect Spotify first."); return; }
        if (!spotify.CanPlay) { Say(Spotify.Again); return; }
        int run = ++_run;
        (Busy, Problem) = (true, null);
        Changed?.Invoke();
        try
        {
            _turns.Clear();
            var (songs, problem) = await Gather(First);
            if (run != _run) return;
            problem ??= songs.Count == 0 ? "Spotify found no songs for this. Choose another language." : null;
            problem ??= await spotify.PlayAllAsync([.. songs.Select(s => s.Song)]);
            if (run != _run) return;
            if (problem is not null) { Problem = problem == Spotify.NoPlayer ? "Spotify does not answer. Press Play once in Spotify on this PC, then press the button here again." : problem; return; }
            if (!_listening) { _listening = true; system.TrackChanged += OnTrack; }
            foreach (var s in songs) _mine.Add(Plain(s.Song.Title));
            KeepLeft();
            (On, Current, _next, _strangers, _passing) = (true, songs[0], [.. songs.Skip(1)], 0, null);
        }
        finally { if (run == _run) { Busy = false; Changed?.Invoke(); } }
    }

    /// <summary>The DJ goes home. What Spotify already has in its list stays there.</summary>
    public void Leave()
    {
        if (!On && !Busy) return;
        _run++;
        KeepLeft();
        (On, Busy, Current, _next, _queued, Problem) = (false, false, null, [], 0, null);
        Changed?.Invoke();
    }

    void KeepLeft() { _left = [.. _left, .. _next.Take(_queued)]; _queued = 0; }

    /// <summary>The DJ goes home and Spotify is paused.</summary>
    public void Stop()
    {
        bool was = On;
        Leave();
        if (was && system.IsPlaying && Ours(system)) system.PlayPause();
    }

    static bool Ours(MediaSource m) => m.Track?.AppId.Contains("spotify", StringComparison.OrdinalIgnoreCase) == true;

    void OnTrack()
    {
        if (!On || Busy || !Ours(system)) return;
        string title = Plain(system.Track!.Title), artist = Plain(system.Track.Artist);
        bool Named(DjPick p) => Plain(p.Song.Title) == title;
        // Different songs can have the same title. Windows often names only the first artist, Spotify all of them.
        bool Is(DjPick p) => Named(p) && Plain(p.Song.Artist) is var by && (by.Contains(artist) || artist.Contains(by));
        if (Current is { } c && Is(c)) { _strangers = 0; return; }
        if (_passing is { } gone && Is(gone)) return;
        if (_left.FindIndex(Is) is >= 0 and var old)
        {
            var song = _left[old];
            _left = [.. _left.Skip(old + 1)];
            _strangers = 0;
            if (Wanted(song)) { (Current, _passing) = (song, null); Changed?.Invoke(); }
            else { _passing = song; _ = PassAsync(song); }
            return;
        }
        _passing = null;
        int at = _next.FindIndex(Is);
        if (at < 0 && Current is { } d && Named(d)) { _strangers = 0; return; }
        if (at < 0) at = _next.FindIndex(Named);
        if (at >= 0) (Current, _next, _queued, _strangers) = (_next[at], [.. _next.Skip(at + 1)], Math.Max(0, _queued - at - 1), 0);
        else if (_mine.Contains(title)) _strangers = 0;                  // an earlier one again
        else if (++_strangers >= 3) { Leave(); return; }                 // the user has put on something else
        else return;
        Changed?.Invoke();
        if (_next.Count <= Low) _ = AddAsync();
    }

    /// <summary>On to the next one, because this one is not in a language that the user wants now.</summary>
    async Task PassAsync(DjPick song)
    {
        int run = _run;
        for (int go = 0; go < 3 && On && run == _run && ReferenceEquals(_passing, song); go++)
        {
            system.Next();
            await Task.Delay(1500);
        }
    }

    async Task AddAsync()
    {
        if (_adding || DateTime.UtcNow < _notBefore) return;
        _adding = true;
        int run = _run;
        try
        {
            var (songs, problem) = await Gather(Again);
            foreach (var s in songs)
            {
                if (run != _run) return;
                if ((problem = await spotify.AddAsync(s.Song)) is not null) break;
                _mine.Add(Plain(s.Song.Title));
                if (run != _run) { _left = [.. _left, s]; return; }
                _next = [.. _next.Take(_queued), s, .. _next.Skip(_queued)];
                _queued++;
            }
            if (run != _run) return;
            // Tried once more with the next song, but not at once.
            if (problem is not null) _notBefore = DateTime.UtcNow.AddMinutes(1);
            Changed?.Invoke();
        }
        finally { _adding = false; }
    }

    void Say(string problem) { Problem = problem; Changed?.Invoke(); }

    // ---- choosing ----

    DjLanguage Turn()
    {
        if (_turns.Count == 0) { var all = Chosen.ToArray(); _dice.Shuffle(all); foreach (var l in all) _turns.Enqueue(l); }
        return _turns.Dequeue();
    }

    /// <summary>A few searches in different languages, dealt out in turn so that neither one artist nor one language comes in a row.</summary>
    async Task<(List<DjPick>, string?)> Gather(int want)
    {
        var made = new List<DjPick>();
        string? problem = null;
        for (int round = 0; round < 2 && made.Count < want / 2; round++)
        {
            // Three songs from each search, so that many artists come along.
            var asks = Enumerable.Range(0, want / 3).Select(_ => (Language: Turn(), Mashup: settings.Dj.SpotifyMix switch { SpotifyMix.Songs => false, SpotifyMix.Mashups => true, _ => round == 0 && (_mashupTurn = !_mashupTurn) })).ToList();
            var found = await Task.WhenAll(asks.Select(a => Search(a.Language, a.Mashup)));
            problem = found.Select(f => f.Problem).FirstOrDefault(p => p is not null);
            for (int row = 0; row < 10 && made.Count < want; row++)
                foreach (var (songs, _) in found)
                    if (row < songs.Count && made.Count < want && _had.Add(Key(songs[row]))) made.Add(songs[row]);
            if (problem is not null) break;
        }
        if (_had.Count > 2000) _had.Clear();
        return (made, made.Count > 0 ? null : problem);
    }

    async Task<(List<DjPick> Songs, string? Problem)> Search(DjLanguage language, bool mashup)
    {
        string singer = language.Singers[_dice.Next(language.Singers.Length)], words = language.Words[_dice.Next(language.Words.Length)];
        bool english = mashup && language.Name == "English";
        string ask = english ? Tongue.EnglishMashup(_dice) : mashup ? words : $"artist:\"{singer}\"";
        int from = _dice.Next(mashup ? 5 : 6) * 10;
        for (int go = 0; ; go++)
        {
            var (all, problem) = await spotify.FindAsync(ask, from);
            if (problem is not null) return ([], problem);
            var fit = all.Where(s => s.Uri is not null && (mashup ? IsMix().IsMatch(s.Title) : !IsMix().IsMatch(s.Title) && !IsOdd().IsMatch(s.Title))).ToList();
            // Spotify also finds artists with a similar name. One in other letters can't be compared, so that counts.
            if (!mashup) fit = fit.Where(s => Tongue.By(s, singer)).ToList() is { Count: > 0 } own ? own : [.. fit.Where(s => Tongue.OtherLetters(s.Artist))];
            fit = [.. fit.Where(s => Tongue.Fits(s, language, mashup))];
            fit = [.. fit.Where(s => !_had.Contains(Key(new(s, language.Name, mashup))))];
            if (fit.Count > 0)
            {
                var picks = fit.ToArray();
                _dice.Shuffle(picks);
                return ([.. picks.Select(s => new DjPick(s, language.Name, mashup))], null);
            }
            if (go == 2 || go == 1 && !mashup) return ([], null);
            (ask, from) = go == 0 ? (ask, 0) : (english ? Tongue.EnglishMashup(_dice) : $"{language.Name} mashup", 0);
        }
    }

    /// <summary>The same song in another version counts as the same, but mashups are often told apart only by what stands behind the name.</summary>
    static string Key(DjPick p) => (p.Mashup ? Plain(p.Song.Title) : Plain(Version().Replace(p.Song.Title, ""))) + "|" + Plain(p.Song.Artist.Split(", ")[0]);

    /// <summary>Small letters without accents.</summary>
    internal static string Plain(string text)
    {
        var made = new StringBuilder(text.Length);
        foreach (char c in text.Normalize(NormalizationForm.FormD)) if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) made.Append(char.ToLowerInvariant(c));
        return made.ToString().Trim();
    }

    [GeneratedRegex(@"mash[\s-]?up|mega[\s-]?mix|medley|non[\s-]?stop|mixtape|\bdj mix\b|popurr[ií]|pot[\s-]?pourri|मैशअप|매쉬업|マッシュアップ|メドレー", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex IsMix();
    [GeneratedRegex(@"karaoke|tribute|instrumental|commentary|made famous|in the style of|ringtone|\bintro\b|\binterlude\b|\bskit\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex IsOdd();
    [GeneratedRegex(@"\s+-\s.*$|\s*[\(\[].*$", RegexOptions.CultureInvariant)]
    private static partial Regex Version();
}
