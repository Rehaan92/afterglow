using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Afterglow.Core;
using Afterglow.Dj;
using Afterglow.Services;
using Afterglow.Views;
using Track = Afterglow.Core.Track;

/// <summary>The DJ for Spotify that works with links and media controls only, against a pretend Spotify. Silent, off screen, nothing goes to the internet.</summary>
static class DeckChecks
{
    /// <summary>Behaves like the real one did in the live test: a link only starts when the music is paused, and nothing happens at once.</summary>
    sealed class Player : MediaSource
    {
        public readonly Dictionary<string, (string Title, string Artist, double Length)> Known = [];
        public readonly List<string> Queue = [], Log = [], Broken = [];
        public bool Jumps = true, Deaf, NoSpotify, Late; public int Slow = 40; public double Lied;
        int _run;
        public override Volume Volume { get; } = new DemoVolume();
        public override Task StartAsync() => Task.CompletedTask;
        public override void PlayPause() { Log.Add(IsPlaying ? "pause" : "play"); SetPlaying(!IsPlaying); }
        public override async Task<bool> PauseAsync(string app) { await Task.Delay(15); if (IsPlaying) { Log.Add("pause"); SetPlaying(false); } return true; }
        public override async Task<bool> PlayAsync(string app) { await Task.Delay(15); if (Track is null) return false; if (!IsPlaying) { Log.Add("play"); SetPlaying(true); } return true; }
        public override void Previous() => Log.Add("previous");
        public override async void Next() { Log.Add("next"); await Task.Delay(Slow); if (Queue.Count == 0) return; string id = Queue[0]; Queue.RemoveAt(0); Song(id); }
        protected override void SeekTo(double s) { Log.Add($"jump {s:0.0}"); if (Lied > 0) { Clock.Reset(Lied); Lied = 0; } else Clock.Reset(s); }
        public void Song(string id) { var (t, a, l) = Known[id]; Foreign(t, a, l); }
        public void Foreign(string title, string artist, double length = 180, string app = "Spotify.exe") { Clock.Reset(0); SetCanSeek(Jumps); SetTrack(new Track(title, artist, "", app)); SetDuration(length); SetArt(Arts[title.Sum(c => c) % Arts.Length]); SetPlaying(true); }
        public void Gone() { SetPlaying(false); SetTrack(null); }
        public void To(double s) => Clock.Reset(s);
        public bool Open(string link)
        {
            Log.Add("open " + link);
            if (NoSpotify) return false;
            if (link == "spotify:") return true;
            string id = link["spotify:track:".Length..];
            int run = ++_run;
            async void Go() { await Task.Delay(Slow); if (run != _run || IsPlaying || Deaf || Broken.Contains(id)) return; if (Late && Track is not null) { SetPlaying(true); await Task.Delay(60); } Song(id); }
            Go();
            return true;
        }
    }

    static readonly Artwork[] Arts = [.. SideControls.Covers.Select(c => ArtworkLoader.FromBitmap(c.Image))];
    static string Id(int n) => $"{n:0000}abcdefghijklmnopqr";
    static async Task<bool> Until(Func<bool> done, double seconds = 5) { for (double end = MediaSource.Now() + seconds; MediaSource.Now() < end;) { if (done()) return true; await Task.Delay(10); } return done(); }

