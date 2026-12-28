using System.Diagnostics;
using System.IO;
using System.Text;
using Afterglow.Dj;
using Afterglow.Services;

/// <summary>Requests in words, understood without the internet.</summary>
static partial class DjChecks
{
    static string Told(Request r)
    {
        var p = new List<string>();
        static string N(double v) => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        string All(IEnumerable<Taste> t) => string.Join("+", t.Select(x => x.Short));
        if (r.Forget) p.Add("forget");
        if (r.Do != Order.None) p.Add("do " + r.Do);
        if (r.Play.Count > 0) p.Add("play " + string.Join("+", r.Play.Select(s => s.Title)));
        foreach (var s in r.Stages)
        {
            var q = new List<string>();
            if (s.Mood is { } m) q.Add(m.ToString());
            if (s.Energy is { } e) q.Add("e" + N(e));
            if (s.Push != 0) q.Add((s.Push > 0 ? "+" : "") + N(s.Push));
            if (s.Pace != 0) q.Add(s.Pace > 0 ? "quick" : "slow");
            if (s.Ramp is { } a) q.Add(a + (s.RampTo is { } t ? N(t) : ""));
            if (s.Want.Count > 0) q.Add(All(s.Want));
            if (s.Seconds is { } x) q.Add(N(x / 60) + "min");
            if (s.Songs is { } n) q.Add(n + "x");
            p.Add("[" + string.Join(" ", q) + "]");
        }
        if (r.Only.Count > 0) p.Add("only " + All(r.Only));
        if (r.Never.Count > 0) p.Add("no " + All(r.Never));
        if (r.Less.Count > 0) p.Add("less " + All(r.Less));
        if (r.Plan is { } plan) p.Add(plan.ToString());
        if (r.Set.Count > 0) { var s = new DjSettings(); foreach (var c in r.Set) c(s); var d = new DjSettings(); p.Add("set " + string.Join(",", new[] { s.Mode != d.Mode ? s.Mode.ToString() : "", s.Adventure != d.Adventure ? "adv" + N(s.Adventure) : "", s.Beats != d.Beats ? "beats" + s.Beats : "", s.Transition != d.Transition ? s.Transition.ToString() : "", s.Highlights ? "best" : "", s.Voice ? "voice" : "", s.Volume != d.Volume ? "vol" + N(s.Volume) : "" }.Where(z => z != ""))); }
        if (r.Missing.Count > 0) p.Add("missing " + string.Join("+", r.Missing));
        if (r.Unknown.Count > 0) p.Add("? " + string.Join("+", r.Unknown));
        if (r.NeedsSong) p.Add("needs song");
        return string.Join(" ", p);
    }

    /// <summary>A library with names that are easy to confuse with wishes. The names of songs and artists are made up.</summary>
    static List<DjSong> Shelf()
    {
        var r = new Random(5);
        string[] artists = ["Tin Harbour", "Señor Ámbar", "The Copper Owls", "J. Marlow", "Party Animals", "Slow", "Nila & Ravi", "MC Quartz", "Los Faroles", "Vera Lund", "Iron Orchard", "Quiet Kid"];
        string[] genres = ["Alternative Rock", "Latin Pop", "Rock", "Jazz", "Dance", "Pop", "Bollywood", "Hip-Hop/Rap", "Reggaeton", "Classical", "Heavy Metal", ""];
        var all = new List<DjSong>();
        for (int i = 0; i < 180; i++)
        {
            int a = i % 12;
            double e = a switch { 3 or 9 => 0.1 + 0.3 * r.NextDouble(), 10 or 4 => 0.7 + 0.28 * r.NextDouble(), _ => r.NextDouble() };
            var s = Paper(i switch { 0 => "Sad Party", 1 => "Glass Mountain (feat. Vera Lund)", 2 => "Hello", 3 => "Paper Boats - Remastered 2011", 4 => "Faster", 5 => "Rain", _ => $"Tune {i}" }, artists[a], i % 17 == 16 ? 0 : 70 + 100 * (0.6 * e + 0.4 * r.NextDouble()), r.Next(12), r.Next(2) == 0, e, i % 9 == 0 ? 0.01 : 0.6);
            s.Genre = genres[a]; s.Year = i % 10 == 9 ? 0 : 1965 + i * 7 % 61; s.Album = "Album " + a;
            s.Facts!.Duration = s.Facts.End = 150 + 150 * r.NextDouble();
            all.Add(s);
        }
        return all;
    }

