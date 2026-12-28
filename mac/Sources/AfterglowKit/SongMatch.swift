import AppKit

/// Chooses the space background that suits a song, from the colours of its cover and from what it sings about. All of it on this Mac.
enum SpaceMatch {
    /// What a cover looks like as a whole. Light is 0...1.
    struct Cover {
        var colours: ColourPair, light: Double
        var grey: Bool { colours == Palette.grey }
        init(_ colours: ColourPair, _ light: Double) { self.colours = colours; self.light = light }
        init(_ art: CGImage, _ colours: ColourPair) {
            let n = 32
            var sum = 0.0
            if let c = Canvas.make(n, n, down: false) {
                c.interpolationQuality = .medium
                c.draw(art, in: CGRect(x: 0, y: 0, width: n, height: n))
                if let p = c.data?.assumingMemoryBound(to: UInt8.self) { for i in 0..<n * n { sum += Double(max(p[i * 4], p[i * 4 + 1], p[i * 4 + 2])) } }
            }
            self.init(colours, sum / Double(n * n) / 255)
        }
    }

    struct Choice: Equatable {
        var body: SpaceBody, angle: SpaceAngle, filter: SpaceFilter, strength: Double
        /// Nil leaves it as it is.
        var motion: SpaceMotion?
        /// For the person, such as: because the song sings "moon".
        var why: String
        /// The words name it clearly, not only the colours.
        var sure: Bool
    }

    private struct World {
        let body: SpaceBody
        /// The cover colour it goes with, in degrees, and how strong its colour is; a grey cover goes with a grey world.
        let hue: Double, colour: Double, light: Double
        /// Words that name it, and words that only go with it.
        let strong: String, weak: String
        init(_ body: SpaceBody, _ hue: Double, _ colour: Double, _ light: Double, _ strong: String, _ weak: String) { self.body = body; self.hue = hue; self.colour = colour; self.light = light; self.strong = strong; self.weak = weak }
        /// Whether the picture has that colour itself. The nebula is orange and blue, the Milky Way and the Moon are grey.
        var coloured: Bool { colour >= 0.3 && body != .nebula && body != .milkyWay }
    }

    private static let worlds: [World] = [
        World(.sun, 28, 1, 0.8, "sun sunshine sunlight sunrise sunset soleil sonne sol suraj sooraj सूरज 太陽", "fire flame burn burning summer hot heat golden gold morning light shine bright fuego feu feuer aag"),
        World(.mercury, 30, 0.1, 0.5, "mercury quicksilver", "run running fast speed silver metal machine race drive"),
        World(.venus, 44, 0.7, 0.75, "venus", "beautiful beauty honey sweet sugar girl lady kiss lips"),
        World(.earth, 205, 0.7, 0.55, "earth world ocean sea terre mundo monde welt duniya mar 世界", "river rain water home green tree garden mountain island wind"),
        World(.moon, 225, 0.05, 0.4, "moon moonlight luna lune mond chand chaand chanda चाँद चांद 月", "midnight night tonight alone shadow silence sleep dark"),
        World(.mars, 8, 1, 0.45, "mars", "red blood war fight anger rage devil hell gun desert enemy"),
        World(.jupiter, 26, 0.45, 0.6, "jupiter", "storm thunder giant king power big crown"),
        World(.saturn, 40, 0.5, 0.55, "saturn", "ring rings time dance dancing round circle spin slow"),
        World(.uranus, 184, 0.65, 0.75, "uranus", "ice frozen snow winter crystal glass breeze air"),
        World(.neptune, 224, 1, 0.4, "neptune", "blue deep drown drowning wave waves cold underwater tide tears cry"),
        World(.pluto, 16, 0.25, 0.35, "pluto", "goodbye far away lost lonely forgotten distance gone empty small"),
        World(.solarSystem, 32, 0.5, 0.25, "planet planets orbit solar gravity", "around centre center everything"),
        World(.milkyWay, 262, 0.35, 0.2, "galaxy galaxies universe cosmos cosmic infinity milky", "space heaven forever eternal angel infinite soul"),
        World(.nebula, 318, 0.9, 0.6, "nebula supernova", "love heart dream dreams colour colours color colors magic paint rainbow purple violet pink corazon amor dil pyaar pyar ishq"),
        World(.stars, 244, 0.6, 0.25, "star stars starlight starry estrella estrellas etoile etoiles sterne sitara sitare taare tara तारे 星", "sky skies cielo ciel himmel aasman आसमान night constellation shine"),
        World(.shootingStars, 242, 0.6, 0.3, "meteor comet comets", "wish wishes fall falling fly flying fell sparks fireworks"),
    ]

