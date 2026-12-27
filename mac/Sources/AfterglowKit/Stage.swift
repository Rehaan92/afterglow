import AppKit

/// What a scene needs to know about the place it is drawn in. All places are measured from the top left.
struct StageLayout {
    var width: Double, height: Double
    /// 1.0 on a 1080-high screen, so proportions hold on any display.
    var unit: Double
    /// Clear of the clock and the side buttons.
    var free: CGRect
    var middleY: Double
    /// The clock and the controls themselves.
    var taken: [CGRect]
    var face: TextFace
    /// The person's choice, 1 is normal.
    var textSize: Double
    /// The person has put the lyrics somewhere, so everything stays inside `free`.
    var moved = false
    /// Pixels for one point.
    var scale: Double

    /// The part of the free space that has this middle. Near an edge it gets narrower, but never too narrow to read, and it never leaves the free space.
    static func around(_ free: CGRect, _ x: Double, _ y: Double, _ leastWidth: Double, _ leastHeight: Double) -> CGRect {
        let w = min(free.width, max(leastWidth, 2 * min(x - free.minX, free.maxX - x))), h = min(free.height, max(leastHeight, 2 * min(y - free.minY, free.maxY - y)))
        return CGRect(x: limit(x - w / 2, free.minX, free.maxX - w), y: limit(y - h / 2, free.minY, free.maxY - h), width: w, height: h)
    }
}

/// One moment of a song.
struct Moment {
    /// Song time, already a little ahead so that words have arrived when they are sung.
    var t: Double
    /// Clock time, for things that move while nothing is sung.
    var now: Double
    var colour: RGB
    /// False when only this one frame is drawn, so nothing may be left half-way.
    var drawing: Bool
}

/// Something that shows a part of a song.
class LyricScene {
    let layer = CALayer()
    /// Seconds it takes to fade when the next scene has come, and whether it rises meanwhile.
    var exitTime: Double { 0.28 }
    var lifts: Bool { true }
    func update(_ m: Moment) {}
    /// For the checks: everything on screen, with its place now.
    var shown: [(index: Int, place: CGRect, opacity: Double)] { [] }
    init(_ l: StageLayout) { layer.frame = CGRect(x: 0, y: 0, width: l.width, height: l.height) }
}

/// The Focus style: the few words that are being sung, large and centred.
final class FocusScene: LyricScene {
    private let phrase: Phrase
    private var words: [WordVisual] = [], places: [CGRect] = []
    override var shown: [(index: Int, place: CGRect, opacity: Double)] { places.enumerated().map { ($0, $1, words[$0].opacity) } }

    init(_ l: StageLayout, _ phrase: Phrase) {
        self.phrase = phrase
        super.init(l)
        let widest = min(l.width * 0.84, Double(l.free.width))
        var size = 150 * l.unit * l.textSize
        /// How much room each word needs, in letter sizes
        let ems = phrase.words.map { WordArt.measure(l.face, $0.text, picture: $0.icon != nil) }
        // Shrink a little to stay on one row, or as far as needed for one very long word.
        let all = (ems.reduce(0, +) + 0.04 * Double(ems.count)) * size, fit = widest / all, longest = widest / (ems.max()! * size), shrink = fit >= 0.68 ? fit : longest
        if shrink < 1 { size *= shrink * 0.99 }

        // Fill rows left to right, then centre each one. Too many rows for the screen means smaller letters.
        func fill() -> [(items: [Int], width: Double)] {
            var rows: [(items: [Int], width: Double)] = []
            for (i, em) in ems.enumerated() {
                let w = em * size + (rows.last.map { !$0.items.isEmpty } == true && phrase.words[i].spaceBefore ? size * 0.04 : 0)
                if rows.isEmpty || rows[rows.count - 1].width + w > widest { rows.append(([i], em * size)) }
                else { rows[rows.count - 1].items.append(i); rows[rows.count - 1].width += w }
            }
            return rows
        }
        func top(_ count: Int) -> Double { l.middleY - Double(count) * size * 1.42 / 2 }
        var rows = fill()
        for _ in 0..<14 where top(rows.count) < l.free.minY || top(rows.count) + Double(rows.count) * size * 1.42 > l.free.maxY + size * 0.2 { size *= 0.9; rows = fill() }

        words = phrase.words.map { WordVisual($0.text, size, l.face, scale: l.scale, icon: $0.icon) }
        places = [CGRect](repeating: .zero, count: words.count)
        let rtl = phrase.words.contains { WordArt.isRtl($0.text) }
        var y = top(rows.count)
        for row in rows {
            var x = Double(l.free.midX) - row.width / 2
            for (k, i) in (rtl ? row.items.reversed() : row.items).enumerated() {
                let v = words[i]
                if k > 0, phrase.words[i].spaceBefore { x += size * 0.04 }
                v.put(x, y)
                places[i] = CGRect(x: x, y: y, width: v.width, height: v.height)
                x += v.width
                v.opacity = 0
                layer.addSublayer(v.layer)
            }
            y += size * 1.42
        }
    }