    public static void Logic(Action<string, bool, string> check)
    {
        // ---- links ----
        string a = Id(1), b = Id(2), c = Id(3);
        var got = SongBook.Read($"https://open.spotify.com/track/{a}?si=123\r\nhttps://open.spotify.com/intl-de/track/{b}\nspotify:track:{c} and {a} spotify:track:{a}\nhttps://open.spotify.com/episode/{b} spotify:local:x:y:z:10 https://open.spotify.com/track/short");
        check("song links are found in every spelling, each once", got.Ids.SequenceEqual([a, b, c]) && got.Repeated == 1 && got.Lists == 0, $"{string.Join(",", got.Ids)} {got.Repeated} {got.Lists}");
        var list = SongBook.Read($"https://open.spotify.com/playlist/{a}?si=1");
        check("a playlist link is told apart", list.Ids.Count == 0 && list.Lists == 1 && SongBook.Read(null).Ids.Count == 0 && SongBook.Read("hello").Ids.Count == 0, "");

        // ---- the book ----
        string dir = Path.Combine(Path.GetTempPath(), "afterglow-book-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var book = new SongBook(dir);
            var party = book.Make(" Party ");
            int first = book.Add(party, [a, b, a, "bad id"]), again = book.Add(party, [b, c]);
            var night = book.Make("Late Night"); book.Add(night, [a]);
            check("sets keep names, and repeated links are ignored", first == 2 && again == 1 && party.Songs.Count == 3 && book.Songs.Count == 3 && book.Make("party") == party && book.Sets.Count == 2, $"{first} {again} {book.Songs.Count}");
            var song = book.OfId(a)!;
            var met = book.Meet(new Track("Blue", "Ann", "", "Spotify"), 200); (met.Rating, met.Vibes, met.Plays) = (4, Vibe.Party, 2);
            book.Learn(song, new Track("Blue", "Ann", "", "Spotify"), 200.4);
            book.Paint(song, SideControls.Covers[0].Image);
            (song.KeyStart, song.KeyFrom) = (51.5, KeyFrom.Hand);
            book.Save();
            check("a song from the queue and the same one from a link become one", book.Songs.Count == 3 && song.Rating == 4 && song.Vibes == Vibe.Party && song.Plays == 2, $"{book.Songs.Count}");
            book.Saved.Wait();
            var back = new SongBook(dir);
            var s2 = back.OfId(a)!;
            check("everything is there after a restart: name, artist, cover, key part, marks", back.Sets.Select(x => x.Name + x.Songs.Count).SequenceEqual(["Party3", "Late Night1"]) && s2 is { Title: "Blue", Artist: "Ann", KeyStart: 51.5, KeyFrom: KeyFrom.Hand, Rating: 4, Vibes: Vibe.Party } && back.CoverOf(s2) is { PixelWidth: > 50 }, $"{s2.Title} {s2.KeyStart}");
            File.WriteAllText(Path.Combine(dir, "spotify-sets.json"), "{\"Songs\":[{\"Id\":\"../../evil\",\"Title\":\"x\"},{\"Id\":\"" + a + "\",\"Rating\":99,\"KeyStart\":-4,\"KeyFrom\":3,\"Artist\":null}],\"Sets\":[{\"Name\":\"P\",\"Songs\":[\"" + a + "\",\"" + a + "\",\"gone\"]}]}");
            var odd = new SongBook(dir);
            check("a strange file does no harm", odd.Songs.Count == 1 && odd.Songs[0].Rating == 5 && odd.Songs[0].KeyFrom == KeyFrom.None && odd.Sets[0].Songs.Count == 1, $"{odd.Songs.Count}");
            File.WriteAllText(Path.Combine(dir, "spotify-sets.json"), "{ broken");
            check("a broken file is put aside, not lost", new SongBook(dir).Sets.Count == 0 && File.Exists(Path.Combine(dir, "spotify-sets.json.unreadable")), "");
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }

        // ---- the key part ----
        // Verse, chorus at 0:52, verse, chorus at 1:58, bridge, chorus at 2:50. The words are made up.
        var sb = new System.Text.StringBuilder(); int v = 0;
        void Line(double t, string text) => sb.AppendLine($"[{(int)t / 60:00}:{t % 60:00.00}]{text}");
        void Verse(double from, int n) { for (int i = 0; i < n; i++) Line(from + i * 4, $"different words number {(char)('a' + v % 26)}{(char)('a' + v++ / 26)} here"); }
        void Chorus(double from) { string[] w = ["paper boats on the river", "carry the lantern home", "paper boats on the river", "never alone oh never alone"]; for (int i = 0; i < 6; i++) Line(from + i * 4, w[i % 4]); }
        Verse(12, 9); Chorus(52); Verse(80, 9); Chorus(118); Verse(146, 5); Chorus(170);
        var lines = LrcParser.Parse(sb.ToString().Replace(',', '.'), 210);
        var (start, from) = KeyPart.Find(lines, 210);
        check("the key part is the first chorus, with a breath before it", from == KeyFrom.Lyrics && start is > 50 and < 52, $"{start:0.0}");
        double end = KeyPart.End(lines, start, 45, 210);
        check("it stops between two lines, about as late as wished", end > start + 42 && end < start + 56 && lines.All(l => end <= l.Start + 0.01 || end >= l.Words[^1].End - 0.01), $"{end:0.0}");
        var (guess, how) = KeyPart.Find(null, 200);
        check("without lyrics it guesses, and stays inside the song", how == KeyFrom.Guess && guess == 60 && KeyPart.Find(null, 0).Start == 0 && KeyPart.Find(null, 20).Start == 0 && KeyPart.End(null, 60, 45, 200) == 105 && KeyPart.End(null, 170, 45, 200) <= 199, $"{guess}");
        var plain = lines.Where((_, i) => i < 9).ToList();
        check("a song without a chorus begins at a line", KeyPart.Find(plain, 60) is var p && p.Start >= 0 && p.Start <= 60 - 30, $"{p.Start:0.0}");

        // ---- the brain ----
        var night_ = new DateTime(2026, 12, 28, 23, 30, 0); var eve = new DateTime(2026, 12, 28, 19, 0, 0);
        List<SpotifyCard> Songs(int n) => [.. Enumerable.Range(0, n).Select(i => new SpotifyCard { Id = Id(i), Title = "T" + i, Artist = "Singer " + i / 3, Duration = 200 })];
        var plenty = Songs(30);
        var dice = new Random(3);
        var played = new List<SpotifyCard>();
        bool twice = false; int early = 0;
        for (int i = 0; i < 90; i++)
        {
            var next = SpotifyBrain.Plan(plenty, played, [], Vibe.None, eve, dice, 5);
            if (played.Count > 0 && next[0].Song.SameArtist(played[^1])) twice = true;
            if (played.Skip(Math.Max(0, played.Count - 10)).Contains(next[0].Song)) early++;
            played.Add(next[0].Song);
        }
        check("a smart shuffle at first: every song once before one comes again, and no artist twice in a row", !twice && early == 0 && played.Take(30).Distinct().Count() == 30 && SpotifyBrain.Plan(plenty, [], [], Vibe.None, eve, dice, 5).All(x => x.Why == "smart shuffle"), $"{early} too early, twice {twice}");
        int Share(Func<SpotifyCard, bool> which, Action<List<SpotifyCard>> mark, Vibe mood, DateTime when, bool avoid = false)
        {
            var songs = Songs(30); mark(songs);
            int n = 0; var r = new Random(8);
            for (int i = 0; i < 300; i++) if (which(SpotifyBrain.Plan(songs, [], [], mood, when, r, 1)[0].Song)) n++;
            return n / 3;
        }
        int loved = Share(s => s.Rating == 5, l => { for (int i = 0; i < 30; i++) l[i].Rating = i < 6 ? 5 : 2; }, Vibe.None, eve);
        check("songs with five stars come far more often", loved > 70, $"{loved} % for a fifth of the songs");
        int never = Share(s => s.Rating == 1, l => { for (int i = 0; i < 30; i++) l[i].Rating = i < 15 ? 1 : 3; }, Vibe.None, eve);
        check("one star means never", never == 0, $"{never} %");
        int fits = Share(s => (s.Vibes & Vibe.Sad) != 0, l => { for (int i = 0; i < 30; i++) l[i].Vibes = i < 8 ? Vibe.Sad : Vibe.Party; }, Vibe.Sad, eve);
        check("a chosen mood is followed", fits > 90, $"{fits} % for a quarter of the songs");
        void Mixed(List<SpotifyCard> l) { for (int i = 0; i < 30; i++) (l[i].Vibes, l[i].Energy) = i % 2 == 0 ? (Vibe.Party, 5) : (Vibe.LateNight, 2); }
        int atNight = Share(s => s.Energy == 2, Mixed, Vibe.None, night_), atEve = Share(s => s.Energy == 2, Mixed, Vibe.None, eve);
        check("calm at night, lively in the evening", atNight > 75 && atEve < 35, $"{atNight} % calm at night, {atEve} % in the evening");
        int skipped = Share(s => s.Skips > 0, l => { for (int i = 0; i < 15; i++) l[i].Skips = 4; }, Vibe.None, eve);
        check("songs that were skipped come less often", skipped < 25, $"{skipped} % for half of the songs");
        int recent = Share(s => s.Last is not null, l => { for (int i = 0; i < 15; i++) (l[i].Last, l[i].Rating) = (eve.AddHours(-2), 3); for (int i = 15; i < 30; i++) l[i].Rating = 3; }, Vibe.None, eve);
        check("and so do songs that have only just played", recent < 25, $"{recent} % for half of the songs");
        check("tiny sets work", SpotifyBrain.Plan(Songs(1), [], [], Vibe.None, eve, dice, 5).Count == 1 && SpotifyBrain.Plan([], [], [], Vibe.None, eve, dice, 5).Count == 0 && SpotifyBrain.Plan(Songs(2), [Songs(2)[0]], [], Vibe.None, eve, dice, 5).Count == 1, "");
        var only = Songs(1); check("one song alone may come again", SpotifyBrain.Plan(only, only, [], Vibe.None, eve, dice, 5).Count == 1, "");
        var many = Songs(3000); foreach (var s in many) s.Rating = 3;
        var watch = System.Diagnostics.Stopwatch.StartNew(); SpotifyBrain.Plan(many, played, [], Vibe.None, eve, dice, 5); watch.Stop();
        check("3000 songs are quick", watch.ElapsedMilliseconds < 400, $"{watch.ElapsedMilliseconds} ms");
        HopKind before = HopKind.Auto; bool same = false; var kinds = new HashSet<HopKind>();
        for (int i = 0; i < 100; i++) { var k = Hops.Fitting(null, before, dice); same |= k == before; kinds.Add(before = k); }
        check("the DJ's choice of transitions never repeats and uses all of them", !same && kinds.Count == Hops.Real.Length, $"{kinds.Count}");
    }

