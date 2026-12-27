import AppKit

/// Where each word of the Constellation style goes. A word sits to the right of its star and later shrinks towards it,
/// so a small word always stays inside the place it had when it was big.
final class StarPlan {
    /// Words that stay on the map, and how small they get.
    static let keep = 10, small = 0.25
    /// A pause this long clears the map, and so does a new line once this many words are on it.
    private static let sectionGap = 2.6, sectionWords = 24
    /// Words that may still be shrinking when a new one arrives.
    static let stillBig = 1

    struct Star {
        let word: TimedWord, index: Int, at: CGPoint, size: Double, big: CGRect, first: Bool
        /// Index of the word whose arrival makes this one fade.
        var fadesAt: Int
        var little: CGRect { CGRect(x: at.x + (big.minX - at.x) * StarPlan.small, y: at.y + (big.minY - at.y) * StarPlan.small, width: big.width * StarPlan.small, height: big.height * StarPlan.small) }
    }

    let words: [TimedWord]
    private var sections: [Range<Int>] = [], done: [Int: [Star]] = [:]
    private let area: CGRect, taken: [CGRect], size: Double, margin: Double, width: (String) -> Double

    /// `taken`: the clock and the controls. `size`: letter size of a new word. `width`: width of a word in letter sizes, including its padding.
    init(_ lyrics: LyricsTimeline, _ area: CGRect, _ taken: [CGRect], _ size: Double, _ width: @escaping (String) -> Double) {
        words = lyrics.phrases.flatMap(\.words)
        self.area = area; self.taken = taken; self.size = size; self.width = width; margin = size * 0.10
        let lines = Set(lyrics.lines.map { $0.words[0].start })
        var from = 0
        for i in 1...words.count where i == words.count || words[i].start - words[i - 1].end > Self.sectionGap || i - from >= Self.sectionWords && lines.contains(words[i].start) { sections.append(from..<i); from = i }
    }

    /// The last word that has started.
    func index(_ t: Double) -> Int? { lastStart(words.count, t) { words[$0].start } }
    func section(_ i: Int) -> Range<Int> { sections.first { i < $0.upperBound }! }

    func star(_ i: Int) -> Star {
        let s = section(i)
        if done[s.lowerBound] == nil { done[s.lowerBound] = arrange(s) }
        return done[s.lowerBound]![i - s.lowerBound]
    }

    private func arrange(_ section: Range<Int>) -> [Star] {
        var stars: [Star] = []
        // The same song always gives the same sky.
        var dice = Dice(words[section.lowerBound].text.unicodeScalars.reduce(17) { ($0 &* 31 &+ Int($1.value)) & 0xFFFFFF } + section.lowerBound * 7919)
        var heading = dice.roll() * 2 * .pi
        for i in section {
            let em = width(words[i].text), size = min(self.size, area.width * 0.62 / (em + 1))
            var best: Star?
            // First choice: near the last star and clear of everything. Then a little smaller, then further away.
            for (attempt, less) in [1, 0.86, 0.74, 0.62, 0.5].enumerated() where best == nil {
                best = search(&stars, i, size * less, em, attempt, &dice, &heading, evict: false)
            }
            // A crowded sky: the words in the way fade early.
            stars.append(best ?? search(&stars, i, size * 0.62, em, 9, &dice, &heading, evict: true)!)
        }
        return stars
    }