    override func update(_ m: Moment) {
        for (i, w) in phrase.words.enumerated() {
            let age = m.t - w.start
            if age <= 0 { words[i].opacity = 0; continue }                 // not drawn until needed, which spreads the work out
            words[i].paint(m.colour, min(limit(age / 0.09), 1 - limit((m.t - w.end) / 0.14)))
            words[i].enter(age / 0.42)
            words[i].pop(age - LyricsStage.lead)
        }
    }
}

/// The title and artist, or a resting note in a long instrumental part.
final class CardScene: LyricScene {
    private var card: [(visual: WordVisual, strength: Double)] = []
    private let unit: Double
    private var start: Double?

    /// `settled`: it was on screen already, so it does not fade in again.
    init(_ l: StageLayout, _ title: String?, _ artist: String, settled: Bool = false) {
        unit = l.unit
        super.init(l)
        if settled { start = -Double.infinity }
        let u = l.unit, wide = min(l.width * 0.8, Double(l.free.width)), middle = Double(l.free.midX)
        func add(_ v: WordVisual, _ y: Double, _ strength: Double) { v.put(middle - v.width / 2, y); card.append((v, strength)); layer.addSublayer(v.layer) }
        guard let title else {
            let note = WordVisual("", 110 * u, l.face, scale: l.scale, note: true)
            add(note, l.middleY - note.height / 2, 0.7)
            return
        }
        let size = (title.count > 28 ? 84 : title.count > 14 ? 112 : 150) * u * min(1, l.textSize)
        let head = WordVisual(title, size, l.face, scale: l.scale, maxWidth: wide), sub = artist.isEmpty ? nil : WordVisual(artist, 50 * u, l.face, scale: l.scale, maxWidth: wide)
        let total = head.height + (sub.map { $0.height + 8 * u } ?? 0)
        add(head, l.middleY - total / 2, 1)
        if let sub { add(sub, l.middleY + total / 2 - sub.height, 0.55) }
    }

    /// A slow float and breath, faded in when the card appears.
    override func update(_ m: Moment) {
        if start == nil { start = m.now }
        let appear = m.drawing ? smooth((m.now - start!) / 0.8) : 1
        for (i, (v, strength)) in card.enumerated() {
            let wave = sin(m.now * 1.1 - Double(i) * 0.7)
            v.paint(m.colour, 0)
            v.opacity = appear * strength * (0.86 + 0.14 * wave)
            v.offsetY = (wave * 7 + (1 - appear) * 30) * unit
            v.blur(1 - appear)
        }
    }

    override var shown: [(index: Int, place: CGRect, opacity: Double)] { card.enumerated().map { ($0, $1.visual.layer.frame, $1.visual.opacity) } }
}

/// Shows the right scene for the moment: the chosen lyrics style, the title of the song, or a resting note.
final class LyricsStage {
    /// Words start moving slightly early so they have arrived when they are sung.
    static let lead = 0.10
    /// Gaps longer than this show the song title (intro) or a resting note.
    private static let longGap = 4.0

    /// What is on the stage: nothing, a phrase, a sky of stars or a wheel (first word), a conversation, a poster, the title card or the resting note.
    private enum Scene: Equatable { case empty, unknown, title, rest, phrase(Int), stars(Int), wheel(Int), chat, poster(Int) }

    let layer = CALayer()
    /// Only the lyrics themselves: no title card and no resting note.
    let bare: Bool
    /// Whether the words are over a picture, which needs lighter colours.
    var onPicture = false
    /// Asked for again after every reset.
    var arrange: () -> StageLayout?
    private(set) var current: LyricScene?
    private var leaving: LyricScene?
    private var leaveStart = 0.0, leavingFrom: Float = 1, colourTime = 0.0, colour = RGB(1, 1, 1)
    private var scene = Scene.empty, lyrics: LyricsTimeline?, track: Track?, style = LyricsStyle.focus
    private var stars: StarPlan?, wheel: WheelPlan?, chat: ChatPlan?, poster: PosterPlan?, layout: StageLayout?
    private var relaid = false, idle = 0.0, last = Double.nan

    init(bare: Bool = false, _ arrange: @escaping () -> StageLayout?) { self.bare = bare; self.arrange = arrange }

    var busy: Bool { leaving != nil }

    func set(_ lyrics: LyricsTimeline?) {
        if lyrics === self.lyrics { return }
        self.lyrics = lyrics
        (stars, wheel, chat, poster) = (nil, nil, nil, nil)
        swap(.empty)
    }

    /// Plans everything again for another size, font or style.
    func reset() { layout = nil; (stars, wheel, chat, poster) = (nil, nil, nil, nil); scene = .unknown }

    /// The same, for a change the person is trying out: what is on screen is replaced at once, at the same moment of the song.
    func relay() { reset(); relaid = true }