    public static async Task AskAsync(Action<string, bool, string> check)
    {
        var lib = Shelf();
        var now = lib[20];
        int good = 0; var wrong = new List<string>();
        void Ask(string wish, string expected, bool playing = true)
        {
            string got = Told(Request.Read(wish, lib, playing ? now : null, ["Tune 7"]));
            if (got == expected) good++; else wrong.Add($"{wish}\n        got:      {got}\n        expected: {expected}");
        }
        foreach (string line in Sentences.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int cut = line.IndexOf("=>", StringComparison.Ordinal);
            Ask(line[..cut].Trim(), line[(cut + 2)..].Trim());
        }
        Ask("more by this artist", "needs song", false);
        check("sentences mean what they say", wrong.Count == 0, $"{good} right, {wrong.Count} wrong\n      " + string.Join("\n      ", wrong));

        // Which songs come
        var some = lib.Skip(40).Take(12).ToList();
        Wishes.Plan Get(string wish, Rules? old = null, IReadOnlyList<DjSong>? queue = null, double left = 100) => Wishes.Choose(Request.Read(wish, lib, now), now, left, queue ?? some, lib, [], new PickWish(), old ?? Rules.None);
        double E(DjSong s) => s.Facts!.Energy;
        double Minutes(Wishes.Plan p) => p.Songs.Sum(s => s.Song.Facts!.Duration - 10) / 60;
        string List(Wishes.Plan p) => string.Join(", ", p.Songs.Select(s => $"{E(s.Song):0.00}/{s.Song.Facts!.Bpm:0}")) + " " + string.Join(" ", p.Notes);
        now.Facts!.Energy = 0.5; now.Facts.Bpm = 110;
        var calm = Get("make it calmer"); var more = Get("more energy");
        check("calmer is calmer, more energy is more", calm.Songs.Count == 5 && calm.Songs.All(s => E(s.Song) < 0.45) && more.Songs.All(s => E(s.Song) > 0.55), $"{List(calm)}  |  {List(more)}");
        var least = lib.MinBy(E)!;
        var bottom = Wishes.Choose(Request.Read("calmer", lib, least), least, 100, [], lib, [], new PickWish(), Rules.None);
        check("when nothing is calmer, it says so", bottom.Notes.Any(n => n.Contains("calmest")) && calm.Notes.Count == 0 && more.Notes.Count == 0, string.Join(" ", bottom.Notes));
        var again = Get("calmer", calm.Rules);
        check("asked twice, it goes further", again.Songs.Average(s => E(s.Song)) < calm.Songs.Average(s => E(s.Song)) - 0.08 && again.Rules.Energy < calm.Rules.Energy, List(again));
        var build = Get("build up for 20 minutes, then slow down");
        int top = build.Songs.FindIndex(s => E(s.Song) == build.Songs.Max(x => E(x.Song)));
        check("a build-up rises for as long as was said, then it falls", top >= 3 && Minutes(new(build.Songs.Take(top + 1).ToList(), Rules.None, null, [])) is > 12 and < 24 && E(build.Songs[0].Song) < E(build.Songs[top].Song) - 0.2 && E(build.Songs[^1].Song) < E(build.Songs[top].Song) - 0.3, List(build));
        var hour = Get("an hour of rock");
        check("an hour is an hour, and rock is rock", Minutes(hour) is > 55 and < 68 && hour.Songs.All(s => s.Song.Genre!.Contains("Rock")) && hour.Songs.Select(s => s.Song.Id).Distinct().Count() == hour.Songs.Count, $"{Minutes(hour):0} minutes, {hour.Songs.Count} songs");
        var nines = Get("only 90s, no jazz");
        check("only the nineties, without jazz, and it stays so", nines.Songs.Count > 3 && nines.Songs.All(s => s.Song.Year is >= 1990 and < 2000 && s.Song.Genre != "Jazz") && nines.Rules.Only.Count == 1 && nines.Rules.Never.Count == 1
            && Picker.More(now, lib, [], [], new PickWish(PickMode.Endless, Rules: nines.Rules), 6).All(nines.Rules.Allows), nines.Rules.Text);
        var jazz = Get("play some jazz", nines.Rules);
        check("asking for jazz later ends \u201Cno jazz\u201D", jazz.Rules.Never.Count == 0 && jazz.Songs.Count > 0 && jazz.Songs.All(s => s.Song.Genre == "Jazz"), $"{jazz.Rules.Text} | {jazz.Songs.Count} | {string.Join(" ", jazz.Notes)}");
        var quick = Get("faster"); var slow = Get("slower");
        check("faster is faster, slower is slower", quick.Songs.Average(s => s.Song.Facts!.Bpm) > 116 && slow.Songs.Average(s => s.Song.Facts!.Bpm) < 106 && quick.Songs.All(s => s.Song.Facts!.Bpm >= 108), $"{List(quick)} | {List(slow)}");
        var his = Get("play vera lund");
        check("an artist comes several times in a row, and does not stay for ever", his.Songs.Count == 8 && his.Songs.All(s => s.Song.Artist == "Vera Lund") && his.Rules.Text == "", his.Rules.Text);
        var none = Get("play some k-pop"); var both = Get("sad reggae and make it calmer");
        check("what is not there is said, and the rest is done", none.Songs.Count == 0 && none.Notes.Count == 1 && none.Rules.Only.Count == 0 && both.Songs.Count > 0 && both.Notes.Any(n => n.Contains("reggae")), $"{string.Join(" ", none.Notes)} | {string.Join(" ", both.Notes)}");
        var wait = Get("in 10 minutes make it calmer");
        check("in 10 minutes means later", wait.Songs.Count >= 6 && Math.Abs(E(wait.Songs[0].Song) - 0.5) < 0.12 && E(wait.Songs[^1].Song) < 0.42, List(wait));
        var big = Enumerable.Range(0, 28).SelectMany(k => lib.Select(s => new DjSong { Id = s.Id + k, Title = s.Title + k, Artist = s.Artist + k % 9, Genre = s.Genre, Year = s.Year, Path = s.Path, Facts = s.Facts })).ToList();
        var clock = Stopwatch.StartNew();
        Wishes.Choose(Request.Read("build up for 2 hours with rock, then slow down, no sad songs", big, now), now, 0, some, big, [], new PickWish(), Rules.None);
        check("5000 songs are quick", clock.Elapsed.TotalSeconds < 1.5, $"{clock.ElapsedMilliseconds} ms");
        var odd = new Random(3); string letters = "abc def, \u0001\"'&9 0-.;\u0915\u093F\uD83D\uDE00 no then for 20 minutes only by play";
        for (int i = 0; i < 1500; i++) { string text = string.Concat(Enumerable.Range(0, odd.Next(60)).Select(_ => letters[odd.Next(letters.Length)])); var q = Request.Read(text, i % 2 == 0 ? some : [], i % 3 == 0 ? now : null); Wishes.Choose(q, i % 3 == 0 ? now : null, 10, [], some, [], new PickWish(), Rules.None); }
        check("nonsense does no harm", true, "1500 texts");

        // With the real player and real files
        using var rig = new Rig("ask");
        Parallel.ForEach(MadeSong.Mixed.Take(9), new ParallelOptions { MaxDegreeOfParallelism = 4 }, s => rig.File(s.Title, s.Artist, s.Make()));
        await rig.Scan();
        int saved = 0;
        string Do(string wish) => Wishes.Do(wish, rig.Dj, rig.Library, rig.Settings, () => saved++);
        var songs = rig.Library.Songs.ToList();
        rig.Dj.Add(songs.Take(5));
        rig.Dj.Play();
        await rig.Play(3);
        var before = rig.Dj.Queue.Select(q => q.Song.Id).ToList();
        var other = songs.First(s => s.Id != rig.Dj.Current!.Song.Id && !before.Contains(s.Id));
        string a1 = Do($"play {other.Title}");
        check("a song by name comes next, from the library too", rig.Dj.Queue[0].Song == other && a1.Contains(other.Title), a1);
        string a2 = Do("undo");
        check("undo brings the queue back", rig.Dj.Queue.Select(q => q.Song.Id).SequenceEqual(before), a2);
        string who = rig.Dj.Queue[0].Song.Artist, a3 = Do($"no {who}");
        check("no songs by somebody: they leave the queue, and the screen says so", rig.Dj.Queue.All(q => q.Song.Artist != who) && rig.Dj.Rules.Text.Contains(who) && a3.Contains("left the queue"), $"{a3} | {rig.Dj.Rules.Text}");
        string a4 = Do("never stop");
        check("music without an end keeps to it", rig.Settings.Mode == PickMode.Endless && rig.Dj.Queue.Count >= 4 && rig.Dj.Queue.All(q => q.Song.Artist != who) && saved > 0, $"{a4} {rig.Dj.Queue.Count}");
        rig.Dj.Forget();
        check("Forget ends it", rig.Dj.Rules.Text == "", "");
        string a5 = Do("make it calmer"); var asked = rig.Dj.Queue.Where(q => q.Asked).Select(q => q.Song.Id).ToList();
        rig.Dj.MoreEnergy();
        check("the buttons still work after a request", asked.Count > 0 && rig.Dj.Queue.All(q => !q.Asked && !q.Locked), a5);
        string a6 = Do("what is the capital of France"), a7 = Do("play adele"), a8 = Do("workout music, longer transitions");
        check("it says so when it does not understand", a6.StartsWith("I did not understand") && a7.Contains("adele") && rig.Settings is { Mood: Mood.Workout, Beats: 32 }, $"{a6} | {a7} | {a8}");
        rig.Songs.Clear();
        string a9 = Do("skip");
        await rig.Play(8);
        check("the music goes on all the while", rig.Dj.Playing && rig.Songs.Count >= 1 && rig.Out.Peak <= 1 && rig.Out.Silence < 0.3, $"{a9} longest silence {rig.Out.Silence:0.00} s");
    }

