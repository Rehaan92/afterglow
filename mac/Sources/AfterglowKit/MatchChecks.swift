import AppKit

/// Checks of the background that is chosen for each song, of the language of the lyrics, and of songs that are shown early.
extension SelfCheck {
    private static func cover(_ hue: Double, _ second: Double, _ light: Double) -> SpaceMatch.Cover { .init(ColourPair(RGB(h: hue, s: 0.8, v: 1), RGB(h: second, s: 0.8, v: 1)), light) }
    private static func song(_ title: String) -> Track { Track(title: title, artist: "Somebody", album: "An Album") }
    private static func lrc(_ line: String, _ times: Int, _ every: Double) -> String { (0..<times).map { i in let t = 5 + Double(i) * every; return String(format: "[%02d:%05.2f]", Int(t) / 60, t.truncatingRemainder(dividingBy: 60)) + line }.joined(separator: "\n") }
    private static func sung(_ line: String, _ times: Int, _ every: Double) -> LyricsTimeline? { LyricsTimeline(lrc: lrc(line, times, every), duration: 5 + Double(times) * every, level: .off) }
    private static func plain(_ hue: Double) -> CGImage {
        let c = Canvas.make(64, 64)!
        c.setFillColor(RGB(h: hue, s: 0.85, v: 0.75).cg); c.fill(CGRect(x: 0, y: 0, width: 64, height: 64))
        return c.makeImage()!
    }

