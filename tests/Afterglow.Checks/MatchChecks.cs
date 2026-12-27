using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Afterglow.Core;
using Afterglow.Services;
using Afterglow.Views;

/// <summary>The space background that is chosen for each song.</summary>
static class MatchChecks
{
    static SpaceMatch.Cover Cover(double hue, double hue2, double light) => new(new(Palette.FromHsv(hue, 0.8, 1), Palette.FromHsv(hue2, 0.8, 1)), light);
    static Track Song(string title, string artist = "Somebody") => new(title, artist, "An Album", "test");
    static LyricsTimeline? Sung(string line, int times, double every)
        => LyricsTimeline.FromLrc(string.Join("\n", Enumerable.Range(0, times).Select(i => { double t = 5 + i * every; return $"[{(int)t / 60:00}:{t % 60:00.00}]{line}"; })), 5 + times * every, null, EmojiLevel.Off, IconStyle.Mixed);

    public static void Logic(Action<string, bool, string> check)
    {
        var orange = Cover(28, 15, 0.7); var blue = Cover(224, 210, 0.4); var pink = Cover(318, 280, 0.6); var green = Cover(130, 100, 0.5); var grey = new SpaceMatch.Cover(Palette.Grey, 0.4);
        SpaceBody Pick(string title, SpaceMatch.Cover? c, LyricsTimeline? l = null) => SpaceMatch.Choose(Song(title), c, l, false).Body;
        var plain = Enumerable.Range(1, 40).Select(i => $"Untitled {i}").ToList();
        string Tally(SpaceMatch.Cover c) => string.Join(" ", plain.GroupBy(t => Pick(t, c)).OrderByDescending(g => g.Count()).Select(g => $"{g.Key}:{g.Count()}"));
        // A world of another colour is fine once it is tinted.
        bool Only(SpaceMatch.Cover c, params SpaceBody[] ok) => plain.All(t => SpaceMatch.Choose(Song(t), c, null, false) is var p && (ok.Contains(p.Body) || p.Filter == SpaceFilter.AlbumColours && p.Strength >= 0.55)) && plain.Count(t => ok.Contains(Pick(t, c))) > 25;
        check("an orange cover gives a warm world", plain.Select(t => Pick(t, orange)).Distinct().Count() >= 2 && Only(orange, SpaceBody.Sun, SpaceBody.Mars, SpaceBody.Venus, SpaceBody.Jupiter, SpaceBody.Saturn, SpaceBody.SolarSystem), Tally(orange));
        check("a blue cover a blue one", Only(blue, SpaceBody.Neptune, SpaceBody.Earth, SpaceBody.Stars, SpaceBody.ShootingStars, SpaceBody.MilkyWay), Tally(blue));
        check("a pink one the nebula, tinted pink", SpaceMatch.Choose(Song("Untitled 3"), pink, null, false) is { Body: SpaceBody.Nebula, Filter: SpaceFilter.AlbumColours } && Only(pink, SpaceBody.Nebula, SpaceBody.MilkyWay, SpaceBody.Stars, SpaceBody.ShootingStars), Tally(pink));
        check("black and white the grey worlds", Only(grey, SpaceBody.Moon, SpaceBody.Mercury, SpaceBody.Pluto, SpaceBody.MilkyWay) && SpaceMatch.Choose(Song("x"), grey, null, false).Filter == SpaceFilter.BlackAndWhite, Tally(grey));
        var g = SpaceMatch.Choose(Song("x"), green, null, false);
        check("a green one is tinted green, as no planet is", g.Filter == SpaceFilter.AlbumColours && g.Strength >= 0.8, Tally(green));

        foreach (var (title, body) in new[] { ("Moonlight Drive", SpaceBody.Moon), ("Walking on the Sun", SpaceBody.Sun), ("Life on Mars", SpaceBody.Mars), ("Ocean", SpaceBody.Earth), ("Saturn", SpaceBody.Saturn), ("Galaxy", SpaceBody.MilkyWay), ("Chand", SpaceBody.Moon), ("Estrella", SpaceBody.Stars), ("आसमान में चाँद", SpaceBody.Moon) })
            check($"\"{title}\" gives {body.Name()} on every cover", new[] { orange, blue, pink, green, grey }.All(c => Pick(title, c) == body), string.Join(" ", new[] { orange, blue, pink, green, grey }.Select(c => Pick(title, c))));
        check("a guest called Mars is not the planet", new[] { "Song (feat. Bruno Mars)", "Song ft. Bruno Mars", "Song - Mars Remix" }.All(t => Pick(t, blue) != SpaceBody.Mars), "");
        var moon = Sung("moon over the quiet town", 12, 4);
        check("so does a word that is sung again and again", Pick("Untitled", orange, moon) == SpaceBody.Moon && SpaceMatch.Choose(Song("Untitled"), orange, moon, false).Why.Contains("moon"), SpaceMatch.Choose(Song("Untitled"), orange, moon, false).Why);
        check("but not one said once", Pick("Untitled", orange, Sung("nothing here to see at all", 11, 4)) == Pick("Untitled", orange), "");

        check("fast words move with the beat, slow ones drift", SpaceMatch.Choose(Song("a"), blue, Sung("one two three four five six seven eight", 20, 2), false).Motion == SpaceMotion.BeatPulse && SpaceMatch.Choose(Song("a"), blue, Sung("one two three", 10, 5), false).Motion == SpaceMotion.SlowDrift, "");
        check("a background that stands still stays still", plain.Append("Comet").All(t => SpaceMatch.Choose(Song(t), blue, moon, true) is { Motion: null, Body: not SpaceBody.ShootingStars }), "");
        check("the same song gets the same picture", plain.All(t => SpaceMatch.Choose(Song(t), pink, moon, false) == SpaceMatch.Choose(Song(t), pink, moon, false)), "");
        var all = Enumerable.Range(0, 36).SelectMany(h => new[] { 0.2, 0.5, 0.8 }.SelectMany(l => plain.Take(12).Select(t => Pick(t, Cover(h * 10, h * 10 + 40, l))))).GroupBy(b => b).OrderByDescending(x => x.Count()).ToList();
        check("many different covers give many different skies", all.Count >= 11 && all[0].Count() < 0.35 * all.Sum(x => x.Count()), string.Join(" ", all.Select(x => $"{x.Key}:{x.Count()}")));
        SpaceBody? last = null; bool again = false; var seen = new HashSet<SpaceBody>();
        foreach (var t in plain) { var b = SpaceMatch.Choose(Song(t), pink, null, false, last).Body; again |= b == last; seen.Add(b); last = b; }
        check("songs of one album do not keep one sky", !again && seen.Count >= 3, string.Join(" ", seen));
        check("unless they are about it", SpaceMatch.Choose(Song("Moonlight"), pink, null, false, SpaceBody.Moon).Body == SpaceBody.Moon, "");
        check("nothing known at all is fine", SpaceMatch.Choose(new Track("", "", "", ""), null, null, false).Why == "", "");
    }

