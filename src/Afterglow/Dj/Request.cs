using System.Globalization;
using System.Text.RegularExpressions;

namespace Afterglow.Dj;

/// <summary>Things that are done at once.</summary>
public enum Order { None, Skip, MixNow, Pause, Play, Previous, Undo, Clear, Other, WhatNext, WhatNow, Help }

/// <summary>A part of a request: "first calm for 20 minutes".</summary>
public sealed class Stage
{
    public double? Seconds { get; set; }
    public int? Songs { get; set; }
    /// <summary>More or less energy than now.</summary>
    public double Push { get; set; }
    /// <summary>The energy itself, 0..1.</summary>
    public double? Energy { get; set; }
    /// <summary>Build up or cool down on the way.</summary>
    public EnergyPlan? Ramp { get; set; }
    public double? RampTo { get; set; }
    /// <summary>1 for faster than now, -1 for slower.</summary>
    public int Pace { get; set; }
    public Mood? Mood { get; set; }
    public List<Taste> Want { get; } = [];
    public bool Empty => Seconds is null && Songs is null && !Asks;
    /// <summary>Something that decides which songs come.</summary>
    public bool Asks => Push != 0 || Energy is not null || Ramp is not null || Pace != 0 || Mood is not null || Want.Count > 0;
}

/// <summary>
/// A wish in words, understood on this PC: with a list of words and phrases, the names in the library, and patience with typing mistakes.
/// Nothing is sent anywhere.
/// </summary>
public sealed partial class Request
{
    public List<Stage> Stages { get; } = [];
    public List<Taste> Never { get; } = [];
    public List<Taste> Only { get; } = [];
    public List<Taste> Less { get; } = [];
    /// <summary>For the whole set.</summary>
    public EnergyPlan? Plan { get; private set; }
    public List<Action<DjSettings>> Set { get; } = [];
    public Order Do { get; private set; }
    /// <summary>A certain song that was asked for.</summary>
    public List<DjSong> Play { get; } = [];
    /// <summary>What was asked for before no longer counts.</summary>
    public bool Forget { get; private set; }
    /// <summary>What was understood, for the answer.</summary>
    public List<string> Said { get; } = [];
    /// <summary>A name that is not in the library.</summary>
    public List<string> Missing { get; } = [];
    public List<string> Unknown { get; } = [];
    /// <summary>About the song that plays, but none does.</summary>
    public bool NeedsSong { get; private set; }

    public bool Understood => Stages.Count > 0 || Never.Count > 0 || Only.Count > 0 || Less.Count > 0 || Plan is not null || Set.Count > 0 || Do != Order.None || Play.Count > 0 || Forget;

    // ---- the words ----