    private func search(_ stars: inout [Star], _ index: Int, _ size: Double, _ em: Double, _ attempt: Int, _ dice: inout Dice, _ heading: inout Double, evict: Bool) -> Star? {
        let k = stars.count, w = (em + 1) * size, h = size * 1.24, last = stars.last, recent = max(0, k - Self.keep)..<k
        var best: Star?, bestScore = Double.greatestFiniteMagnitude, bestHeading = heading
        func star(_ at: CGPoint, _ box: CGRect) -> Star { Star(word: words[index], index: index, at: at, size: size, big: box, first: k == 0, fadesAt: index + Self.keep) }
        for n in 0..<(evict ? 400 : 90) {
            var at: CGPoint, angle = heading
            // Every map begins in the middle; the first try is exactly there.
            if last == nil { at = CGPoint(x: area.minX + (area.width - w) / 2 + size * 0.5 + (dice.roll() - 0.5) * Double(n) * 0.01 * area.width, y: area.minY + area.height * (0.56 + (dice.roll() - 0.5) * Double(n) * 0.008)) }
            else if attempt >= 3 { at = CGPoint(x: area.minX + area.width * dice.roll(), y: area.minY + area.height * dice.roll()) }
            else {
                angle = heading + (dice.roll() - 0.5) * 2 * .pi
                let reach = self.size * (1.1 + (1.9 + Double(attempt) * 1.4) * dice.roll())
                at = CGPoint(x: last!.at.x + cos(angle) * reach * 1.5, y: last!.at.y + sin(angle) * reach)
            }
            // The star is half a letter in from the left edge of its box.
            let box = CGRect(x: at.x - size * 0.5, y: at.y - h / 2, width: w, height: h)
            if !area.contains(box) || taken.contains(where: { $0.intersects(box) }) { continue }
            let room = box.insetBy(dx: -margin, dy: -margin)
            var blocked = 0, crossing = 0.0
            for j in recent {
                let other = stars[j]
                if other.fadesAt <= index - 1 { continue }
                // The word that fades as this one arrives is still there for a moment.
                if room.intersects(k - j <= Self.stillBig ? other.big : other.little) { blocked += 1 }
                else if j < k - 1, Self.crosses(last!.at, at, other.little) { crossing += 1 }
                // Lines drawn earlier should not run behind the new word either.
                if j > 0, !other.first, Self.crosses(stars[j - 1].at, other.at, box) { crossing += 1 }
            }
            if blocked > 0, !evict { continue }
            var score = Double(blocked) * 1000 + crossing * 1.2 + (last == nil ? Double(n) * 0.01 : 0)
            if let last {
                let far = hypot(at.x - last.at.x, at.y - last.at.y) / (self.size * 2.4)
                score += abs(far - 1) + (attempt >= 3 ? far : 0)
                // Gentle turns, and a slight pull to the middle so that the map doesn't get stuck in a corner
                score += 0.35 * (1 - cos(angle - heading))
                score += 0.9 * abs((at.x + w * 0.4 - area.minX) / area.width - 0.5) + 0.7 * abs((at.y - area.minY) / area.height - 0.5)
            }
            if score < bestScore { bestScore = score; bestHeading = angle; best = star(at, box) }
        }
        if let best {
            heading = bestHeading
            if evict { for j in recent where best.big.insetBy(dx: -margin, dy: -margin).intersects(k - j <= Self.stillBig ? stars[j].big : stars[j].little) { stars[j].fadesAt = min(stars[j].fadesAt, index) } }
        } else if evict {
            // Nothing fits even so (a tiny window): the middle, alone.
            let at = CGPoint(x: max(area.minX + size * 0.5, area.minX + (area.width - w) / 2 + size * 0.5), y: area.midY)
            best = star(at, CGRect(x: at.x - size * 0.5, y: at.y - h / 2, width: w, height: h))
            for j in recent { stars[j].fadesAt = min(stars[j].fadesAt, index) }
        }
        return best
    }

    /// Whether a line passes through a box.
    static func crosses(_ a: CGPoint, _ b: CGPoint, _ r: CGRect) -> Bool {
        var t0: CGFloat = 0, t1: CGFloat = 1
        let dx = b.x - a.x, dy = b.y - a.y
        for (p, q) in [(-dx, a.x - r.minX), (dx, r.maxX - a.x), (-dy, a.y - r.minY), (dy, r.maxY - a.y)] {
            if p == 0 { if q < 0 { return false }; continue }
            if p < 0 { t0 = max(t0, q / p) } else { t1 = min(t1, q / p) }
            if t0 > t1 { return false }
        }
        return true
    }
}

/// The last of `count` things in order that starts at or before a time.
func lastStart(_ count: Int, _ t: Double, _ start: (Int) -> Double) -> Int? {
    var lo = 0, hi = count - 1, found: Int?
    while lo <= hi { let mid = (lo + hi) / 2; if start(mid) <= t { found = mid; lo = mid + 1 } else { hi = mid - 1 } }
    return found
}

/// One part of a song in the Constellation style: words light up across the screen, each beside a small star,
/// with a thin line from star to star. Everything follows from the song time, so seeking and pausing just work.
final class StarField: LyricScene {
    private static let shrinkTime = 0.50, fadeTime = 0.8, enterTime = 0.38, lineTime = 0.45, stay = 0.8, clearTime = 1.5
    /// How far the whole sky drifts, on a 1080-high screen.
    static let drift = 9.0