    public static async Task RunAsync(Action<string, bool, string> check, string? pictures)
    {
        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LyricsWindow.Quiet = true;
        var player = new Player();
        for (int i = 0; i < 40; i++) player.Known[Id(i)] = ($"Song {i}", $"Singer {i / 2}", 180);
        var s = new Settings { InMemoryOnly = true, Orbit = false };
        var media = new MediaSwitch(player) { Mode = true };
        var book = new SongBook(null);
        var set = book.Make("Party");
        book.Add(set, Enumerable.Range(0, 12).Select(Id));
        var asked = new List<string>(); string? lrc = null; int slowWords = 0;
        var deck = new SpotifyDeck(player, media, book, s.Dj, player.Open, async (t, d, stop) => { lock (asked) asked.Add(t.Title); await Task.Delay(slowWords, stop); return lrc; }, new Random(5)) { Seconds = 3.2, Wait = 0.5, Patience = 0.3 };

        // What the rest of the app sees
        int pauses = 0, titles = 0, blends = 0; bool heldBack = true; double lastPos = 0;
        media.StateChanged += () => { if (!media.IsPlaying) pauses++; };
        media.TrackChanged += () => { titles++; if (deck.Changing && media.Position < 1) heldBack = false; };
        media.BlendStarted += () => blends++;

        // ---- a set ----
        await deck.StartSetAsync(set);
        var first = deck.Current;
        check("Start opens a song by its link and goes to its key part", deck.On && first is not null && player.Log[0].StartsWith("open spotify:track:") && player.IsPlaying && Math.Abs(player.Position - 54) < 1 && deck.Starts == 54, $"{string.Join(", ", player.Log)}; {deck.Note}");
        check("its name, artist, length and cover are learned", first!.Song.Known && first.Song.Title == player.Track!.Title && first.Song.Duration == 180 && book.CoverOf(first.Song) is not null && first.Song.KeyFrom == KeyFrom.Guess, first.Song.Title);
        check("the next songs are chosen, none twice", deck.Next.Count == 5 && deck.Next.Select(p => p.Song).Append(first.Song).Distinct().Count() == 6, $"{deck.Next.Count}");
        (pauses, titles) = (0, 0);
        player.Log.Clear();
        var heard = new List<string> { player.Track.Title };
        player.To(55.4);
        var second = deck.Next[0].Song;
        await Until(() => deck.Changing, 5);
        var hop = media.Hop;
        await Until(() => deck.Current!.Song == second && !deck.Changing);
        check("after the key part it pauses, opens the next link and jumps", player.Log is ["pause", var o, "jump 54.0"] && o == "open " + second.Uri && player.Track.Title == second.Title, string.Join(", ", player.Log));
        check("the rest of the app sees one change, and no pause", pauses == 0 && titles == 1 && media.IsPlaying && heldBack && media.Track!.Title == second.Title && media.Position > 53, $"{pauses} pauses, {titles} titles, at {media.Position:0.0}");
        check("the pictures of the transition were there", hop is not null && media.Hop?.Landed is not null, "");
        await Until(() => media.Hop is null, 3);
        check("and go away again", media.Hop is null && !deck.Changing, "");
        heard.Add(second.Title);
        for (int i = 0; i < 18 && await Until(() => deck.Current is { } c && !deck.Changing && c.Song.Title != heard[^1], 5); i++) { heard.Add(deck.Current!.Song.Title); player.To(deck.Ends - 0.65); }
        check("a whole set runs by itself: every song once, then a new round", heard.Count == 20 && heard.Take(12).Distinct().Count() == 12 && first.Song.Plays >= 1, $"{string.Join(", ", heard)}");
        var knownBy = heard.Skip(11).ToList();
        check("no artist twice in a row, once their names are known", knownBy.Zip(knownBy.Skip(1)).All(p => player.Known.Values.First(k => k.Title == p.First).Artist != player.Known.Values.First(k => k.Title == p.Second).Artist), "");

        // Known songs: the pictures know what comes
        await Until(() => !deck.Changing && media.Hop is null);
        blends = 0;
        deck.Skip();
        await Task.Delay(120);
        var coming = media.Coming; var early = media.Art; double? blend = media.Blend;
        check("a known song sends its title and cover ahead", coming is not null && blends == 1 && early is not null && early != player.Art && media.Hop?.Next?.Title == coming.Title && media.Track!.Title != coming.Title && blend is >= 0 and < 0.5, $"{coming?.Title} {blend} {blends} {early is not null} {media.Hop?.Next?.Title} {media.Track?.Title}");
        var values = new List<double>();
        await Until(() => { if (media.Blend is { } x) values.Add(x); return media.Hop is null; }, 6);
        check("and they glide there without a step back", values.Zip(values.Skip(1)).All(p => p.Second >= p.First - 0.001 && p.Second - p.First < 0.3) && values.Max() > 0.9 && media.Track!.Title == coming!.Title, $"{values.Count} steps");

        // ---- the buttons ----
        await Until(() => !deck.Changing);
        var now = deck.Current!.Song; int skips = now.Skips;
        media.Next();
        await Until(() => deck.Current?.Song != now && !deck.Changing);
        check("Next anywhere in Afterglow is the DJ's Skip, and it learns from it", now.Skips == skips + 1 && !player.Log.Contains("next"), $"{now.Skips}");
        var wish = book.In(set).First(c => c != deck.Current!.Song && deck.Next.All(p => p.Song != c));
        deck.PlayNext(wish);
        check("the user can choose the next song", deck.Next[0].Song == wish && deck.Next.Count == 5, "");
        deck.Skip(); await Until(() => deck.Current?.Song == wish && !deck.Changing);
        check("and it comes", deck.Current?.Song == wish, "");
        var was = deck.Next[0].Song; deck.ChangeNext();
        check("Change next song brings another one", deck.Next[0].Song != was && deck.Next.Count == 5, "");
        var drop = deck.Next[1]; deck.Drop(drop);
        check("a song can be taken out of the plan", deck.Next.All(p => p.Song != drop.Song) && deck.Next.Count == 5, "");
        player.To(90); deck.KeyHere();
        check("the user can say where the key part begins", deck.Current!.Song is { KeyFrom: KeyFrom.Hand, KeyStart: > 89 and < 90.5 } && deck.Ends > 90, $"{deck.Current.Song.KeyStart}");
        media.PlayPause();
        string held = player.Track.Title; player.To(deck.Ends + 1); await Task.Delay(900);
        check("a pause is a pause: the DJ waits", player.Track.Title == held && !player.IsPlaying && !deck.Changing, "");
        media.PlayPause();
        check("and goes on afterwards", await Until(() => deck.Current!.Song.Title != held && !deck.Changing, 4), "");
        deck.Skip(); await Task.Delay(30); media.PlayPause();
        await Until(() => !deck.Changing);
        check("Pause in the middle of a change holds the next song", !player.IsPlaying && !media.IsPlaying && deck.On, "");
        media.PlayPause();
        var last = deck.Current!.Song;
        await Until(() => !deck.Changing && media.Hop is null, 3);
        deck.Back(); await Task.Delay(50); await Until(() => !deck.Changing);
        check("Back plays the song before once more", deck.Current!.Song != last, "");

        // ---- things that go wrong ----
        player.Broken.Add(deck.Next[0].Song.Id!); var bad = deck.Next[0].Song; var after = deck.Next[1].Song;
        deck.Skip(); await Until(() => !deck.Changing);
        check("a song that doesn't start is passed over", deck.On && deck.Current!.Song != bad && deck.Next.All(p => p.Song != bad), deck.Current?.Song.Title ?? "");
        player.Lied = 7;
        deck.Skip(); await Until(() => !deck.Changing); double off = player.Position;
        await Task.Delay(1300);
        check("a jump that Spotify forgot is made again", off < 20 && player.Position > deck.Starts - 0.5, $"{off:0} then {player.Position:0}");
        player.Late = true; deck.Skip(); await Until(() => !deck.Changing);
        check("the old title that stays a moment longer does not confuse it", deck.Current!.Song.Title == player.Track!.Title, "");
        player.Late = false; player.Jumps = false;
        deck.Skip(); await Until(() => !deck.Changing);
        check("without jumping, songs play in full", deck.Starts == 0 && deck.Ends > 170 && deck.Note is not null, $"{deck.Ends}");
        player.To(178.4); var full = deck.Current!.Song;
        check("and it still goes on at the end", await Until(() => deck.Current!.Song != full && !deck.Changing, 3), "");
        player.Jumps = true;
        deck.Skip(); await Until(() => !deck.Changing);
        player.Foreign("My Own Choice", "Someone");
        check("a song that the user puts on is left alone", !deck.On && deck.Note!.Contains("stepped aside") && player.IsPlaying && media.Track!.Title == "My Own Choice", deck.Note ?? "");
        media.Next();
        check("afterwards Next is Spotify's own again", player.Log[^1] == "next", player.Log[^1]);
        player.Deaf = true;
        await deck.StartSetAsync(set);
        check("when Spotify starts nothing, it says so and stops", !deck.On && deck.Note!.Contains("didn\u2019t start") && !media.Changing && !deck.Changing, deck.Note ?? "");
        player.Deaf = false; player.NoSpotify = true;
        await deck.StartSetAsync(set);
        check("without the Spotify app it says what to do", !deck.On && deck.Note!.Contains("Install"), deck.Note ?? "");
        player.NoSpotify = false;
        await deck.StartSetAsync(book.Make("Empty"));
        check("an empty set is no problem", !deck.On && deck.Note!.Contains("empty"), deck.Note ?? "");
        await deck.StartSetAsync(set); player.Gone();
        check("Spotify is closed: the DJ goes too", await Until(() => !deck.On, 6), deck.Note ?? "");
        _ = deck.StartSetAsync(set); await Task.Delay(20); deck.Leave(); await Task.Delay(500);
        check("Stop in the middle of a change ends it cleanly", !deck.On && !media.Changing && !deck.Changing && media.Track?.Key == player.Track?.Key, "");

        // ---- lyrics tell the key part ----
        lrc = string.Concat(Enumerable.Range(0, 40).Select(i => $"[{(10 + i * 4) / 60:00}:{(10 + i * 4) % 60:00}.00]{(i % 13 is >= 7 and < 13 ? "oh la la the harbour light " + i % 13 % 3 : "one time words " + (char)('a' + i % 26) + (char)('a' + i / 26))}\n"));
        var fresh = book.Make("Fresh"); book.Add(fresh, Enumerable.Range(20, 6).Select(Id));
        deck.Seconds = 30;
        await deck.StartSetAsync(fresh);
        check("the first time a song plays, its chorus is found in time", deck.Current!.Song is { KeyFrom: KeyFrom.Lyrics } && deck.Starts is > 30 and < 39 && Math.Abs(player.Position - deck.Starts) < 1.5, $"{deck.Starts:0.0}");
        slowWords = 700;
        deck.Skip(); await Until(() => !deck.Changing);
        var slow = deck.Current!.Song; bool guessed = slow.KeyFrom == KeyFrom.Guess;
        check("lyrics that come late help the next time", guessed && await Until(() => slow.KeyFrom == KeyFrom.Lyrics, 2), $"{guessed}");
        deck.Seconds = null; s.Dj.KeySeconds = 0; deck.Skip(); await Until(() => !deck.Changing);
        check("whole songs are possible too", deck.Starts == 0 && deck.Ends > 178 && player.Position < 3, $"{deck.Ends}");
        deck.Leave(); s.Dj.KeySeconds = 45; slowWords = 0; lrc = null; deck.Seconds = 1.2;

        // ---- the user's own queue ----
        player.Gone(); player.Queue.Clear();
        player.Log.Clear();
        _ = deck.StartQueueAsync();
        await Until(() => !deck.On, 4);
        check("without music there is nothing to follow, and it says so", !deck.On && deck.Note!.Contains("Put on a playlist"), deck.Note ?? "");
        player.Foreign("Queue 0", "Q0"); for (int i = 30; i < 38; i++) player.Queue.Add(Id(i));
        player.To(20); player.Log.Clear();
        await deck.StartQueueAsync();
        check("the queue: the song that plays goes on where it is", deck.Mode == DeckMode.Queue && deck.Current!.Song is { Id: null, Title: "Queue 0" } && player.Log.Count == 0 && player.Position is > 20 and < 22 && player.Queue.Count == 8, string.Join(", ", player.Log));
        deck.Leave(); player.To(120);
        await deck.StartQueueAsync();
        check("also when its key part is over: a little more of it, then on", player.Log.Count == 0 && player.Position is > 120 and < 122 && deck.Ends is > 121 and < 126, $"until {deck.Ends:0.0}");
        await Until(() => deck.Current?.Song.Title == "Song 30" && !deck.Changing, 7);
        check("then the queue in its own order, at the key part, without a link", player.Log.SequenceEqual(["next", "jump 54.0"]) && player.Position > 53 && player.Queue.Count == 7, string.Join(", ", player.Log));
        player.Log.Clear(); player.Next();
        await Until(() => deck.Current?.Song.Title == "Song 31" && !deck.Changing);
        check("Next in Spotify is followed", deck.On && deck.Current!.Song.Title == "Song 31" && player.Position > 53, $"{deck.Current?.Song.Title}");
        book.Meet(new Track("Song 32", "Singer 16", "", "Spotify"), 180).Rating = 1;
        await Until(() => deck.Current?.Song.Title == "Song 33" && !deck.Changing);
        check("a song with one star is skipped", deck.Current?.Song.Title == "Song 33", deck.Current?.Song.Title ?? "");
        player.Queue.Clear();
        await Until(() => !deck.On, 6);
        check("at the end of the queue it stops and says so", !deck.On && deck.Note!.Contains("no next song"), deck.Note ?? "");
        player.Foreign("A Video", "Somebody", 600, "chrome.exe");
        await deck.StartSetAsync(set);
        check("another player is paused first, never played over", player.Track!.AppId == "Spotify.exe" && player.Log.Contains("pause"), "");
        player.Foreign("A Video", "Somebody", 600, "chrome.exe");
        check("and when another player starts, the DJ stops", await Until(() => !deck.On, 6) && player.IsPlaying, deck.Note ?? "");

        // ---- the window ----
        using var mode = new DjMode(s, media, player, null, () => new SilentOutput(), null) { Deck = deck, Spotify = new SpotifyDj(new Spotify(null), player, s) };
        mode.Turn(true);
        var desk = new DjWindow(mode, s, () => { });
        desk.Place(s); desk.Show();
        var room = desk.Room!;
        void Click(ButtonBase b) { if (b is ToggleButton t) t.IsChecked = b is RadioButton || t.IsChecked != true; b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }
        void Shot(string name) { if (pictures is null) return; desk.UpdateLayout(); Views.Save((FrameworkElement)VisualTreeHelper.GetParent(desk.Root), Path.Combine(pictures, name + ".png"), 1, Color.FromRgb(0x13, 0x12, 0x19)); }
        await Task.Delay(200);
        check("the DJ window begins with the user's queue", desk.SpotifyRow.IsVisible && !desk.ListRow.IsVisible && room.Kind == 1 && room.Start.Content is "Start", $"{room.Start.Content}");
        room.Go(0);
        check("the sets are one click away", room.Set?.Name == "Party" && room.Start.Content is "Start Party", $"{room.Start.Content}");
        room.Clip = () => "nothing"; room.Paste();
        check("pasting something else explains the steps", room.Result.Contains("three steps"), room.Result);
        room.Clip = () => $"https://open.spotify.com/playlist/{Id(1)}"; room.Paste();
        check("a playlist link explains what to do", room.Result.Contains("Ctrl+A"), room.Result);
        room.SetName.Text = "Late Night"; Click(room.NewSet);
        room.Clip = () => string.Join("\n", new[] { 1, 2, 3, 3, 4, 5, 1, 39 }.Select(i => "https://open.spotify.com/track/" + Id(i))); room.Paste();
        check("a new set gets the pasted songs, each once", room.Set?.Name == "Late Night" && room.Set.Songs.Count == 6 && room.Result == "6 songs added, 2 left out because they were there already." && room.List.Items.Count == 6, room.Result);
        room.Clip = () => throw new System.Runtime.InteropServices.COMException(); room.Paste();
        check("a busy clipboard is no crash", room.Result.Contains("clipboard"), room.Result);
        room.Clip = () => "https://open.spotify.com/track/" + Id(1); room.Paste();
        await Task.Delay(150); Shot("deck-1-before");
        deck.Seconds = 25;
        Click(room.Start); await Until(() => deck.Current is not null && !deck.Changing); await Task.Delay(350);
        var cur = deck.Current!.Song;
        check("Start plays it, and the window shows what plays and what comes", room.Title_ == cur.Title && room.Rows >= 4 && room.Start.Content is "Stop" && room.Said.Contains("Next song in"), $"{room.Title_} | {room.Said} | {room.Rows}");
        cur.Rating = 0; cur.Vibes = 0; cur.Energy = 0; room.NowMarks.Show();
        Click(room.NowMarks.Stars[3]); Click(room.NowMarks.Moods[Vibe.Party]); Click(room.NowMarks.Moods[Vibe.Hype]); Click(room.NowMarks.Energy[4]);
        check("stars, moods and energy stick to the song", cur is { Rating: 4, Energy: 5, Vibes: Vibe.Party | Vibe.Hype }, $"{cur.Rating} {cur.Vibes} {cur.Energy}");
        Click(room.NowMarks.Moods[Vibe.Hype]); Click(room.NowMarks.Stars[3]);
        check("a second click takes them off", cur is { Rating: 0, Vibes: Vibe.Party }, "");
        Click(room.NowMarks.Stars[4]);
        var other = book.In(room.Set).First(c => c != cur && c.Known); room.Pick(other); Click(room.PickMarks.Stars[1]); Click(room.PickMarks.Energy[0]);
        check("a song in the list can be marked as well", other is { Rating: 2, Energy: 1 }, "");
        Click(room.Choices["Length 75 s"]); Click(room.Choices["Mood Chill"]); Click(room.Choices["Hop Mosaic"]);
        check("length, mood and transition can be chosen", s.Dj is { KeySeconds: 75, SpotifyMood: Vibe.Chill, Hop: HopKind.Mosaic }, "");
        await Task.Delay(300); Shot("deck-2-playing");
        desk.Width = 980; desk.Height = 640; await Task.Delay(150); Shot("deck-3-small"); room.Pick(other); desk.Width = 1200; desk.Height = 800;
        room.PlayNext(other); check("and be played next", deck.Next[0].Song == other, "");
        room.Remove(other); check("or taken out", room.Set!.Songs.Count == 5 && deck.Next.All(p => p.Song != other), "");
        Click(room.DeleteSet); check("deleting a set asks first", book.Set("Late Night") is not null && room.DeleteSet.Content is "Really delete it?", "");
        Click(room.DeleteSet); check("then does it, and the DJ stops", book.Set("Late Night") is null && !deck.On && room.Set?.Name == "Party", "");
        Click(room.Choices["Kind Follow my Spotify queue"]); await Task.Delay(100); Shot("deck-4-queue");
        check("the queue needs no list", room.Start.Content is "Start" && !room.Other.IsVisible, "");
        Click(room.Choices["Kind Random mix"]); await Task.Delay(100); Shot("deck-5-random");
        check("the random mix is still there", room.Radio is { IsVisible: true }, "");
        desk.ShowRoom(false); await Task.Delay(100); Shot("deck-6-files");
        check("and so are the user's own files", desk.ListRow.IsVisible && desk.DeckRow.IsVisible && !desk.SpotifyRow.IsVisible, "");
        desk.ShowRoom(true); room.Go(0);
        Click(room.Start); await Until(() => deck.Current is not null && !deck.Changing);
        mode.Turn(false);
        check("switching DJ Mode off ends it, and the music goes on", !deck.On && player.IsPlaying, "");
        desk.Close();
        check("the new mode never used Spotify's web service", player.Log.All(l => l is "play" or "pause" or "next" || l.StartsWith("jump ") || l.StartsWith("open spotify:")), string.Join(" ", player.Log.Distinct().Take(3)));
    }