    // On the left what it means, on the right how people say it. Longer phrases win.
    const string Phrases = """
        calmer: calmer|less energy|lower energy|less energetic|less intense|less crazy|more calm|more chill|more relaxed|more relaxing|more mellow|mellower|softer|gentler|chiller|calm down|calm it down|chill out|tone it down|tone down|take it down|bring it down|bring the energy down|turn down the energy|lower the energy|less loud|something quieter|quieter songs|quieter music|less hype|dial it back|energy down|turn the energy down|take it easy|ease off
        livelier: livelier|more energy|more energetic|higher energy|more intense|more hype|more lively|harder|heavier|wilder|crazier|hype it up|hype me up|turn up the energy|raise the energy|bring the energy up|bring it up|bring up the energy|amp it up|energy up|turn the energy up|get the energy up|pump it up|kick it up|step it up|spice it up|more upbeat|more power|more exciting|more fun|less boring|less calm|less chill|peppier|wake me up|wake up|louder songs|louder music
        slower: slower|slow it down|slow things down|slow down|less fast|slower songs|slower music|lower bpm|lower tempo|slower tempo|decrease the tempo
        faster: faster|speed up|speed it up|speed things up|quicker|pick up the pace|pick it up|less slow|faster songs|faster music|higher bpm|higher tempo|faster tempo|increase the tempo|more speed
        happier: happier|more happy|cheer me up|cheerier|more cheerful|less sad|less depressing|less dark|more positive|brighter|cheer up|less gloomy|less sadness
        sadder: sadder|more sad|darker|more emotional|less happy|less cheerful|moodier|gloomier
        calm: calm|calming|quiet|soft|gentle|mellow|soothing|peaceful|smooth songs|smooth music|low energy|easy listening|light music|romantic|love songs|love song|romance|slow jams|slow dance
        lively: lively|energetic|upbeat|high energy|hype|loud|hard|heavy|intense|bangers|banger|wild|crazy|powerful|exciting|hits hard|aggressive|pumped|fun|danceable|energizing
        boring: boring|dull|sleepy music|too boring|so boring|bored
        slow: slow
        fast: fast|quick|high tempo|uptempo|up tempo
        sad: sad|melancholic|melancholy|depressing|emotional|gloomy|dark|heartbreak|breakup|crying|unhappy|moody
        happy: happy|cheerful|positive|joyful|feel good|feelgood|good mood|good vibes|sunny|bright|uplifting|summer|summery
        wordless: instrumental|instrumentals|wordless|no vocals|without vocals|no singing|without singing|no lyrics|without lyrics|no words|without words|without voices|no voices
        sung: with vocals|vocals|with singing|with lyrics|sing along|singalong|singing|lyrics
        party: party|parties|dance|dancing|dance floor|dancefloor|club|clubbing|disco night|birthday|celebration|celebrate
        workout: workout|work out|working out|gym|exercise|exercising|training|running|run|jogging|cardio|lifting|weights
        focus: focus|focusing|study|studying|concentrate|concentration|homework|coding|programming|reading|revision|exam|exams|while i work|for work|working
        latenight: late night|late at night|night time|nighttime|midnight|night drive|at night|tonight|late evening
        sleep: sleep|sleeping|fall asleep|sleepy|bed|bedtime|go to bed|nap|falling asleep
        chill: chill|chilled|chilling|relax|relaxing|relaxed|relaxation|unwind|laid back|laidback|lounge|dinner|cooking|cook|eating|guests|rainy day|bath|yoga|meditation|meditate|massage|cozy
        drive: road trip|roadtrip|driving|drive|car ride|in the car
        buildup: build up|build it up|buildup|building up|build the energy|build energy|build|ramp up|ramp it up|slowly get faster|get more energetic|gradually faster|slowly faster|warm up|warmup|rise|bigger and bigger
        winddown: cool down|cooldown|cool it down|wind down|wind it down|winding down|slowly calm down|slowly get calmer|gradually calmer|gradually slower|slowly slower|slowly slow down|ramp down|bring us down|fade down|get calmer
        wave: up and down|ups and downs|wave|waves|mix of fast and slow|fast and slow
        steady: steady|same energy|keep the energy|keep this energy|same level|keep it steady|constant|keep it like this|keep it like that|stay like this|stay like that|keep this going|dont change anything
        bigfinish: big finish|big finale|big ending|huge finish|grand finale|end big|finish big|big drop|the peak|climax|finish strong|end strong|end on a high|peak
        then: then|than|and then|after that|afterwards|afterward|later|later on|followed by|next up|at the end|in the end|at last|finally|end with|finish with|ending with|end on|and end|end|finish|and finish|before ending with|last
        start: first|start with|start off with|start off|starting with|begin with|at first|to start|start|begin
        but: but|and also|also|plus|instead|however|though|although|as long as
        no: no|not|rather than|instead of|dont|do not|without|never|avoid|except|except for|apart from|other than|stop playing|dont play|do not play|dont want|do not want|dont want any|i dont want|dont like|do not like|i dont like|hate|i hate|no more|not any|none of|nothing|get rid of|remove|exclude|leave out|ban|sick of|tired of|bored of|enough|skip all|skip the|skip any|anything but|everything but|everything except|anything except|stop with|dont give me|dont put on|dont add|dont wanna hear|dont want to hear|never play|please no|zero|minus
        less: less|fewer|not so many|not as many|not so much|not as much|not too many|not too much
        only: only|nothing but|exclusively|just only|all|entirely|strictly|stick to|stay with|stay on|nothing except|purely
        more: more|lots of|a lot of|many|mostly|mainly|loads of|plenty of
        too: too|so|that|way too|a bit too|much too|far too|as
        abit: a bit|a little|a little bit|slightly|bit|little|somewhat|kinda|kind of|a touch|a tad|slowly|gradually
        much: much|a lot|way|very|really|super|far|extremely|a whole lot|lot|even|extra|most|totally|loads
        over: over|above|more than|at least|faster than|higher than|minimum|min of|longer than|no less than|not less than|not under|not below|not slower than|no slower than|greater than
        under: under|below|less than|at most|slower than|lower than|maximum|shorter than|no more than|not more than|not over|not above|up to|not faster than|no faster than|not longer than
        since: since|newer than|later than
        before: before|older than|earlier than|until
        between: between
        around: around|about|roughly|approximately|near|circa
        from: from
        to: to|till
        by: by|artist|the artist|the band|the singer|band|singer|music of|songs of
        for: for|during|over the next|for the next|for about|for around|the next|next
        in: in|after|in about|after about
        bpm: bpm|beats per minute|beats a minute|tempo
        minutes: minutes|minute|mins|min|minuets|minuts
        hours: hours|hour|hrs|hr
        songs: songs|song|tracks|track|tunes|tune|titles
        play: play|put on|put in|throw in|queue|queue up|add|give me|gimme|i want to hear|i wanna hear|want to hear|wanna hear|hear|listen to|i want|want|lets hear|play me|give us|show me|some|something|bring on|include|find|find me|need|i need|choose|pick
        make: make|make it|get|keep|go|lets go|have|do
        called: called|named|the song|the track|this song called|song called|a song called|titled
        thisartist: this artist|same artist|this singer|this band|this guy|this girl|same singer|same band|him|her|them|the same artist|this rapper
        thisalbum: this album|same album|the album|the same album
        thisgenre: this genre|same genre|this type of music|this kind of music|the same genre|this style|same style
        similar: similar|songs like|something like|music like|sounds like|stuff like|similar to|songs similar to|music similar to|something like this|songs like this|music like this|more like|songs like that|more like this|more like this one|more like this song|more like that|more songs like this|more songs like this one|like this|like this one|like this song|same vibe|this vibe|similar to this|similar to this one|same mood|along these lines|like that|same feel|in this style|like it
        unheard: unheard|not heard|havent heard|i havent heard|that i havent heard|not played|havent played|not played yet|havent been played|unplayed|didnt hear|new to me
        old: old|oldies|old school|oldschool|classics|older|vintage|retro|throwback|throwbacks
        newest: new|newest|newer|recent|modern|latest|current|fresh
        short: short|shorter songs
        long: long|longer songs
        skip: skip|skip it|skip this|skip this song|skip this one|skip song|next song|next one|next track|next song please|play the next song|play the next one|change the song|change song|change this song|change it|i dont like this|i dont like this song|dont like this song|i hate this song|i hate this|hate this song|this song sucks|not this song|not this one|not this|boring song|go to the next song|move on
        other: something else|something different|another one|another song|other song|different song|a different song|pick another|pick another one|not that one|choose another|choose another one|change the next song|another next song
        mixnow: mix now|mix it now|transition now|mix in the next song|mix the next song|drop the next one|drop it
        pause: pause|pause it|stop|stop it|stop the music|pause the music|stop music|pause music|be quiet|silence|shut up|stop playing music
        resume: resume|play some music|play me some music|put on some music|play me something|play some songs|play me a song|play a song|continue|go on|carry on|unpause|start the music|play music|start playing|play the music|play something|start music
        previous: previous|previous song|last song|go back|play the last song|play the previous song|back|play that again|the song before
        undo: undo|undo that|undo it|undo this|take that back|change it back|put it back
        clear: clear the queue|clear queue|empty the queue|clear everything|remove everything|delete the queue|clear the list|remove all songs
        forget: forget that|forget it|forget everything|reset|reset everything|back to normal|anything|play anything|play whatever|whatever|anything you want|anything you like|whatever you want|whatever you like|you choose|you decide|dj choice|djs choice|normal|start over|no rules|forget the rules|forget all
        whatnext: whats next|what is next|what comes next|whats coming|whats coming up|whats up next|which song is next|what song is next|what will you play|what are you going to play
        whatnow: whats playing|what is playing|what song is this|which song is this|whats this song|what is this song|whats this|who is this|who sings this|who is singing|name of this song|what is this|whos this
        help: help|what can you do|what can i say|what can i ask|what can i type|how does this work|commands
        surprise: surprise me|surprise us|surprise|something random|random|shuffle|shuffle it|mix it up|more variety|be creative|more adventurous|adventurous|take risks|more risks|go wild|variety
        safe: play it safe|safe|less adventurous|less random|no surprises
        endless: endless|endlessly|never stop|dont stop|dont stop the music|keep going|keep playing|nonstop|non stop|forever|all night|all day|go on forever|keep the music going|infinite
        myorder: my order|keep my order|in my order|in order|dont change the order|keep the order|as i added them|original order
        smartorder: smart order|best order|reorder|sort them|sort the queue|sort|order them|put them in order|fix the order
        highlights: highlights|best parts|the best parts|only the best parts|only the best part|best part|just the best parts|only highlights|only the chorus|choruses|only the choruses|shorter versions|only the drops
        fullsongs: full songs|whole songs|full song|whole song|entire songs|complete songs|play the full songs|the whole songs|no highlights
        voiceon: say the titles|say the names|announce the songs|announce|announce them|talk|voice on|turn on the voice|say the song names|tell me the titles|tell me the song names|dj voice|speak|introduce the songs|with a voice
        voiceoff: stop talking|dont talk|no talking|no voice|voice off|turn off the voice|dont announce|no announcements|without talking|stop announcing|dont say the titles|dont speak|no dj voice
        longmix: longer mixes|longer transitions|longer transition|longer mix|long mixes|long transitions|longer blends|long blends|slower transitions|longer fades|longer changes
        shortmix: shorter mixes|shorter transitions|shorter transition|shorter mix|short mixes|short transitions|quicker transitions|faster transitions|quick transitions|fast transitions|quicker mixes|shorter blends|shorter changes
        smoothfade: smooth fade|smooth fades|smooth transitions|smoother transitions|smooth mixes|smoother mixes|crossfade|crossfades|fade between songs|simple fades|fades|smoother
        beatmatch: beat match|beat matching|beatmatch|beatmatching|match the beats
        bassswap: bass swap|bass swaps|swap the bass
        filtersweep: filter sweep|filter sweeps|filters|filter
        echoout: echo out|echo|echoes|echo outs|echos
        loopbuild: loop and build|loops|loop|loop build
        quickcut: quick cut|quick cuts|hard cut|hard cuts|cuts|cut|cut hard|fast cuts
        automix: automatic transitions|auto transitions|any transition|all transitions|mix the transitions|different transitions|transitions
        volup: volume up|turn it up|turn up|turn up the volume|louder|turn the volume up|raise the volume|increase the volume|make it louder|more volume
        voldown: volume down|turn it down|turn down|turn down the volume|quieter|turn the volume down|lower the volume|decrease the volume|less volume|make it quieter|too loud
        """;