    @MainActor static func matching() async {
        let orange = cover(28, 15, 0.7), blue = cover(224, 210, 0.4), pink = cover(318, 280, 0.6), green = cover(130, 100, 0.5), grey = SpaceMatch.Cover(Palette.grey, 0.4), covers = [orange, blue, pink, green, grey]
        func pick(_ title: String, _ c: SpaceMatch.Cover?, _ l: LyricsTimeline? = nil) -> SpaceBody { SpaceMatch.choose(song(title), c, l, still: false).body }
        let titles = (1...40).map { "Untitled \($0)" }
        func tally(_ c: SpaceMatch.Cover) -> String { Dictionary(grouping: titles) { pick($0, c) }.map { "\($0.key.rawValue):\($0.value.count)" }.sorted().joined(separator: " ") }
        // A world of another colour is fine once it is tinted.
        func only(_ c: SpaceMatch.Cover, _ ok: [SpaceBody]) -> Bool {
            let all = titles.map { SpaceMatch.choose(song($0), c, nil, still: false) }
            return all.allSatisfy { ok.contains($0.body) || $0.filter == .albumColours && $0.strength >= 0.55 } && all.filter { ok.contains($0.body) }.count >= 26
        }
        check("an orange cover gives a warm world", Set(titles.map { pick($0, orange) }).count >= 2 && only(orange, [.sun, .mars, .venus, .jupiter, .saturn, .solarSystem]), tally(orange))
        check("a blue cover a blue one", only(blue, [.neptune, .earth, .stars, .shootingStars, .milkyWay]), tally(blue))
        check("a pink one the nebula, and what is tinted pink", only(pink, [.nebula, .milkyWay, .stars, .shootingStars]) && titles.contains { pick($0, pink) == .nebula }, tally(pink))
        check("black and white the grey worlds", titles.allSatisfy { [.moon, .mercury, .pluto, .milkyWay].contains(pick($0, grey)) } && SpaceMatch.choose(song("x"), grey, nil, still: false).filter == .blackAndWhite, tally(grey))
        let g = SpaceMatch.choose(song("x"), green, nil, still: false)
        check("a green one is tinted green, as no planet is", g.filter == .albumColours && g.strength >= 0.8, tally(green))
        let named: [(String, SpaceBody)] = [("Moonlight Drive", .moon), ("Walking on the Sun", .sun), ("Life on Mars", .mars), ("Ocean", .earth), ("Saturn", .saturn), ("Galaxy", .milkyWay), ("Chand", .moon), ("चाँद", .moon)]
        for (name, body) in named { check("\"\(name)\" gives \(title(body)) on every cover", covers.allSatisfy { pick(name, $0) == body }, covers.map { pick(name, $0).rawValue }.joined(separator: " ")) }
        check("a guest called Mars is not the planet", ["Song (feat. Bruno Mars)", "Song ft. Bruno Mars", "Song - Mars Remix"].allSatisfy { pick($0, blue) != .mars })
        let moon = sung("moon over the quiet town", 12, 4), why = SpaceMatch.choose(song("Untitled"), orange, moon, still: false)
        check("so does a word that is sung again and again", why.body == .moon && why.why.contains("moon"), why.why)
        check("but not one that says nothing", pick("Untitled", orange, sung("nothing here to see at all", 11, 4)) == pick("Untitled", orange))
        check("fast words move with the beat, slow ones drift", SpaceMatch.choose(song("a"), blue, sung("one two three four five six seven eight", 20, 2), still: false).motion == .beatPulse && SpaceMatch.choose(song("a"), blue, sung("one two three", 10, 5), still: false).motion == .slowDrift)
        check("a background that stands still stays still", (titles + ["Comet"]).allSatisfy { let c = SpaceMatch.choose(song($0), blue, moon, still: true); return c.motion == nil && c.body != .shootingStars })
        var last: SpaceBody?, again = false, seen = Set<SpaceBody>()
        for t in titles { let b = SpaceMatch.choose(song(t), pink, nil, still: false, before: last).body; again = again || b == last; seen.insert(b); last = b }
        check("songs of one album do not keep one sky", !again && seen.count >= 3, seen.map(\.rawValue).sorted().joined(separator: " "))
        check("unless they are about it", SpaceMatch.choose(song("Moonlight"), pink, nil, still: false, before: .moon).body == .moon)
        check("nothing known at all is fine", SpaceMatch.choose(Track(title: "", artist: "", album: ""), nil, nil, still: false).why == "")
        check("a real cover has its light", abs(SpaceMatch.Cover(plain(30), .standard).light - 0.75) < 0.03)

        // Set as the songs come
        let s = Settings(nil)
        s.look.background = .space; s.look.space = .uranus; s.look.filter = .vintage
        var known = SongSpace.Known(), set = 0
        let match = SongSpace(s) { known }
        s.watchers.append { set += 1 }
        func rest(_ seconds: Double) async { try? await Task.sleep(nanoseconds: UInt64(seconds * 1e9)) }
        func begin(_ name: String) { known = .init(track: song(name)); match.newSong() }
        func art(_ hue: Double) { known.art = plain(hue); known.colours = ColourPair(RGB(h: hue, s: 0.85, v: 1), RGB(h: hue, s: 0.85, v: 1)); match.coverCame() }
        func words(_ l: LyricsTimeline?) { known.lyrics = l; match.lyricsCame() }
        begin("Moonlight"); art(30); await rest(0.1)
        check("switched off, nothing changes", s.look.space == .uranus && s.look.filter == .vintage && set == 0)
        s.match(true); await rest(0.1)
        check("switching it on fits this song at once", s.look.space == .moon && s.matched?.contains("moonlight") == true, s.matched ?? "")
        s.undo()
        check("one Undo brings the old picture back", !s.look.match && s.look.space == .uranus && s.look.filter == .vintage)
        await rest(0.1)
        check("and it stays", s.look.space == .uranus)
        s.match(true); await rest(0.8)
        begin("Untitled 1"); set = 0; art(318)
        check("a new song gets its background with its cover, at once", set == 1 && s.look.space != .moon, "\(set) \(s.look.space)")
        await rest(0.7)
        words(sung("sunshine on the hill", 9, 4))
        check("clear words that come later correct it", set == 2 && s.look.space == .sun, "\(set) \(s.look.space)")
        await rest(0.7)
        begin("Untitled 2"); art(224); set = 0
        let stays = s.look.space
        words(sung("nothing here to see at all", 11, 4))
        check("other words leave the picture alone", s.look.space == stays && set <= 1)
        await rest(0.7); set = 0
        let start = Player.now()
        for i in 0..<6 { begin("Untitled \(i + 10)"); art(Double(i) * 60); await rest(0.03) }
        let quick = set, took = Player.now() - start
        await rest(0.8)
        check("songs that are skipped quickly do not each get one", took > 0.6 || quick <= 1 && set - quick == 1, "\(quick) during, \(set - quick) after")
        await rest(0.7)
        begin("Neptune"); set = 0; await rest(1.6)
        check("without a cover it does not wait forever", set == 1 && s.look.space == .neptune, "\(set) \(s.look.space)")
        art(224); await rest(0.7)
        check("a cover that comes late still counts", set == 2 && s.look.space == .neptune && s.look.filter == .natural, "\(set) \(s.look.filter)")
        SpaceChoice.all[0].choices.first { $0.body == .earth }!.choose(&s.look)
        check("a picture that the person chooses stays: matching ends", !s.look.match && s.look.space == .earth)
        await rest(0.7); begin("Sun"); art(30); await rest(0.1)
        check("also for the next song", s.look.space == .earth)
        s.look.background = .black; s.match(true); await rest(0.7)
        check("the switch also brings the space background", s.look.background == .space && s.look.space == .sun, "\(s.look.space)")
        s.saveLook("Mine"); s.match(false); s.use(s.choices.looks[0])
        check("saved looks remember it", s.look.match)

        guesses()
    }