    private static let word = try! NSRegularExpression(pattern: #"[\p{L}\p{M}]+"#)
    private static func words(_ text: String) -> [String] {
        let s = text.lowercased() as NSString
        return word.matches(in: s as String, range: NSRange(location: 0, length: s.length)).map { s.substring(with: $0.range) }
    }

    private static let meaning: [String: [(world: Int, weight: Double)]] = {
        var d: [String: [(world: Int, weight: Double)]] = [:]
        for (i, w) in worlds.enumerated() { for (list, weight) in [(w.strong, 1.0), (w.weak, 0.35)] { for t in words(list) { d[t, default: []].append((i, weight)) } } }
        return d
    }()

    /// - before: the picture of the song before this one. Only the words can make it stay, so that an album is more than one planet.
    /// - lyrics: nil when there are none, or not yet.
    static func choose(_ track: Track, _ cover: Cover?, _ lyrics: LyricsTimeline?, still: Bool, before: SpaceBody? = nil) -> Choice {
        // What it sings about: a name in the title counts for much, a word sung again and again for more than one sung once.
        // Words that only go with a picture are counted apart; every other song has a night or a heart.
        var said = [Double](repeating: 0, count: worlds.count), hinted = said, best = [(word: String, points: Double)](repeating: ("", 0), count: worlds.count)
        func hear(_ word: String, _ times: Double) {
            for (i, weight) in meaning[word] ?? [] {
                let points = weight * times
                if weight < 1 { hinted[i] += points } else { said[i] += points }
                if points > best[i].points { best[i] = (word, points) }
            }
        }
        // "(feat. Bruno Mars)" is not about Mars.
        let title = track.title.replacingOccurrences(of: #"[\(\[].*?[\)\]]|\s+-\s+.*$|\b(feat|ft)\b.*$"#, with: " ", options: [.regularExpression, .caseInsensitive])
        let named = Set(words(title))
        for w in named.sorted() { hear(w, 9) }
        var rate = 0.0
        if let lyrics {
            var sung: [String: Int] = [:]
            for p in lyrics.phrases { for w in p.words { for t in words(w.text) { sung[t, default: 0] += 1 } } }
            for (w, n) in sung.sorted(by: { $0.key < $1.key }) { hear(w, Double(n).squareRoot() * 1.3) }
            let time = lyrics.phrases.reduce(0) { $0 + $1.end - $1.start }
            if time > 5 { rate = Double(lyrics.phrases.reduce(0) { $0 + $1.words.count }) / time }
        }

        var first = 0, top = -Double.infinity
        for (i, w) in worlds.enumerated() {
            if still, w.body == .shootingStars { continue }              // they would stand still
            if w.body == before, said[i] < 3 { continue }
            let about = 1.6 * (1 - exp(-(said[i] + min(2, hinted[i])) / 4))
            // Songs of one album look alike, so a little chance, the same each time, gives them different skies.
            let score = about + (cover.map { suits(w, $0) } ?? 0.4) + 0.32 * chance("\(track.title)|\(track.artist)|\(w.body.rawValue.prefix(1).uppercased() + w.body.rawValue.dropFirst())")
            if score > top { (top, first) = (score, i) }
        }
        let world = worlds[first], light = cover?.light ?? 0.4
        let angle: SpaceAngle = !world.body.isPlanet || world.body == .sun ? .horizon : light < 0.2 ? .nightSide : light > 0.7 ? .fullPlanet : chance(track.title + "|view") < 0.3 ? .closeUp : .horizon

        // The picture takes on the colours of the cover, less so where it has them already.
        var filter = SpaceFilter.natural, strength = 1.0
        if let cover {
            let far = Palette.distance(cover.colours.a.hsv.h, world.hue)
            if cover.grey { filter = .blackAndWhite } else if far > 18 || !world.coloured { (filter, strength) = (.albumColours, far > 60 || !world.coloured ? 0.8 : 0.55) }
        }
        let motion: SpaceMotion? = still || rate == 0 ? nil : rate > 2.7 ? .beatPulse : rate < 1.4 ? .slowDrift : .slowSpin
        let b = best[first]
        let why = b.points >= 0.6 ? named.contains(b.word) ? "for the word \u{201C}\(b.word)\u{201D} in the title" : "because the song sings \u{201C}\(b.word)\u{201D}" : cover == nil ? "" : "for the colours of the cover"
        return Choice(body: world.body, angle: angle, filter: filter, strength: strength, motion: motion, why: why, sure: said[first] >= 3)
    }

    /// How well a picture goes with a cover, 0...1.
    private static func suits(_ w: World, _ c: Cover) -> Double {
        let light = 1 - abs(w.light - c.light)
        if c.grey { return 0.75 * (1 - w.colour) + 0.25 * light }
        func near(_ x: RGB) -> Double { let d = Palette.distance(x.hsv.h, w.hue); return exp(-d * d / 1800) }
        return (0.55 * near(c.colours.a) + 0.2 * near(c.colours.b)) * (0.4 + 0.6 * w.colour) + 0.25 * light
    }

    /// 0...1, always the same for the same text, also after a restart.
    private static func chance(_ text: String) -> Double {
        var h: UInt32 = 2_166_136_261
        for u in text.utf16 { h = (h ^ UInt32(u)) &* 16_777_619 }
        h ^= h >> 15; h = h &* 0x85EB_CA6B; h ^= h >> 13
        return Double(h) / Double(UInt32.max)
    }
}

/// Sets the background of each new song as soon as its cover is there. Its words come later, and correct that only when they are clear.
final class SongSpace {
    /// What is known about the song that plays.
    struct Known { var track: Track?, art: CGImage?, colours = ColourPair.standard, lyrics: LyricsTimeline? }

    /// Without a cover by then, the background is chosen from what is known.
    private static let patience = 1.2
    /// Songs that are skipped quickly do not each get a background of their own.
    private static let apart = 0.6
    /// Words that come later than this change nothing any more.
    private static let late = 8.0

    private let settings: Settings, known: () -> Known
    private var soon: Timer?, done = false, was = false, artUsed = false, before: SpaceBody?, chosen: SpaceBody?, started = 0.0, last = -Double.infinity

    init(_ settings: Settings, _ known: @escaping () -> Known) {
        self.settings = settings; self.known = known
        was = on
        settings.watchers.append { [weak self] in
            guard let self else { return }
            let before = self.was
            self.was = self.on
            // Later, so that everyone has heard of the switch before the next change comes.
            if self.on, !before { DispatchQueue.main.async { self.set() } }
        }
    }

    private var on: Bool { settings.look.match && settings.look.background == .space }

    private func after(_ seconds: Double) {
        let wait = max(seconds, last + Self.apart - Player.now())
        soon?.invalidate(); soon = nil
        if wait <= 0 { set(); return }
        let t = Timer(timeInterval: wait, repeats: false) { [weak self] _ in self?.set() }
        RunLoop.main.add(t, forMode: .common)
        soon = t
    }

    func newSong() {
        (done, artUsed, started) = (false, false, Player.now())
        before = chosen
        after(Self.patience)
    }

    func coverCame() { if !done || !artUsed { after(0) } }

    func lyricsCame() {
        guard known().lyrics != nil, done, on, Player.now() - started <= Self.late, let c = choose() else { return }
        if c.sure, c.body != chosen { after(0) }
        else if let m = c.motion, m != settings.look.motion { var l = settings.look; l.motion = m; settings.change(quietly: l) }
    }

    private func choose() -> SpaceMatch.Choice? {
        let k = known()
        return k.track.map { SpaceMatch.choose($0, k.art.map { SpaceMatch.Cover($0, k.colours) }, k.lyrics, still: settings.look.motion == .still, before: before) }
    }

    private func set() {
        soon?.invalidate(); soon = nil
        guard let c = choose() else { return }
        (done, artUsed) = (true, known().art != nil)
        if !on { return }
        (chosen, last) = (c.body, Player.now())
        settings.matched = title(c.body) + (c.why.isEmpty ? "" : ", " + c.why) + "."
        var l = settings.look
        (l.space, l.focus, l.angle, l.filter, l.filterStrength) = (c.body, nil, c.angle, c.filter, c.strength)
        if let m = c.motion { l.motion = m }
        settings.change(quietly: l)
    }
}