    // What the genre field of a file may say
    const string GenreWords = """
        rock: rock|rock music|rock and roll > rock|grunge|rocknroll
        metal: metal|heavy metal|metalcore|death metal > metal|metalcore|deathcore
        punk: punk|punk rock|pop punk > punk
        pop: pop|pop music > pop|synthpop|electropop|dance pop
        hip hop: hiphop|hip hop|rap|rap music|trap|drill|rappers > hip hop|hiphop|rap|trap|drill|gangsta|grime
        r&b: rnb|r and b|r b|rhythm and blues|soul > r and b|rnb|r b|soul|neo soul
        jazz: jazz|jazzy > jazz|swing|bebop
        blues: blues > blues
        classical: classical|classic music|classical music|orchestra|orchestral|piano|opera > classical|orchestral|piano|opera|baroque|romantic era
        country: country|country music > country|americana|bluegrass
        folk: folk|acoustic|folk music > folk|acoustic|singer songwriter
        electronic: electronic|electronica|edm|electro|electronic music|dance music > electronic|electronica|edm|electro|house|techno|trance|dubstep|drum and bass|dnb|dance|hardstyle|eurodance|garage|synthwave|big room|breakbeat|jungle|rave
        house: house|house music|deep house|tech house > house
        techno: techno > techno
        trance: trance > trance|psytrance
        dubstep: dubstep > dubstep
        drum and bass: drum and bass|dnb|d and b|drum n bass > drum and bass|dnb|jungle|drum n bass
        hardstyle: hardstyle|hardcore > hardstyle|hardcore
        phonk: phonk > phonk
        reggae: reggae|dancehall|ska > reggae|dancehall|ska|dub
        latin: latin|latino|salsa|bachata|merengue|spanish > latin|latino|salsa|bachata|merengue|reggaeton|latin pop|spanish|cumbia|urbano latino|musica mexicana
        reggaeton: reggaeton|regueton|perreo > reggaeton
        afrobeats: afrobeats|afrobeat|amapiano|afro > afrobeats|afrobeat|amapiano|afro pop|african
        k-pop: kpop|k pop|korean > k pop|kpop|korean
        j-pop: jpop|j pop|japanese|anime > j pop|jpop|japanese|anime
        bollywood: bollywood|hindi|indian|desi|filmi|bhangra|punjabi > bollywood|hindi|indian|filmi|desi|bhangra|punjabi|tamil|telugu|indian pop
        arabic: arabic|arab > arabic|arab|khaleeji
        disco: disco > disco|nu disco
        funk: funk|funky > funk
        indie: indie|alternative|indie rock > indie|alternative
        lo-fi: lofi|lo fi > lo fi|lofi
        ambient: ambient > ambient|new age
        gospel: gospel|worship|christian > gospel|worship|christian
        soundtrack: soundtrack|soundtracks|movie music|film music|movie songs|game music > soundtrack|score|musical|game|film
        christmas: christmas|xmas|holiday songs > christmas|holiday|xmas
        """;

    // Words that say nothing about the music, and common ones that must not be taken for a typing mistake
    const string Rest = "a an the and or of it its is am are was be been i im me my mine we us our you your u ur he she they this that these those there here with on off at as if please pls plz thanks thank thx hey hi hello yo ok okay okk yes yeah dj claude ai afterglow music playlist set mix vibe vibes "
        + "mood feel feeling feels type kind sort style stuff thing things one ones any every each both can could would should will shall may might must want wants wanted like likes love loved lets let just now right today day time moment while when where who how why what which also very sound sounds sounding "
        + "bring turn use using start us into onto out up down through again still always sometimes maybe perhaps good great nice cool best better bad worst beautiful favorite favourite perfect amazing awesome new next same other another different everything everyone everybody people friends friend family kids home house room "
        + "night morning evening afternoon day week weekend because cause cuz than such really gonna going goes gone come comes coming put playing plays played heard hearing listening think know see look say said tell way back got getting gets having has had did does done made making wish request genre genres artist albums album year years decade era "
        + "energy speed pace beat beats rhythm level tone key volume queue library list part parts whole half quarter middle min max number lil bro man dude guys sir hear heart hard part pass past last list lost cost must dust just gust sand send land band hand sold cold gold told hold hood food mood mode made fade face fact fall full fill feel fell sell tell well will wall walk work word world wood good soon sour soul song long along among fist fish first rush rest best test west nest "
        + "true false much such touch cheap sleep sheep deep keep seep since once dance chance change charge large later water matter master faster longer louder cooler older colder holder gentle title little middle capital weather today tomorrow yesterday france money phone computer laptop";