    /// Drops everything at once.
    func clear() {
        if scene == .empty, leaving == nil, current == nil { return }
        swap(.empty); swap(.empty)               // twice also drops what was fading out
    }

    /// `open`: the lyrics page is showing, so a song without lyrics shows its title.
    func update(_ time: Double, _ track: Track?, _ style: LyricsStyle, _ colours: ColourFade, open: Bool, drawing: Bool) {
        let now = Player.now(), t = time + Self.lead
        if style != self.style { self.style = style; reset() }
        self.track = track
        if layout == nil { layout = arrange() }
        guard let layout, layout.width > 0 else { return }
        let next = choose(t, open)
        if next != scene { swap(next) }
        // The time since the last swap drives the fade-out, so finish it at once if nothing will redraw.
        fadeOut(drawing ? (now - leaveStart) / (leaving?.exitTime ?? 1) : 1)

        // A new colour means redrawing the letters, so take a dozen steps per fade rather than sixty.
        if !colours.active || now - colourTime > 0.08 { colour = onPicture ? colours.current.a.onPicture : colours.current.a.forText; colourTime = now }
        // While a paused song needs no frames, floating things stand still, and carry on from there.
        if now - last > 0.5 { idle += now - last }
        last = now
        current?.update(Moment(t: t, now: now - idle, colour: colour, drawing: drawing))
    }

    private func choose(_ t: Double, _ open: Bool) -> Scene {
        guard let track, let lyrics else { return open && !bare ? .title : .empty }
        switch style {
        case .constellation:
            if stars == nil { stars = planStars() }
            if let s = stars, let i = s.index(t), t < StarField.end(s, i) { return .stars(s.section(i).lowerBound) }
        case .fisheye:
            if wheel == nil { wheel = WheelPlan(lyrics) }
            if let w = wheel, let i = w.index(t), t < FisheyeScene.end(w, i) { return .wheel(w.section(i).lowerBound) }
        case .poster:
            if poster == nil { poster = PosterPlan(lyrics) }
            if let i = poster?.find(t) { return .poster(i) }
        case .chat:
            if chat == nil { chat = ChatPlan(lyrics, title: bare ? "" : track.title, artist: bare ? "" : track.artist) }
            if let c = chat, t < ChatScene.end(c) { return .chat }
        case .focus:
            if let i = lyrics.find(t) { return .phrase(i) }
        }
        if bare { return .empty }
        let next = lyrics.nextStart(t)
        if t < lyrics.phrases[0].start { return next > 1.5 && next - t > 0.5 ? .title : .empty }
        if next == .infinity { return .title }
        // Short gaps stay dark; long instrumental parts get a resting note.
        let end = lyrics.phrases.last { $0.start <= t }?.end ?? 0
        return next - end > Self.longGap && next - t > 0.5 ? .rest : .empty
    }

    /// Words stay clear of the clock, the controls and the glowing edge.
    private func planStars() -> StarPlan {
        let l = layout!, edge = 34 * l.unit, drift = StarField.drift * l.unit + 2
        return StarPlan(lyrics!, l.moved ? l.free : CGRect(x: edge, y: edge, width: l.width - 2 * edge, height: l.height - 2 * edge), l.taken.map { $0.insetBy(dx: -drift, dy: -drift) }, 190 * l.unit * l.textSize) { WordArt.measure(l.face, $0) }
    }

    private func swap(_ next: Scene) {
        leaving?.layer.removeFromSuperlayer()
        if relaid, current != nil { current?.layer.removeFromSuperlayer(); current = nil }
        let relaid = self.relaid
        self.relaid = false
        leaving = current
        leavingFrom = leaving?.layer.opacity ?? 1
        leaveStart = Player.now()
        scene = next
        current = nil
        guard let l = layout, l.width > 0 else { return }
        switch next {
        case .phrase(let i): current = FocusScene(l, lyrics!.phrases[i])
        case .stars(let i): current = StarField(stars!, i, l)
        case .wheel(let i): current = FisheyeScene(wheel!, i, l)
        case .chat: current = ChatScene(chat!, l)
        case .poster(let i): current = PosterScene(poster!.blocks[i], l)
        case .title: current = CardScene(l, track?.title ?? "Nothing playing", track?.artist ?? "", settled: relaid)
        case .rest: current = CardScene(l, nil, "", settled: relaid)
        case .empty, .unknown: break
        }
        if let current { layer.addSublayer(current.layer) }
    }

    private func fadeOut(_ p: Double) {
        guard let old = leaving else { return }
        if p >= 1 { old.layer.removeFromSuperlayer(); leaving = nil; return }
        old.layer.opacity = leavingFrom * Float(1 - p)
        if old.lifts { old.layer.setAffineTransform(CGAffineTransform(translationX: 0, y: -p * p * 60 * (layout?.unit ?? 1))) }
    }
}