    /// A song that was chosen here, and what the music app says until it plays it.
    private static func guesses() {
        var now = 0.0
        let g = SongGuess { now }, a = song("One"), b = song("Two"), c = song("Three"), d = song("Four")
        check("without a guess the music app is believed", g.hear(a) == .none)
        g.start(b, current: a)
        check("the song before is old news", g.hear(a) == .old && g.song == b)
        check("the song that was chosen confirms it, whoever sings it", g.hear(Track(title: " two ", artist: "Somebody Else", album: "x")) == .right && g.song == nil)
        g.start(b, current: a)
        check("another song wins", g.hear(c) == .wrong && g.song == nil)
        g.start(d, current: a, passing: ["Two", "Three"])
        check("songs on the way there are passed by", g.hear(b) == .old && g.hear(c) == .old && g.hear(d) == .right)
        g.start(b, current: a); g.start(c, current: b)
        check("songs that are skipped quickly are too", g.hear(a) == .old && g.hear(b) == .old && g.hear(c) == .right)
        g.start(b, current: a); now = 7
        check("after some seconds the music app is believed again", g.hear(a) == .wrong)
    }

    // Made-up lines. Each says that the sea is blue and the night is long.
    private static let english = "[00:01.00]the sea is blue and you know\n[00:05.00]the night is long for me and my heart", hindi = "[00:01.00]समुद्र नीला है\n[00:05.00]रात बहुत लंबी है"
    private static let hindiSpelled = "[00:01.00]samudra neela hai\n[00:05.00]raat bahut lambi hai", spanish = "[00:01.00]el mar está azul para una noche\n[00:05.00]porque la noche es muy larga y yo no duermo"
    private static let korean = "[00:01.00]바다는 파랗고 oh yeah\n[00:05.00]밤은 길어요", japanese = "[00:01.00]海は青い\n[00:05.00]夜は長い", japaneseSpelled = "[00:01.00]umi wa aoi\n[00:05.00]yoru wa nagai", russian = "[00:01.00]море синее\n[00:05.00]ночь длинна"

    /// A pretend lyrics service.
    private final class Web {
        var urls: [String] = [], answer: (String) throws -> String = { _ in "[]" }
        private let lock = NSLock()
        func send(_ u: URL) async throws -> (Data, Int) { try lock.withLock { let s = u.absoluteString; urls.append(s); return (Data(try answer(s).utf8), 200) } }
    }
    private static func entry(_ lrc: String, title: String = "Fifth", artist: String = "Band") -> String {
        String(decoding: try! JSONSerialization.data(withJSONObject: ["trackName": title, "artistName": artist, "duration": 180, "syncedLyrics": lrc] as [String: Any]), as: UTF8.self)
    }