    sealed class Player : MediaSource
    {
        public void Song(Track t) => SetTrack(t);
        public void Cover(double hue) => SetArt(ArtworkLoader.FromBitmap(Plain(hue)));
        public void NoCover() => SetArt(null);
        static BitmapSource Plain(double hue)
        {
            var c = Palette.FromHsv(hue, 0.85, 0.75);
            var px = new byte[64 * 64 * 4];
            for (int i = 0; i < px.Length; i += 4) (px[i], px[i + 1], px[i + 2], px[i + 3]) = (c.B, c.G, c.R, 255);
            return BitmapSource.Create(64, 64, 96, 96, PixelFormats.Bgra32, null, px, 256);
        }
        public override Volume Volume { get; } = null!;
        public override Task StartAsync() => Task.CompletedTask;
        public override void PlayPause() { }
        public override void Next() { }
        public override void Previous() { }
    }

    public static async Task RunAsync(Action<string, bool, string> check, string? dir)
    {
        Logic(check);
        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LyricsWindow.Quiet = true;
        var s = new Settings { InMemoryOnly = true, Background = LyricsBackground.Space, Space = SpaceBody.Uranus, SpaceFilter = SpaceFilter.Vintage };
        var media = new Player();
        var history = new LookHistory(s, MediaSource.Now);
        var match = new SongSpace(s, media, history);
        int set = 0; s.Changed += () => set++;
        void Start(string title) { media.Song(Song(title)); match.NewSong(); match.SetLyrics(null, LyricsState.Looking); }

        Start("Moonlight"); media.Cover(30); match.SetLyrics(null, LyricsState.None);
        await Task.Delay(100);
        check("switched off, nothing changes", s.Space == SpaceBody.Uranus && s.SpaceFilter == SpaceFilter.Vintage && set == 0, "");
        s.SpaceMatch = true; s.Update();
        await Task.Delay(100);
        check("switching it on fits this song at once", s.Space == SpaceBody.Moon && s.MatchNote!.Contains("moonlight"), s.MatchNote ?? "");
        history.Undo();
        check("one Undo brings the old picture back", !s.SpaceMatch && s.Space == SpaceBody.Uranus && s.SpaceFilter == SpaceFilter.Vintage, $"{s.Space}");
        await Task.Delay(100);
        check("and it stays", s.Space == SpaceBody.Uranus, "");
        s.SpaceMatch = true; s.Update(); await Task.Delay(100);

        await Task.Delay(700);
        Start("Untitled 1"); set = 0;
        media.Cover(318);
        check("a new song gets its background with its cover, at once", set == 1 && s.Space == SpaceBody.Nebula, $"{set} {s.Space}");
        await Task.Delay(700);
        match.SetLyrics(Sung("sunshine on the hill", 9, 4), LyricsState.Found);
        check("clear words that come later correct it", set == 2 && s.Space == SpaceBody.Sun, $"{set} {s.Space}");
        await Task.Delay(700);
        Start("Untitled 2"); media.Cover(224); set = 0; var stays = s.Space;
        match.SetLyrics(Sung("nothing here to see at all", 11, 4), LyricsState.Found);
        check("other words leave the picture alone", s.Space == stays && set <= 1, $"{set} {s.Space}");
        await Task.Delay(700); set = 0;
        for (int i = 0; i < 6; i++) { Start($"Untitled {i + 10}"); media.Cover(i * 60); await Task.Delay(60); }
        int quick = set; await Task.Delay(700);
        check("songs that are skipped quickly do not each get one", quick <= 1 && set - quick == 1, $"{quick} during, {set - quick} after");
        await Task.Delay(700);
        Start("Neptune"); match.SetLyrics(null, LyricsState.None); set = 0;
        await Task.Delay(1500);
        check("without a cover it does not wait forever", set == 1 && s.Space == SpaceBody.Neptune, $"{set} {s.Space}");
        var filter = s.SpaceFilter;
        media.Cover(224); await Task.Delay(700);
        check("a cover that comes late still counts", set == 2 && s.SpaceFilter == SpaceFilter.Natural && filter != SpaceFilter.Natural, $"{filter} {s.SpaceFilter}");

        SpacePicker.Open(s, null);
        var picker = SpacePicker.Current!;
        check("the window with the pictures has the switch, and says why", picker.MatchBox.IsChecked == true, "");
        await Task.Delay(200);
        if (dir is not null) PickerChecks.Save(picker, dir, "match-picker.png");
        var tile = picker.Tiles.First(t => t.Choice.Body == SpaceBody.Earth).Tile;
        tile.IsChecked = true;
        check("a picture that the user chooses stays: matching ends", !s.SpaceMatch && s.Space == SpaceBody.Earth && picker.MatchBox.IsChecked == false, "");
        Start("Sun"); media.Cover(30); match.SetLyrics(null, LyricsState.None); await Task.Delay(100);
        check("also for the next song", s.Space == SpaceBody.Earth, "");
        s.Background = LyricsBackground.Black; s.Update();
        picker.MatchBox.IsChecked = true; picker.MatchBox.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        await Task.Delay(100);
        check("the switch also brings the space background", s.Background == LyricsBackground.Space && s.Space == SpaceBody.Sun, $"{s.Background} {s.Space}");
        var back = Looks.Take(s); var other = new Settings { InMemoryOnly = true }; Looks.Put(other, back);
        check("saved looks remember it", other.SpaceMatch, "");
        picker.Close();
        media.Song(null!); match.NewSong(); match.SetLyrics(null, LyricsState.None); media.NoCover();
        await Task.Delay(100);
        check("no song, no change", s.Space == SpaceBody.Sun, "");

        if (dir is null) return;
        // One picture for each kind of cover
        int n = 0;
        foreach (var (title, hue, hue2, light) in new[] { ("Untitled 1", 28.0, 15.0, 0.7), ("Untitled 2", 224, 200, 0.4), ("Untitled 3", 318, 280, 0.6), ("Untitled 4", 130, 100, 0.5), ("Moonlight", 28, 340, 0.3), ("Untitled 6", 0, 350, 0.15), ("Untitled 7", 184, 170, 0.8), ("Untitled 8", 270, 250, 0.3), ("Untitled 9", -1, 0, 0.5) })
        {
            var cover = hue < 0 ? new SpaceMatch.Cover(Palette.Grey, light) : Cover(hue, hue2, light);
            var c = SpaceMatch.Choose(Song(title), cover, null, true);
            var r = new SpaceChecks.Rig(640, 400) { Colors = cover.Colors };
            (r.S.Space, r.S.SpaceView, r.S.SpaceFilter, r.S.FilterStrength, r.S.SpaceMotion) = (c.Body, c.View, c.Filter, c.Strength, SpaceMotion.Still);
            await r.Settle();
            var a = new SolidColorBrush(cover.Colors.A); var b = new SolidColorBrush(cover.Colors.B);
            PickerChecks.SaveBits(r.Shot(), dir, $"match-{++n}.png");
            Console.WriteLine($"  {n}: hue {hue} light {light}: {c}");
        }
    }
}