    readonly record struct Word(string Is, string Text, object? Name = null)
    {
        public bool Plain => Is.Length == 0;
    }

    // Short words and frequent mistakes that comparing letters does not settle
    static readonly Dictionary<string, string> Slips = ("mor=more sum=some sm=some smth=something somthing=something sumthing=something somethin=something musik=music musick=music muzik=music musics=music jaz=jazz rok=rock slw=slow fst=fast sng=song sngs=songs nxt=next pley=play ply=play paly=play "
        + "diffrent=different diferent=different befor=before aftr=after wit=with wat=what wats=whats dat=that dis=this da=the dont=dont dnt=dont doesnt=dont didnt=dont wont=dont artst=artist bcuz=because abt=about gud=good lil=little bout=about thn=then den=then").Split(' ').Select(p => p.Split('=')).ToDictionary(p => p[0], p => p[1]);

    static readonly Dictionary<string, string> Means = [];
    static readonly Dictionary<string, (string Name, string[] In)> GenreOf = [];
    static readonly HashSet<string> Known = [.. Rest.Split(' ', StringSplitOptions.RemoveEmptyEntries)];
    static readonly string[] Correct;
    static readonly int Longest;

    static readonly Dictionary<string, int> Numbers = new()
    {
        ["one"] = 1, ["two"] = 2, ["three"] = 3, ["four"] = 4, ["five"] = 5, ["six"] = 6, ["seven"] = 7, ["eight"] = 8, ["nine"] = 9, ["ten"] = 10, ["eleven"] = 11, ["twelve"] = 12, ["fifteen"] = 15, ["twenty"] = 20,
        ["thirty"] = 30, ["forty"] = 40, ["fourty"] = 40, ["fifty"] = 50, ["sixty"] = 60, ["ninety"] = 90, ["hundred"] = 100, ["couple"] = 2, ["few"] = 4,
    };
    static readonly Dictionary<string, int> Decades = new() { ["fifties"] = 1950, ["sixties"] = 1960, ["seventies"] = 1970, ["eighties"] = 1980, ["nineties"] = 1990, ["noughties"] = 2000, ["2000s"] = 2000, ["y2k"] = 2000 };

    static Request()
    {
        static IEnumerable<(string Left, string[] Right)> Lines(string t) => t.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(l => { int c = l.IndexOf(':'); return (l[..c], l[(c + 1)..].Split('|', StringSplitOptions.TrimEntries)); });
        foreach (var (left, right) in Lines(GenreWords))
        {
            string all = string.Join('|', right);
            var ask = all[..all.IndexOf('>')].Split('|', StringSplitOptions.TrimEntries); var file = all[(all.IndexOf('>') + 1)..].Split('|', StringSplitOptions.TrimEntries);
            foreach (string a in ask) { Means[a] = "genre"; GenreOf[a] = (left, file); }
        }
        // "house" and "disco" are kinds of music here; everything else that two lists share is decided by this one.
        foreach (var (left, right) in Lines(Phrases)) foreach (string p in right) Means[p] = left;
        Longest = Means.Keys.Max(k => k.Count(c => c == ' ') + 1);
        // Only words with a meaning of their own are what a typing mistake is corrected to.
        Correct = [.. Means.Where(m => m.Value is not ("no" or "then" or "but" or "in" or "to" or "make" or "too" or "for" or "help" or "from" or "by")).SelectMany(m => m.Key.Split(' ')).Where(w => w.Length >= 3 && !Known.Contains(w)).Concat(["playing", "without", "never", "energy", "music", "artist"]).Distinct()];
        foreach (string k in Means.Keys) foreach (string w in k.Split(' ')) Known.Add(w);
        foreach (string k in Numbers.Keys.Concat(Decades.Keys)) Known.Add(k);
    }

    // ---- reading ----

    [GeneratedRegex(@"(\d)\s*[-\u2013]\s*(?=\d)")] private static partial Regex Dash();
    [GeneratedRegex(@"\b((?:19|20)?\d0)\s*['\u2019]?s\b")] private static partial Regex Decade();
    [GeneratedRegex(@"(\d+)\s*(bpm|min|mins|minutes|hours?|hrs?|h|m|songs)\b")] private static partial Regex Glued();
    [GeneratedRegex(@"(?<!\b\p{L})[.](?=\s|$)|[,;:!?\n]+")] private static partial Regex Stop();
    [GeneratedRegex("[\"\u201C\u201D]([^\"\u201C\u201D]{1,80})[\"\u201C\u201D]")] private static partial Regex Quoted();