    private final class Node {
        let star: StarPlan.Star, word: WordVisual, box = CALayer(), light = CALayer(), line: CALayer?
        var at = CGPoint.zero, scale = 1.0, shown = 0.0, hasIcon = false
        init(_ star: StarPlan.Star, _ word: WordVisual, _ line: CALayer?) { self.star = star; self.word = word; self.line = line }
    }

    private let plan: StarPlan, range: Range<Int>, l: StageLayout, lines = CALayer(), stars = CALayer()
    private var nodes: [Int: Node] = [:], colour: RGB?, spark: CGImage?

    init(_ plan: StarPlan, _ index: Int, _ layout: StageLayout) {
        self.plan = plan; l = layout; range = plan.section(index)
        super.init(layout)
        layer.addSublayer(lines); layer.addSublayer(stars)
    }

    override var exitTime: Double { 0.75 }
    override var lifts: Bool { false }
    /// When the last word has been up long enough and has faded.
    static func end(_ plan: StarPlan, _ i: Int) -> Double { plan.words[plan.section(i).upperBound - 1].end + stay + clearTime }

    override var shown: [(index: Int, place: CGRect, opacity: Double)] {
        nodes.filter { $0.value.shown > 0.01 }.map { i, n in
            let b = n.star.big, s = n.star.at
            return (i, CGRect(x: n.at.x + (b.minX - s.x) * n.scale, y: n.at.y + (b.minY - s.y) * n.scale, width: b.width * n.scale, height: b.height * n.scale), n.shown)
        }
    }

    override func update(_ m: Moment) {
        let t = m.t
        if m.colour != colour {
            colour = m.colour
            spark = Self.spark(m.colour)
            for n in nodes.values { n.hasIcon = false; n.light.contents = spark; n.line?.backgroundColor = m.colour.mixed(RGB(1, 1, 1), 0.25).cg }
        }
        let index = min(max(plan.index(t) ?? 0, range.lowerBound), range.upperBound - 1)
        let first = max(range.lowerBound, index - StarPlan.keep - 1), last = min(range.upperBound - 1, index + 2)          // the next two are prepared early, which spreads the work out
        for i in nodes.keys where i < first || i > last { nodes[i]!.box.removeFromSuperlayer(); nodes[i]!.line?.removeFromSuperlayer(); nodes[i] = nil }
        for i in first...last where nodes[i] == nil { nodes[i] = build(i) }
        layer.opacity = Float(1 - smooth((t - plan.words[range.upperBound - 1].end - Self.stay) / Self.clearTime))
        for i in first...last { move(i, index, t) }
        for i in first...last { draw(i, t) }
    }

    private func start(_ i: Int) -> Double { i < range.upperBound ? plan.words[i].start : .infinity }

    private func move(_ i: Int, _ index: Int, _ t: Double) {
        let n = nodes[i]!, s = n.star, age = t - s.word.start, u = l.unit
        if age <= 0 { n.shown = 0; n.box.isHidden = true; return }
        // Tiny before the second word after it arrives, which is what the plan counts on
        let shrink = i + 1 >= range.upperBound ? 0 : smooth((t - start(i + 1)) / min(Self.shrinkTime, max(0.05, start(i + 1 + StarPlan.stillBig) - start(i + 1))))
        var fade = 1.0
        if s.fadesAt < range.upperBound {
            // A word whose place is needed is gone in time; the others leave as the next one arrives.
            let at = start(s.fadesAt), length = min(Self.fadeTime, max(0.05, start(s.fadesAt + 1) - at))
            fade = s.fadesAt < i + StarPlan.keep ? 1 - smooth((t - at + 0.3) / 0.3) : 1 - smooth((t - at) / length)
        }
        // Later words push it further back.
        let rank = i < index ? Double(index - 1 - i) + smooth((t - start(index)) / Self.shrinkTime) : 0
        let dim = rank <= 1 ? 1 - 0.26 * rank : 0.74 - 0.40 * (rank - 1) / Double(StarPlan.keep - 1)
        let p = min(1, age / Self.enterTime), ease = 1 - pow(1 - p, 3)
        n.shown = min(1, p * 2.2) * fade * dim
        n.box.isHidden = n.shown <= 0
        if n.shown <= 0 { return }
        n.box.opacity = Float(n.shown)
        n.scale = (1 + (StarPlan.small - 1) * shrink) * (0.7 + 0.3 * ease)
        // Each star floats on its own, less than the space kept between words; the whole sky drifts together.
        let wander = 0.035 * s.size, phase = Double(i) * 2.4
        n.at = CGPoint(x: s.at.x + wander * sin(t * 0.5 + phase) + Self.drift * u * sin(t * 0.13), y: s.at.y + wander * cos(t * 0.43 + phase * 1.7) + Self.drift * u * cos(t * 0.17))
        n.box.position = n.at
        n.box.setAffineTransform(CGAffineTransform(scaleX: n.scale, y: n.scale))
        n.word.paint(colour!, 1 - shrink)
        n.word.blur(1 - ease)

        if !n.hasIcon, let icon = s.word.icon, let picture = IconArt.get(icon, colour!) { n.hasIcon = true; n.light.contents = picture }
        let twinkle = n.hasIcon ? 1 : 1 + 0.16 * sin(t * 2.1 + phase * 3) * sin(t * 0.9 + phase), turn = n.hasIcon ? 0 : 0.12 * sin(t * 0.7 + phase)
        // Small words keep a slightly larger star, or it would be lost.
        let k = WordVisual.spring(age - LyricsStage.lead) * twinkle * (1 + 0.75 * shrink)
        n.light.setAffineTransform(CGAffineTransform(rotationAngle: turn).scaledBy(x: k, y: k))
        n.light.opacity = Float(n.hasIcon ? 1 : limit(0.82 + 0.18 * sin(t * 2.7 + phase * 5)))
    }