    static func languages() async {
        let all = [(english, "english"), (hindi, "hindi"), (hindiSpelled, SongLanguage.spelled), (spanish, "spanish"), (korean, "korean"), (japanese, "japanese"), (japaneseSpelled, SongLanguage.spelled), (russian, "russian")]
        check("languages are told apart", all.allSatisfy { SongLanguage.of($0.0) == $0.1 }, all.map { SongLanguage.of($0.0) }.joined(separator: ", "))
        func pick(_ title: String, _ lrc: String...) -> String? { SongLanguage.pick(lrc.enumerated().map { .init(lrc: $1, away: Double($0), exact: $0 == 0) }, title: title, artist: "Band") }
        check("a Hindi song is shown in Hindi, not in Latin letters", pick("Tune", hindiSpelled, hindiSpelled, hindi) == hindi)
        check("a Japanese song is shown in Japanese, not translated", pick("Tune", english, english, japaneseSpelled, japanese) == japanese)
        check("a Korean song with English lines stays Korean", pick("Tune", english, korean, korean) == korean)
        check("an English song stays English although someone added a translation", pick("Tune", hindi, english, english, english) == english)
        check("a Spanish song stays Spanish", pick("Tune", spanish, russian, spanish, english) == spanish)
        check("the English version of a song is English", pick("Tune (English Version)", japanese, japanese, japaneseSpelled, english) == english)
        check("the title of a film is no part of the song's title", LyricsFinder.cleanTitle("Tune (From \"Film\")") == "Tune" && LyricsFinder.film("Tune (From \"Film\")") == "Film" && LyricsFinder.cleanAlbum("Film (Original Motion Picture Soundtrack)") == "Film")

        let folder = FileManager.default.temporaryDirectory.appendingPathComponent("afterglow-check-\(UUID().uuidString)")
        defer { try? FileManager.default.removeItem(at: folder) }
        func track(_ title: String) -> Track { Track(title: title, artist: "Band", album: "Film (Soundtrack)") }
        func ask(_ w: Web, _ title: String) async -> String? { try? await LyricsFinder(folder: folder, send: w.send).find(track(title), duration: 180) }
        var w = Web()
        w.answer = { $0.contains("/get?") ? entry(hindiSpelled) : $0.contains("q=Fifth%20Film") ? "[\(entry(hindi, artist: "Composer, Band"))]" : "[\(entry(hindiSpelled)),\(entry(hindiSpelled))]" }
        var got = await ask(w, "Fifth")
        check("the service is asked again when a song is there in Latin letters only", got == hindi && w.urls.count == 3, "\(w.urls.count) questions")
        w.urls = []; got = await ask(w, "Fifth")
        check("and never again after that", got == hindi && w.urls.isEmpty)
        w = Web(); w.answer = { $0.contains("/get?") ? entry(english) : "[\(entry(english))]" }
        got = await ask(w, "Fifth English")
        check("an English song needs no more than two questions", got == english && w.urls.count == 2, "\(w.urls.count)")

        // Saved by an older version of the app
        w = Web(); w.answer = { $0.contains("/get?") ? entry(hindiSpelled) : "[]" }
        _ = await ask(w, "Sixth")
        for f in (try? FileManager.default.contentsOfDirectory(at: folder, includingPropertiesForKeys: nil)) ?? [] where f.lastPathComponent.hasSuffix(".own.lrc") {
            try? FileManager.default.moveItem(at: f, to: URL(fileURLWithPath: f.path.replacingOccurrences(of: ".own.lrc", with: ".lrc")))
        }
        w = Web(); w.answer = { _ in throw URLError(.notConnectedToInternet) }
        got = await ask(w, "Sixth")
        check("saved lyrics stay while there is no internet", got == hindiSpelled && !w.urls.isEmpty)
        w = Web(); w.answer = { $0.contains("/get?") ? entry(hindiSpelled, title: "Sixth") : "[\(entry(hindi, title: "Sixth"))]" }
        got = await ask(w, "Sixth")
        check("and are replaced by the song's own once there is", got == hindi, "\(w.urls.count) questions")
        w.urls = []; got = await ask(w, "Sixth")
        check("which are kept", got == hindi && w.urls.isEmpty)
    }
}