    static List<string> Split(string wish)
    {
        string s = wish.ToLowerInvariant();
        s = Dash().Replace(s, "$1 to ");
        s = Decade().Replace(s, "$1s");
        s = Glued().Replace(s, m => m.Groups[1].Value + " " + (m.Groups[2].Value switch { "m" => "min", "h" => "hour", var x => x }));
        s = s.Replace("r&b", " rnb ").Replace("d&b", " dnb ").Replace("half an hour", "30 minutes").Replace("half hour", "30 minutes").Replace("an hour and a half", "90 minutes").Replace("an hour", "1 hour").Replace("a couple of", "2").Replace("a couple", "2").Replace("a few", "4");
        s = Stop().Replace(s, " \u0001 ");
        return [.. s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).SelectMany(w => w == "\u0001" ? [","] : Names.Fold(w).Split(' ', StringSplitOptions.RemoveEmptyEntries))];
    }

    static string? Mend(string w, HashSet<string> names)
    {
        if (!names.Contains(w) && Slips.TryGetValue(w, out string? slip)) return slip == w ? null : slip;
        if (w.Length < 4 || Known.Contains(w) || names.Contains(w) || w.Any(char.IsDigit)) return null;
        int most = w.Length >= 7 ? 2 : 1, best = most + 1;
        string? got = null; bool two = false;
        foreach (string k in Correct)
        {
            // Short words have too many neighbours.
            if (k.Length < 4 && w.Length > 4 || Math.Abs(k.Length - w.Length) >= best + (got is null ? 0 : 1)) continue;
            int d = Names.Away(w, k, most);
            if (d > most) continue;
            // The first letter is seldom wrong.
            if (k[0] != w[0]) { if (d > 1 || w.Length < 6) continue; d++; }
            if (d < best) (best, got, two) = (d, k, false); else if (d == best && Meaning(k) != Meaning(got!)) two = true;
        }
        return best <= most && !two ? got : null;
        static string Meaning(string k) => Means.GetValueOrDefault(k, k);
    }

    /// <summary>Everything in the library that can be called by its name.</summary>
    sealed class Index
    {
        public readonly Dictionary<string, string> Artists = [];
        public readonly Dictionary<string, List<DjSong>> Titles = [];
        public readonly Dictionary<string, string> Genres = [];
        public readonly HashSet<string> Words = [];
        public Index(IEnumerable<DjSong> songs)
        {
            foreach (var s in songs)
            {
                foreach (string a in Names.Artists(s))
                {
                    string f = Names.Fold(a);
                    if (f.Length == 0) continue;
                    Artists.TryAdd(f, a);
                    if (f.StartsWith("the ") && f.Length > 7) Artists.TryAdd(f[4..], a);
                    foreach (string w in f.Split(' ')) Words.Add(w);
                }
                string t = Names.Title(s.Title);
                if (t.Length > 0) { if (!Titles.TryGetValue(t, out var l)) Titles[t] = l = []; l.Add(s); foreach (string w in t.Split(' ')) Words.Add(w); }
                foreach (string g in (s.Genre ?? "").Split([',', ';', '/', '|'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)) if (Names.Fold(g) is { Length: > 2 } f) { Genres.TryAdd(f, g); foreach (string w in f.Split(' ')) Words.Add(w); }
            }
        }
    }

    static bool Ordinary(string phrase) => Means.ContainsKey(phrase) || phrase.Split(' ').All(Known.Contains);

    static List<Word> Find(List<string> w, Index names)
    {
        // Names first, so that nothing in them is taken for a wish. A name made of ordinary words needs "by" or "called" before it, or to stand alone.
        var got = new List<Word>();
        for (int i = 0; i < w.Count; i++) if (!names.Words.Contains(w[i]) && Slips.TryGetValue(w[i], out string? right)) w[i] = right;
        bool Before(int i, params string[] any) => i > 0 && any.Contains(w[i - 1]);
        for (int i = 0; i < w.Count;)
        {
            int took = 0;
            for (int n = Math.Min(8, w.Count - i); n > 0 && took == 0; n--)
            {
                if (w.Skip(i).Take(n).Contains(",")) continue;
                string p = string.Join(' ', w.Skip(i).Take(n));
                bool ends = i + n == w.Count || w[i + n] is "," or "by" or "from" or "please" or "next" or "now" or "then" or "but" or "and" or "after";
                bool alone = ends && (i == 0 || w[i - 1] is "play" or "song" or "called" or "on" or "hear" or "with" or "track" or "to" or "add" or "queue" or "want" or "no" or "not" or "except" or ",");
                bool plain = Ordinary(p) || p.Length < 3;
                if (names.Artists.TryGetValue(p, out string? artist) && (!plain || Before(i, "by", "artist", "singer", "band") || Before(i, "from") && !Means.ContainsKey(p)))
                { got.Add(new("artist", p, artist)); took = n; }
                else if (names.Titles.TryGetValue(p, out var songs) && (plain ? alone && (!Means.ContainsKey(p) || Before(i, "play", "song", "called", "not", "no", "except")) : n > 1 || alone) && !(plain && n == 1 && Means.GetValueOrDefault(p) is "genre" or "party" or "chill" or "workout"))
                {
                    // "Hello by Adele"
                    int m = 0;
                    if (i + n < w.Count - 1 && w[i + n] is "by" or "from")
                        for (int k = Math.Min(6, w.Count - i - n - 1); k > 0 && m == 0; k--)
                            if (names.Artists.TryGetValue(string.Join(' ', w.Skip(i + n + 1).Take(k)), out string? who) && songs.Where(Ear.Artist(who).Fits).ToList() is { Count: > 0 } his) (m, songs) = (k + 1, his);
                    got.Add(new("title", p, songs[0]));
                    took = n + m;
                }
                else if (names.Genres.TryGetValue(p, out string? genre) && !Means.ContainsKey(p) && (!plain || n > 1)) { got.Add(new("genre", p, genre)); took = n; }
            }
            if (took > 0) { i += took; continue; }
            got.Add(new("", w[i++]));
        }

        // Names with a typing mistake, where one is expected
        for (int i = 0; i < got.Count; i++)
        {
            if (!got[i].Plain || got[i].Text == "," || Known.Contains(got[i].Text)) continue;
            bool by = i > 0 && got[i - 1].Text is "by" or "artist" or "from" or "band" or "singer", play = i > 0 && got[i - 1].Text is "play" or "more" or "some" or "no" or "only" or "hear" or "want" or "called" or "song" or "on" or "or" or "and" or "add" or "any";
            if (!by && !play) continue;
            for (int n = Math.Min(5, got.Count - i); n > 0; n--)
            {
                var part = got.Skip(i).Take(n).ToList();
                if (part.Any(x => !x.Plain || x.Text == ",")) continue;
                string p = string.Join(' ', part.Select(x => x.Text));
                int most = p.Length >= 9 ? 2 : p.Length >= 5 ? 1 : 0;
                if (most == 0 || !by && n == 1 && Mend(p, []) is not null) continue;
                var near = names.Artists.Keys.Select(k => (Key: k, Off: Names.Away(p, k, most), Song: false)).Concat(names.Titles.Keys.Where(_ => !by).Select(k => (Key: k, Off: Names.Away(p, k, most), Song: true))).Where(x => x.Off <= most && x.Key.Length >= 4).OrderBy(x => x.Off).ThenBy(x => x.Song).ToList();
                if (near.Count == 0) continue;
                got.RemoveRange(i, n);
                got.Insert(i, near[0].Song ? new("title", near[0].Key, names.Titles[near[0].Key][0]) : new("artist", near[0].Key, names.Artists[near[0].Key]));
                break;
            }
        }

        // Then everything that has a meaning, the longest first
        for (int i = 0; i < got.Count; i++) if (got[i].Plain && Mend(got[i].Text, names.Words) is { } right) got[i] = new("", right);
        var done = new List<Word>();
        for (int i = 0; i < got.Count;)
        {
            int took = 0;
            for (int n = Math.Min(Longest, got.Count - i); n > 0 && took == 0; n--)
            {
                bool all = true;
                for (int k = 0; k < n; k++) if (!got[i + k].Plain || got[i + k].Text == ",") { all = false; break; }
                if (!all) continue;
                string p = string.Join(' ', got.Skip(i).Take(n).Select(x => x.Text));
                if (Means.TryGetValue(p, out string? means)) { done.Add(new(means, p)); took = n; }
            }
            if (took == 0) { done.Add(got[i].Text == "," ? new(",", ",") : got[i]); took = 1; }
            i += took;
        }
        return done;
    }

    static double Round(double v) => Math.Round(v, 3);

    /// <param name="now">The song that plays.</param>
    /// <param name="heard">Ids of the songs that were played before.</param>
    public static Request Read(string wish, IReadOnlyList<DjSong> library, DjSong? now, IReadOnlyCollection<string>? heard = null)
    {
        var r = new Request();
        if (wish.Length > 500) wish = wish[..500];
        var names = new Index(library);
        var ear = new Ear(library);
        // Quotation marks hold a title.
        wish = Quoted().Replace(wish, m =>
        {
            if (!names.Titles.TryGetValue(Names.Title(m.Groups[1].Value), out var l)) return m.Groups[1].Value;
            r.Play.Add(l[0]);
            return " , ";
        });
        var w = Find(Split(wish), names);

        var stage = new Stage();
        r.Stages.Add(stage);
        Order alone = Order.None;
        bool no = false, less = false, only = false, more = false, too = false, forgets = false;
        double strong = 1, pushed = 0;
        void Clause() { no = less = only = more = too = false; strong = 1; }
        void Next() { Clause(); if (stage.Empty) return; r.Stages.Add(stage = new Stage()); }
        void Say(string s) { if (!r.Said.Contains(s)) r.Said.Add(s); }

        void Add(Taste t)
        {
            if (no) { r.Never.Add(t); Say("no " + t.Name); return; }
            if (less) { r.Less.Add(t); Say("fewer " + t.Name); return; }
            if (only) { r.Only.Add(t); Say("only " + t.Name); }
            else Say(t.Name);
            stage.Want.Add(t);
        }
        void Push(double by, string said)
        {
            by *= strong;
            if (no) { no = false; Say("no change there"); return; }
            stage.Push = Math.Clamp(stage.Push + by, -1, 1);
            pushed = by;
            Say(strong < 1 ? "a little " + said : strong > 1 ? "much " + said : said);
            strong = 1;
        }
        // "sad" as such, "less sad", "too sad", "not too sad"
        void Quality(Taste t, double? energy, Action other)
        {
            if (too && !no || less) { (too, less) = (false, false); other(); return; }
            too = false;
            Add(t);
            if (!no && energy is { } e) stage.Energy = e;
        }
        void Happier() { stage.Want.Add(ear.Happy); Say("happier"); }
        void Sadder() { stage.Want.Add(ear.Sad); Say("sadder"); }
        void Slower() { stage.Pace = no ? 0 : -1; Push(-0.12, "slower"); }
        void Faster() { stage.Pace = no ? 0 : 1; Push(0.12, "faster"); }
        void Feeling(Mood m, string said, double? energy = null)
        {
            if (no) { r.Never.Add(m is Mood.Party or Mood.Workout ? ear.Lively : ear.Calm); Say("no " + (m is Mood.Party or Mood.Workout ? ear.Lively : ear.Calm).Name); return; }
            (stage.Mood, stage.Energy) = (m, energy ?? stage.Energy);
            Say(said);
        }
        void Change(Action<DjSettings> how, string said) { r.Set.Add(how); Say(said); }
        void Mix(TransitionKind k) => Change(s => s.Transition = no ? s.Transition : k, k == TransitionKind.Auto ? "all kinds of transitions" : k.Name() + " transitions");

        double? Number(int i)
        {
            if (i < 0 || i >= w.Count) return null;
            if (double.TryParse(w[i].Text, NumberStyles.None, CultureInfo.InvariantCulture, out double v)) return v;
            if (!Numbers.TryGetValue(w[i].Text, out int n)) return null;
            // "one" is mostly a song.
            return n == 1 && !(i + 1 < w.Count && w[i + 1].Is is "minutes" or "hours" or "songs") ? null : n;
        }
        string At(int i) => i >= 0 && i < w.Count ? w[i].Is : "";
        void Lasts(double? seconds, int? songs)
        {
            (stage.Seconds, stage.Songs) = (seconds is { } s ? Math.Clamp(s, 60, 6 * 3600) : null, songs is { } n ? Math.Clamp(n, 1, 50) : null);
            Say(seconds is { } t ? t >= 7200 ? $"for {t / 3600:0.#} hours" : t == 3600 ? "for an hour" : $"for {t / 60:0} minutes" : songs == 1 ? "for the next song" : $"for {songs} songs");
        }
        // "in 10 minutes", "after 3 songs": as now until then
        void Waits(double? seconds, int? songs)
        {
            var wait = new Stage { Seconds = seconds, Songs = songs };
            r.Stages.Insert(r.Stages.Count - 1, wait);
            Say(seconds is { } t ? $"in {t / 60:0} minutes" : songs == 1 ? "after the next song" : $"after {songs} songs");
        }

        for (int i = 0; i < w.Count; i++)
        {
            string is_ = w[i].Is;

            // Numbers: a length, a speed or a year
            if (Number(i) is { } a)
            {
                string before = At(i - 1), unit = At(i + 1);
                double? b = unit is "to" or "and" || i + 1 < w.Count && w[i + 1].Text is "and" or "to" ? Number(i + 2) : null;
                if (unit is "minutes" or "hours")
                {
                    double t = a * (unit == "hours" ? 3600 : 60);
                    // "over 5 minutes" is about the songs, "over the next 5 minutes" is not.
                    if (before is "over" or "under") { Add(before == "over" ? Ear.Length(t, 10000) : Ear.Length(0, t)); }
                    else if (before == "in") Waits(t, null); else Lasts(t, null);
                    i++;
                }
                else if (unit == "songs" && a <= 100) { if (before == "in") Waits(null, (int)a); else Lasts(null, (int)a); i++; }
                else if (a is >= 1920 and <= 2100 && a == Math.Floor(a))
                {
                    int y = (int)a;
                    if (b is >= 1920 and <= 2100) { Add(Ear.Years(y, (int)b)); i += 2; }
                    else Add(before is "since" or "over" ? Ear.Years(y, 3000) : before == "in" && w[i - 1].Text.StartsWith("after") ? Ear.Years(y + 1, 3000) : before is "before" or "under" ? Ear.Years(0, y - 1) : Ear.Years(y, y));
                }
                else if (a is >= 40 and <= 230)
                {
                    if (b is >= 40 and <= 230) { Add(Ear.Speed(Math.Min(a, b.Value), Math.Max(a, b.Value))); i += 2; }
                    else if (before is "over" or "since") Add(Ear.Speed(a, 1000));
                    else if (before is "under" or "before") Add(Ear.Speed(0, a));
                    else if (unit == "bpm" || before is "bpm" or "around" or "to") Add(Ear.Speed(Math.Round(a * 0.95), Math.Round(a * 1.05)));
                    else r.Unknown.Add(w[i].Text);
                    if (At(i + 1) == "bpm") i++;
                }
                // "3 calm songs"
                else if (a <= 50 && Enumerable.Range(i + 1, 3).Any(k => At(k) == "songs" && Enumerable.Range(i + 1, k - i - 1).All(j => At(j) is not ("," or "then" or "but")))) { if (before == "in") Waits(null, (int)a); else Lasts(null, (int)a); }
                else if (!w[i].Text.StartsWith("couple") && w[i].Text is not "one") r.Unknown.Add(w[i].Text);
                continue;
            }
            if (Decades.TryGetValue(w[i].Text, out int d)) { Add(Ear.Years(d, d + 9)); continue; }
            if (w[i].Plain && w[i].Text is [.., '0', 's'] y2 && int.TryParse(y2[..^1], out int d2)) { d2 = d2 < 30 ? 2000 + d2 : d2 < 100 ? 1900 + d2 : d2; Add(Ear.Years(d2, d2 + 9)); continue; }

            switch (is_)
            {
                case ",": Clause(); break;
                case "but": Clause(); break;
                case "then": Next(); break;
                case "start": Clause(); break;
                // "no slower than" and others are phrases of their own.
                case "no": Clause(); no = true; break;
                case "less": (less, more) = (true, false); break;
                case "more": if (!no) less = false; more = true; if (At(i - 1) != "no" && !less) no = false; break;
                case "only": if (!no) only = true; break;
                case "too": too = w[i].Text is not ("so" or "that" or "as") || no; break;
                case "abit":
                    // "slow it down a little"
                    if (At(i - 1) is "calmer" or "livelier" or "slower" or "faster" && At(i + 1) is "" or "," or "but" or "then" && pushed != 0) { stage.Push -= pushed / 2; r.Said[^1] = "a little " + r.Said[^1]; pushed = 0; }
                    else strong = 0.5;
                    break;
                case "much": strong = 1.6; break;
                case "play" or "make": if (At(i - 1) is not ("no" or "but") && no && w[i].Text is "play" or "put on" or "add" or "give me" or "make" or "make it" or "keep") no = false; if (is_ == "play" && less) less = false; break;

                case "calmer": Push(-0.3, "calmer"); break;
                case "livelier": Push(0.3, "more energy"); break;
                // "build up, then slow down"
                case "slower" when w[i].Text.StartsWith("slow ") && r.Stages.Count > 1 && !no: stage.Ramp = EnergyPlan.CoolDown; Say("winding down"); break;
                case "slower": Slower(); break;
                case "faster": Faster(); break;
                case "boring": no = false; Push(0.3, "more energy"); break;
                case "happier": if (no) Add(ear.Happy); else Happier(); break;
                case "sadder": if (no) Add(ear.Sad); else Sadder(); break;
                case "calm": Quality(ear.Calm, 0.28, () => Push(0.3, "more energy")); break;
                case "lively": Quality(ear.Lively, 0.75, () => Push(-0.3, "calmer")); break;
                case "slow": Quality(ear.Slow, null, Faster); break;
                case "fast": Quality(ear.Fast, null, Slower); break;
                case "sad": Quality(ear.Sad, null, Happier); break;
                case "happy": Quality(ear.Happy, null, Sadder); break;
                case "wordless": Add(Ear.Wordless); break;
                case "sung": Add(no ? Ear.Sung : Ear.Sung); break;
                case "chill": if (less || too && !no) { (less, too) = (false, false); Push(0.3, "more energy"); } else Feeling(Mood.Chill, "chill"); break;
                case "party": if (less || too && !no) { (less, too) = (false, false); Push(-0.3, "calmer"); } else Feeling(Mood.Party, "party songs"); break;
                case "workout": Feeling(Mood.Workout, "songs for a workout"); break;
                case "focus": Feeling(Mood.Focus, "songs to focus"); break;
                case "latenight": Feeling(Mood.LateNight, "songs for late at night"); break;
                case "sleep": Feeling(Mood.LateNight, "very calm songs to fall asleep", 0.12); break;
                case "drive": Feeling(Mood.Surprise, "songs for a drive", 0.62); break;

                case "buildup": if (!no) { stage.Ramp = EnergyPlan.BuildUp; Say("building up"); } break;
                case "winddown": if (!no) { stage.Ramp = EnergyPlan.CoolDown; Say("winding down"); } break;
                case "bigfinish": (stage.Ramp, stage.RampTo) = (EnergyPlan.BuildUp, 0.95); Say("up to a big finish"); break;
                case "wave": r.Plan = EnergyPlan.Wave; Say("energy that goes up and down"); break;
                case "steady": r.Plan = EnergyPlan.Steady; Say("the same energy as now"); break;

                case "genre": var (g, words) = w[i].Name is string own ? (own, [w[i].Text]) : GenreOf[w[i].Text]; Add(Ear.Genre(g, words)); break;
                case "artist": Add(Ear.Artist((string)w[i].Name!)); break;
                case "title":
                    var song = (DjSong)w[i].Name!;
                    if (no) { r.Never.Add(Ear.Song(song)); Say($"not \u201C{song.Title}\u201D"); }
                    else if (more && At(i - 1) == "more" || At(i - 1) == "similar") Add(Ear.Like(song));
                    else r.Play.Add(song);
                    break;
                case "thisartist" or "thisalbum" or "thisgenre" or "similar":
                    if (is_ == "similar" && At(i + 1) is "title" or "artist")
                    {
                        i++;
                        string by = w[i].Name as string ?? "";
                        // An artist's songs stand for the artist.
                        if ((w[i].Name as DjSong ?? library.FirstOrDefault(s => s.Facts is not null && Ear.Artist(by).Fits(s))) is { } sample) Add(Ear.Like(sample) with { Name = "songs like " + (by.Length > 0 ? by : $"\u201C{sample.Title}\u201D") });
                        break;
                    }
                    if (is_ == "similar" && w[i].Text is [.., ' ', 'l', 'i', 'k', 'e'] or [.., ' ', 't', 'o']) break;
                    if (now is null) { r.NeedsSong = true; break; }
                    if (is_ == "thisartist" && now.Artist.Length > 0) Add(Ear.Artist(Names.Artists(now).Last() is var last && Names.Artists(now).Count() == 1 ? last : Names.Artists(now).ElementAt(1)));
                    else if (is_ == "thisalbum" && now.Album.Length > 0) Add(Ear.Album(now));
                    else if (is_ == "thisgenre" && now.Genre is { Length: > 0 } ng) Add(Ear.Genre(ng, Names.Fold(ng)));
                    else Add(Ear.Like(now));
                    break;
                case "unheard": var ids = heard?.ToHashSet() ?? []; no = false; Add(new("heard", "songs you have not heard here yet", "not heard yet", s => !ids.Contains(s.Id))); break;
                case "old": if (now is not null && w[i].Text == "older" && now.Year > 0) Add(Ear.Years(0, now.Year - 1)); else Add(Ear.Years(0, 1999)); break;
                case "newest": if (At(i + 1) != "songs" && w[i].Text is "current" or "fresh") break; Add(Ear.Years(DateTime.Now.Year - 3, 3000)); break;
                case "short": Add(Ear.Length(0, 180)); break;
                case "long": if (At(i + 1) == "songs" || At(i - 1) is "no" or "only") Add(Ear.Length(300, 10000)); break;

                case "skip":
                    // "skip sad songs" means something else than "skip".
                    if (w[i].Text == "skip" && i + 1 < w.Count) { Clause(); no = true; }
                    if (alone == Order.None) alone = Order.Skip;
                    break;
                case "other": alone = Order.Other; break;
                case "mixnow": alone = Order.MixNow; break;
                case "pause": alone = Order.Pause; break;
                case "resume": alone = Order.Play; break;
                case "previous": alone = Order.Previous; break;
                case "undo": alone = Order.Undo; break;
                case "clear": alone = Order.Clear; break;
                case "whatnext": alone = Order.WhatNext; break;
                case "whatnow": alone = Order.WhatNow; break;
                case "help": alone = Order.Help; break;
                // "anything but rap" is a phrase of its own; "forget" goes with whatever follows.
                case "forget": if (w[i].Text != "anything" || !no && At(i + 1) is "" or ",") forgets = true; break;

                case "surprise": Change(s => (s.Mood, s.Adventure) = (Mood.Surprise, 0.85), "more surprises"); break;
                case "safe": Change(s => s.Adventure = 0.1, "no big surprises"); break;
                case "endless": Change(s => s.Mode = PickMode.Endless, "music without an end"); break;
                case "myorder": Change(s => s.Mode = PickMode.Keep, "your own order"); break;
                case "smartorder": Change(s => { if (s.Mode == PickMode.Keep) s.Mode = PickMode.Smart; }, "the best order"); break;
                case "highlights": Change(s => s.Highlights = true, "only the best part of each song"); only = false; break;
                case "fullsongs": Change(s => s.Highlights = false, "whole songs"); break;
                case "voiceon": { bool on = !no; Change(s => s.Voice = on, on ? "a voice says the next title" : "no voice"); no = false; break; }
                case "voiceoff": Change(s => s.Voice = false, "no voice"); break;
                case "longmix": Change(s => s.Beats = Math.Min(32, s.Beats * 2), "longer transitions"); break;
                case "shortmix": Change(s => s.Beats = Math.Max(4, s.Beats / 2), "shorter transitions"); break;
                case "smoothfade": Mix(TransitionKind.SmoothFade); break;
                case "beatmatch": Mix(TransitionKind.BeatMatch); break;
                case "bassswap": Mix(TransitionKind.BassSwap); break;
                case "filtersweep": Mix(TransitionKind.FilterSweep); break;
                case "echoout": Mix(TransitionKind.EchoOut); break;
                case "loopbuild": Mix(TransitionKind.LoopAndBuild); break;
                case "quickcut": Mix(TransitionKind.QuickCut); break;
                case "automix": if (w[i].Text != "transitions") Mix(TransitionKind.Auto); break;
                case "volup": Change(s => s.Volume = Math.Min(1, s.Volume + 0.15), "louder"); break;
                case "voldown": Change(s => s.Volume = Math.Max(0.1, s.Volume - 0.15), "quieter"); break;

                case "":
                    if (Known.Contains(w[i].Text) || names.Words.Contains(w[i].Text) && At(i - 1) is not ("by" or "play")) break;
                    // Unknown words behind "by" or "play" are a name.
                    int end = i;
                    while (end + 1 < w.Count && w[end + 1].Plain && Number(end + 1) is null && w[end + 1].Text is not ("and" or "or" or "please")) end++;
                    while (end > i && Known.Contains(w[end].Text)) end--;
                    string run = string.Join(' ', w.Skip(i).Take(end - i + 1).Select(x => x.Text));
                    if (At(i - 1) is "by" or "called" or "play" or "from" or "similar" or "more" or "only") r.Missing.Add(run); else r.Unknown.Add(run);
                    i = end;
                    break;
            }
        }

        r.Stages.RemoveAll(s => s.Empty);
        // A length alone, such as "for the next song", asks for nothing.
        if (r.Stages.Count > 0 && !r.Stages.Any(s => s.Asks)) r.Stages.Clear();
        r.Forget = forgets;
        if (forgets && r.Stages.Count == 0 && r.Never.Count == 0 && r.Only.Count == 0) Say("back to the DJ\u2019s own choice");
        bool nothing = r.Stages.Count == 0 && r.Never.Count == 0 && r.Less.Count == 0 && r.Play.Count == 0 && r.Set.Count == 0 && r.Plan is null && !forgets && r.Missing.Count == 0;
        if (nothing) r.Do = alone;
        // "play", and nothing else
        if (nothing && r.Do == Order.None && r.Unknown.Count == 0 && w.Count(x => x.Is != ",") == 1 && w.Any(x => x.Text == "play")) r.Do = Order.Play;
        // One part without a length: the whole set follows it.
        if (r.Stages is [{ Ramp: { } ramp, RampTo: null, Seconds: null, Songs: null } one])
        {
            r.Plan = ramp;
            one.Ramp = null;
            if (!one.Asks) r.Stages.Clear();
        }
        return r;
    }
}