    const string Sentences = """
        Make it calmer => [-0.3]
        make it a bit calmer => [-0.15]
        much calmer please => [-0.48]
        more energy! => [+0.3]
        less energy => [-0.3]
        can you make the next songs calmer => [-0.3]
        too slow => [+0.12 quick]
        this is too loud => set vol0.7
        faster => [+0.12 quick]
        slow it down a little => [-0.06 slow]
        play some happy songs => [happy]
        happy songs please => [happy]
        no sad songs => no sad
        dont play sad songs => no sad
        Don’t play any sad or slow songs => no sad+slow
        faster, but no sad songs => [+0.12 quick] no sad
        make it calmer but keep the same artist => [-0.3 Los Faroles]
        not too fast => no fast
        nothing slow => no slow
        less sad => [happy]
        less rap => less hip hop
        party songs => [Party]
        time to PARTY => [Party]
        music for the gym => [Workout]
        i am studying => [Focus]
        something for a late night drive => [Surprise e0.62]
        help me sleep => [LateNight e0.12]
        relaxing dinner music => [Chill]
        build up for 20 minutes, then slow down => [BuildUp 20min] [CoolDown]
        build up for 20 minutes then cool down => [BuildUp 20min] [CoolDown]
        build up to a big finish => [BuildUp0.95]
        build it up slowly => BuildUp
        cool down => CoolDown
        first calm for half an hour, then party => [e0.28 calm 30min] [Party]
        start slow and end fast => [slow] [fast]
        an hour of rock => [rock 60min]
        a 30 minute workout => [Workout 30min]
        3 calm songs then something wild => [e0.28 calm 3x] [e0.75 lively]
        in 10 minutes make it calmer => [10min] [-0.3]
        after 2 songs play some jazz => [2x] [jazz]
        only 90s => [90s] only 90s
        only songs from the 90's => [90s] only 90s
        80s rock => [80s+rock]
        nineties music => [90s]
        songs from 2010 to 2015 => [2010 to 2015]
        songs before 2000 => [before 2000]
        songs after 2010 => [since 2011]
        music since 2015 => [since 2015]
        oldies => [before 2000]
        faster than 120 bpm => [120 BPM and more]
        over 120 bpm => [120 BPM and more]
        between 100 and 120 bpm => [100 to 120 BPM]
        100-120 bpm => [100 to 120 BPM]
        around 128bpm => [122 to 134 BPM]
        nothing slower than 100 bpm => no 100 BPM and less
        not slower than 100 bpm => [100 BPM and more]
        no songs under 90 bpm => no 90 BPM and less
        songs under 3 minutes => [shorter than 3 minutes]
        no songs longer than 5 minutes => no longer than 5 minutes
        play tin harbour => [Tin Harbour]
        play Tin Harbor => [Tin Harbour]
        more songs by senor ambar => [Señor Ámbar]
        only copper owls => [The Copper Owls] only The Copper Owls
        no J. Marlow => no J. Marlow
        music by slow => [Slow]
        no party animals => no Party Animals
        play Ravi => [Ravi]
        play Glass Mountain => play Glass Mountain (feat. Vera Lund)
        play paper boats next => play Paper Boats - Remastered 2011
        play hello => play Hello
        play hello by the copper owls => play Hello
        play "Faster" => play Faster
        play rain and then make it calmer => play Rain [-0.3]
        play sad party => play Sad Party
        not hello => no Hello
        play adele => missing adele
        songs by taylor swift => missing taylor swift
        no rap or metal, more rock => [rock] no hip hop+metal
        hip-hop and r&b => [hip hop+r&b]
        more latin music => [latin]
        hindi songs => [bollywood]
        some lofi beats => [lo-fi]
        anything but rap => no hip hop
        only instrumental => [no singing] only no singing
        no vocals => [no singing]
        songs without lyrics => [no singing]
        more like this => [similar]
        more songs by this artist => [Los Faroles]
        same vibe => [similar]
        no more of this artist => no Los Faroles
        songs i havent heard => [not heard yet]
        skip => do Skip
        skip this song => do Skip
        next song => do Skip
        i dont like this song => do Skip
        skip sad songs => no sad
        something else => do Other
        mix now => do MixNow
        pause => do Pause
        stop the music => do Pause
        play => do Play
        undo => do Undo
        clear the queue => do Clear
        whats next? => do WhatNext
        what song is this => do WhatNow
        what can i say? => do Help
        surprise me => set adv0.85
        never stop => set Endless
        keep my order => set Keep
        longer transitions => set beats32
        use echo out => set EchoOut
        smooth transitions please => set SmoothFade
        only the best parts => set best
        say the titles => set voice
        turn it up => set vol1
        forget that => forget
        play whatever you want => forget
        reset and make it calmer => forget [-0.3]
        make it clamer => [-0.3]
        make it calmmer plz => [-0.3]
        hapy songs => [happy]
        no sadd songs => no sad
        dont play slwo songs => no slow
        mor enrgy => [+0.3]
        somthing relaxng => [Chill]
        paly some jaz => [jazz]
        can u play sum rock musik => [rock]
        party musci for 1 hour => [Party 60min]
        instrumentel musik => [no singing]
        buld up for 10 minuts than slow down => [BuildUp 10min] [CoolDown]
        what is the capital of France =>
        asdfgh => ? asdfgh
        hello there =>
        order me a pizza => ? pizza
        I want something slower and sadder => [-0.12 slow sad]
        could you turn the energy up a bit => [+0.15]
        play songs from the 2000s that are happy => [2000s+happy]
        give me 5 rock songs => [rock 5x]
        play 2 hours of house => [house 120min]
        i'm sick of rap => no hip hop
        i hate metal => no metal
        chill vibes only => [Chill]
        only happy music from now on => [happy] only happy
        warm up first, then go crazy, then wind down => [BuildUp] [e0.75 lively] [CoolDown]
        start with jazz, end with rock => [jazz] [rock]
        keep it like this => Steady
        everything except classical => no classical
        its a rainy day => [Chill]
        we are having a birthday party => [Party]
        no more slow songs please, i want to dance => [Party] no slow
        dance music without rap => [electronic] no hip hop
        less party more chill => [-0.6]
        play something by Vera Lund or Nila & Ravi => [Vera Lund+Nila & Ravi]
        i want to hear los faroles => [Los Faroles]
        play some j marlow then the copper owls => [J. Marlow] [The Copper Owls]
        play mc quarts => [MC Quartz]
        don't play anything by iron orchard => no Iron Orchard
        songs like Glass Mountain => [similar]
        at least 130 bpm => [130 BPM and more]
        something between 90 and 100 => [90 to 100 BPM]
        not faster than 110 bpm => [110 BPM and less]
        old school hip hop => [before 2000+hip hop]
        mix it up => set adv0.85
        shorter mixes and more energy => [+0.3] set beats8
        Slow songs for 15 minutes, then fast songs for 15 minutes. => [slow 15min] [fast 15min]
        gradually get faster => [+0.06 quick]
        this is boring => [+0.3]
        it's too fast => [-0.12 slow]
        not so loud => no lively
        make it louder => set vol1
        quieter please => set vol0.7
        i want to focus for 45 min => [Focus 45min]
        romantic evening => [e0.28 calm]
        something upbeat to wake me up => [e0.75 +0.3 lively]
        go back => do Previous
        can you skip this one please => do Skip
        put on some bollywood => [bollywood]
        more reggaeton less rock => [reggaeton] less rock
        no singing => [no singing]
        play the song hello => play Hello
        who sings this => do WhatNow
        play some music => do Play
        christmas songs => [christmas]
        summer hits => [happy]
        play the newest songs => [since 2023]
        songs shorter than 3 minutes => [shorter than 3 minutes]
        after this song play Rain => play Rain
        songs like vera lund => [similar]
        something like this but faster => [+0.12 quick similar]
        i'm bored => [+0.3]
        anything => forget
        only 120 bpm => [114 to 126 BPM] only 114 to 126 BPM
        """;
}