    /// <summary>The transitions on the lyrics screen.</summary>
    public static async Task Pictures(Action<string, bool, string> check, string? pictures)
    {
        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LyricsWindow.Quiet = true;
        var worst = new List<string>(); bool gone = true;
        var covers = Arts;
        foreach (var kind in Hops.Real)
            foreach (var (w, h) in kind == HopKind.Mosaic || kind == HopKind.Turntable ? new[] { (1280, 720), (720, 1280) } : [(1280, 720)])
            {
                var view = new HopView { Width = w, Height = h };
                var box = new Grid { Width = w, Height = h, Background = new LinearGradientBrush(Color.FromRgb(40, 90, 120), Color.FromRgb(120, 50, 90), 40), Children = { view } };
                box.Measure(new Size(w, h)); box.Arrange(new Rect(0, 0, w, h));
                double t0 = MediaSource.Now();
                var hop = new Hop(kind, t0 - 0.3, new Track("Glass Harbour at Midnight", "The Quiet Signals", "", ""), covers[1], covers[0], null);
                for (int i = 0; i < 40; i++) view.Update(hop with { At = t0 - 0.3 - i * 0.04 }, covers[1].Colors, 0.68, 0.04);
                box.UpdateLayout();
                var time = System.Diagnostics.Stopwatch.StartNew();
                for (int i = 0; i < 20; i++) { view.Update(hop with { At = t0 - 2 }, covers[1].Colors, 0.68, 0.016); box.UpdateLayout(); }
                worst.Add($"{kind} {time.ElapsedMilliseconds / 20.0:0.0}");
                if (pictures is not null) Views.Save(box, Path.Combine(pictures, $"hop-{kind}-{w}.png"), 1, Colors.Black);
                for (int i = 0; i < 60; i++) view.Update(hop with { At = t0 - 9, Landed = t0 - 5 }, covers[1].Colors, 0.68, 0.04);
                gone &= view.Strength == 0;
                view.Update(null, covers[1].Colors, 0.68, 0.04);
            }
        check("every transition draws, and is gone afterwards", gone, "ms for one picture: " + string.Join(", ", worst));

        // On the real lyrics screen
        var player = new Player(); player.Known[Id(1)] = ("Song 1", "Singer 1", 180); player.Known[Id(2)] = ("Song 2", "Singer 2", 180);
        var s = new Settings { InMemoryOnly = true, Orbit = false }; s.Dj.Hop = HopKind.StarJump;
        var media = new MediaSwitch(player) { Mode = true };
        var book = new SongBook(null); var set = book.Make("P"); book.Add(set, [Id(1), Id(2)]);
        var deck = new SpotifyDeck(player, media, book, s.Dj, player.Open, null, new Random(1)) { Seconds = 5, Wait = 2 };
        player.Slow = 900;
        var flow = new CoverFlow(MediaSource.Now);
        var window = new LyricsWindow(media, s, new ColorFade(MediaSource.Now, ColorPair.Default) { Drive = () => media.Blend }, () => { }, null, flow);
        media.SteadyChanged += () => flow.SetPlaying(media.SteadyPlaying);
        window.OpenOn(new Display("fake1", "Laptop", -20000, -20000, 1280, 720, 1, true));
        // As the app does it with every new song in DJ Mode
        media.TrackChanged += () => { if (window.Page == Afterglow.Core.Page.Lyrics) window.Flow.Chosen(); window.Flow.NewSong(); window.SetLyrics(null, LyricsState.Looking); };
        await deck.StartSetAsync(set);
        window.AskLyrics();
        window.SetLyrics(LyricsTimeline.FromLrc(string.Concat(Enumerable.Range(0, 60).Select(i => $"[{i * 3 / 60:00}:{i * 3 % 60:00}.00]made up line {i}\n")), 180), LyricsState.Found);
        await Until(() => window.HopView.Strength == 0 && !deck.Changing && window.Shift == 1, 4);
        player.To(deck.Ends - 1);
        double most = 0; bool cover = false; double before = window.HopView.Strength, jump = 0;
        await Until(() => deck.Changing, 4);
        double stop = MediaSource.Now() + 4;
        while (MediaSource.Now() < stop && !(most > 0.5 && window.HopView.Strength == 0)) { double x = window.HopView.Strength; jump = Math.Max(jump, Math.Abs(x - before)); (before, most) = (x, Math.Max(most, x)); cover |= window.Page == Afterglow.Core.Page.Cover; await Task.Delay(15); }
        check("on the lyrics screen it covers the silence, then the lyrics are back", most > 0.95 && window.HopView.Strength == 0 && !cover, $"strength {most:0.00}, cover page seen {cover}");
        check("it comes and goes softly", jump < 0.45, $"largest step {jump:0.00}");
        deck.Leave();
        window.Close();
    }
}