    private func draw(_ i: Int, _ t: Double) {
        let n = nodes[i]!
        guard let line = n.line else { return }
        let p = smooth((t - n.star.word.start) / Self.lineTime)
        guard p > 0, let before = nodes[i - 1], before.shown > 0, n.shown > 0 else { line.isHidden = true; return }
        let dx = Double(n.at.x - before.at.x), dy = Double(n.at.y - before.at.y), length = hypot(dx, dy), a = before.star.size * before.scale * 0.42, b = n.star.size * n.scale * 0.42
        if length <= a + b + 1 { line.isHidden = true; return }
        line.bounds = CGRect(x: 0, y: 0, width: (length - a - b) * p, height: max(1, 1.7 * l.unit))
        line.position = CGPoint(x: before.at.x + dx / length * a, y: before.at.y + dy / length * a)
        line.setAffineTransform(CGAffineTransform(rotationAngle: atan2(dy, dx)))
        line.opacity = Float(0.75 * min(1, min(before.shown, n.shown) * 1.2))
        line.isHidden = false
    }

    private func build(_ i: Int) -> Node {
        let s = plan.star(i), word = WordVisual(s.word.text, s.size, l.face, scale: l.scale, light: .bright)
        var line: CALayer?
        if !s.first {
            let r = CALayer()
            r.anchorPoint = CGPoint(x: 0, y: 0.5); r.allowsEdgeAntialiasing = true; r.isHidden = true
            r.backgroundColor = colour?.mixed(RGB(1, 1, 1), 0.25).cg
            lines.addSublayer(r)
            line = r
        }
        let n = Node(s, word, line)
        // Everything in the box is measured from the star.
        n.box.isHidden = true
        word.put(s.size * 0.5, -word.middle)
        n.light.bounds = CGRect(x: 0, y: 0, width: s.size * 0.9, height: s.size * 0.9)
        n.light.position = .zero
        n.light.contents = spark
        n.box.addSublayer(n.light); n.box.addSublayer(word.layer)
        stars.addSublayer(n.box)
        return n
    }

    /// A four-point star in a soft glow, drawn once per colour.
    private static func spark(_ colour: RGB) -> CGImage? {
        guard let c = Canvas.make(128, 128) else { return nil }
        let m = 64.0, tip = m * 0.86, waist = m * 0.11
        c.drawRadialGradient(CGGradient(colorsSpace: Canvas.space, colors: [colour.cg(150 / 255), colour.cg(60 / 255), colour.cg(14 / 255), colour.cg(0)] as CFArray, locations: [0, 0.35, 0.7, 1])!, startCenter: CGPoint(x: m, y: m), startRadius: 0, endCenter: CGPoint(x: m, y: m), endRadius: m, options: [])
        c.move(to: CGPoint(x: m, y: m - tip))
        for k in 1...4 {
            let a = Double(k) * .pi / 2, b = a - .pi / 4
            c.addQuadCurve(to: CGPoint(x: m + sin(a) * tip, y: m - cos(a) * tip), control: CGPoint(x: m + sin(b) * waist, y: m - cos(b) * waist))
        }
        c.setFillColor(colour.mixed(RGB(1, 1, 1), 0.75).cg); c.fillPath()
        return c.makeImage()
    }
}
