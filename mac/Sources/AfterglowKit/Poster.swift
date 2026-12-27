import AppKit

/// The blocks of the Poster style: one for each line of the song, or two for a very long line.
final class PosterPlan {
    private static let maxWords = 8, maxChars = 34
    /// A block stays this long after its last word when nothing follows.
    static let linger = 2.2

    /// `weight`: letter size, 1 for a normal word, less for small words, more for the word that matters most. `row`: 0 is the top one.
    struct Piece { let text: String, start: Double, end: Double, icon: String?, weight: Double, row: Int }
    struct Block { let start: Double, end: Double, pieces: [Piece] }
    let blocks: [Block]

    // Words that hold a sentence together without saying much, in the languages that turn up most
    private static let small = Set(("i a an the is are am was were be been my me your you to of in on at and or but for it its it's i'm i'll i've i'd that this with so as if do did does we he she they them his her our us by from " +
        "you're we're they're that's there there's can could would should will just than then not no " +
        "el la los las un una de del que y en mi tu te se es lo al con por le les des du et je ne pas ce il elle on ma mon ta ton sa der die das ein eine und ist ich du zu im am mit").split(separator: " ").map(String.init))

    init(_ lyrics: LyricsTimeline) {
        let parts = lyrics.lines.flatMap { Self.split($0.words) }
        blocks = parts.enumerated().map { i, p in
            let end = p.last!.end + Self.linger
            return Block(start: p[0].start, end: i + 1 < parts.count ? min(end, parts[i + 1][0].start) : end, pieces: Self.compose(p))
        }
    }

    /// The block on screen at time t.
    func find(_ t: Double) -> Int? { lastStart(blocks.count, t) { blocks[$0].start }.flatMap { t < blocks[$0].end ? $0 : nil } }

    private static func split(_ words: [TimedWord]) -> [[TimedWord]] {
        let chars = Double(words.reduce(0) { $0 + $1.text.count + 1 }), target = chars / max((Double(words.count) / Double(maxWords)).rounded(.up), (chars / Double(maxChars)).rounded(.up))
        var groups: [[TimedWord]] = [[]], used = 0.0
        for w in words {
            let length = Double(w.text.count + 1)
            if !groups[groups.count - 1].isEmpty, groups[groups.count - 1].count >= maxWords || used + length / 2 > target { groups.append([]); used = 0 }
            groups[groups.count - 1].append(w)
            used += length
        }
        return groups
    }

    /// Without the commas and full stops of a sentence; ! and ? and the apostrophes inside a word stay.
    private static func clean(_ text: String) -> String {
        let t = text.trimmingCharacters(in: CharacterSet(charactersIn: ",.;:\"\u{201C}\u{201D}\u{2026}()[]\u{2014}-"))
        return (t.isEmpty ? text : t).uppercased()
    }
    private static func isSmall(_ text: String) -> Bool { small.contains(text.trimmingCharacters(in: CharacterSet(charactersIn: ",.;:!?\"()")).replacingOccurrences(of: "\u{2019}", with: "'").lowercased()) }

    private static func compose(_ words: [TimedWord]) -> [Piece] {
        let n = words.count, texts = words.map { clean($0.text) }
        var weights = words.map { isSmall($0.text) ? 0.5 : 1.0 }
        // The longest important word leads. When all of them are small, one of those has to.
        let lead = (0..<n).max { (weights[$0], min(9, texts[$0].count), $0) < (weights[$1], min(9, texts[$1].count), $1) }!
        weights[lead] = weights[lead] < 1 ? 1 : n > 1 ? 1.25 : 1
        let wide = (0..<n).map { (Double(texts[$0].count) + 0.8 + (words[$0].icon == nil ? 0 : 1.8)) * weights[$0] }

        // Two or three rows that come out alike in width, and together about twice as wide as high
        var cuts: [Int] = [], best = Double.infinity
        func attempt(_ at: [Int]) {
            var most = 0.0, least = Double.infinity, from = 0
            for to in at + [n] { let sum = wide[from..<to].reduce(0, +); most = max(most, sum); least = min(least, sum); from = to }
            let score = log(most / least) + 0.8 * abs(log(most * 0.62 / (Double(at.count + 1) * 0.95) / 2))
            if score < best { best = score; cuts = at }
        }
        if n > 1 { for a in 1..<n { attempt([a]); if a + 1 < n { for b in (a + 1)..<n { attempt([a, b]) } } } }
        return (0..<n).map { i in Piece(text: texts[i], start: words[i].start, end: words[i].end, icon: words[i].icon, weight: weights[i], row: cuts.filter { $0 <= i }.count) }
    }
}

/// The Poster style: a line builds up word by word into a tilted block of large and small capitals.
final class PosterScene: LyricScene {
    private static let tilt = -5.5 * Double.pi / 180
    private let block: PosterPlan.Block, middle: CGPoint, holder = CALayer()
    private var words: [PosterWord] = []

    override var exitTime: Double { 0.10 }
    override var lifts: Bool { false }
    override var shown: [(index: Int, place: CGRect, opacity: Double)] {
        let turn = CGAffineTransform(translationX: middle.x, y: middle.y).rotated(by: Self.tilt).translatedBy(x: -middle.x, y: -middle.y)
        return words.enumerated().map { ($0, $1.ink.applying(turn), Double($1.layer.opacity)) }
    }
    /// For the checks: where the letters are before the block is tilted.
    var inks: [CGRect] { words.map(\.ink) }

    init(_ block: PosterPlan.Block, _ l: StageLayout) {
        self.block = block
        // Everything is planned in letter sizes first: rows of about the same width, one below the other.
        let cap = 0.70, gap = 0.20, between = 0.13, pieces = block.pieces
        let ems = pieces.map { WordArt.measure(l.face, $0.text) - 0.34 + ($0.icon == nil ? 0 : 0.98) }
        let rows = Dictionary(grouping: pieces.indices) { pieces[$0].row }.sorted { $0.key < $1.key }.map(\.value)
        func average(_ r: [Int]) -> Double { r.reduce(0) { $0 + pieces[$1].weight } / Double(r.count) }
        func wide(_ r: [Int]) -> Double { r.reduce(0) { $0 + ems[$1] * pieces[$1].weight } + gap * Double(r.count - 1) * average(r) }
        func most(_ r: [Int]) -> Double { r.map { pieces[$0].weight }.max()! }
        let wanted = rows.map(wide).max()!, scales = rows.map { limit(wanted / wide($0), 1, 1.7) }
        let width = zip(rows, scales).map { wide($0) * $1 }.max()!, tall = zip(rows, scales).map { most($0) * $1 * cap }, height = tall.reduce(0, +) + between * Double(rows.count - 1)

        // The tilted block has to fit into its place, and one short word should not fill the screen.
        let c = cos(Self.tilt), s = abs(sin(Self.tilt)), free = l.free
        let fits = 0.96 * min(free.width / (width * c + height * s), free.height / (width * s + height * c)), largest = 300 * l.unit * l.textSize / zip(rows, scales).map { most($0) * $1 }.max()!
        let size = min(min(1, 0.88 * l.textSize) * fits, largest), half = size * (width * s + height * c) / 2
        middle = CGPoint(x: Double(free.midX), y: limit(l.middleY, free.minY + half, free.maxY - half))
        super.init(l)
        holder.bounds = layer.bounds
        // Turns around the middle of the block
        holder.anchorPoint = CGPoint(x: middle.x / l.width, y: middle.y / l.height)
        holder.position = middle
        holder.setAffineTransform(CGAffineTransform(rotationAngle: Self.tilt))
        layer.addSublayer(holder)

        let rtl = pieces.contains { WordArt.isRtl($0.text) }, shades = CALayer()
        holder.addSublayer(shades)                    // below all the letters, so no word darkens another
        var made: [Int: PosterWord] = [:], y = middle.y - height * size / 2
        for (r, row) in rows.enumerated() {
            let k = scales[r] * size, space = gap * average(row) * k
            var x = middle.x - width * size / 2
            y += tall[r] * size
            for i in rtl ? row.reversed() : row {
                let p = pieces[i], letters = p.weight * k
                // Small words sit at the top of their row, like the exponent of a number, when a large one is beside them.
                let lift = p.weight < 1 && i % 2 == 1 && row.count > 1 ? tall[r] * size - letters * cap : 0
                let word = PosterWord(p.text, letters, l.face, l.scale, p.icon, i + Int(block.start * 10), strong: p.weight >= 1)
                word.put(x, y - lift)
                shades.addSublayer(word.shade); holder.addSublayer(word.layer)
                made[i] = word
                x += ems[i] * letters + space
            }
            y += between * size
        }
        words = pieces.indices.map { made[$0]! }
    }

    override func update(_ m: Moment) {
        // Only a little ahead: a glitch reads as the beat itself.
        for (i, w) in words.enumerated() { w.show(m.t - block.pieces[i].start - 0.04, m.colour, m.drawing) }
    }
}

/// One word of the poster. It comes in as torn, colour-shifted slices that snap into place.
final class PosterWord {
    private static let glitch = 0.24, step = 0.034, slices = 7
    let layer = CALayer()
    /// The soft dark rim around the letters
    let shade = CALayer()
    private(set) var ink = CGRect.zero
    private let art: WordArt, icon: String?, seed: Int, scale: Double, strong: Bool, body = CALayer(), picture = CALayer(), torn = CALayer()
    private var pieces: [(clip: CALayer, red: CALayer, blue: CALayer, face: CALayer)] = []
    private var colour: RGB?, step = Int.min, face: CGImage?

    /// `strong`: large words have the colour of the song, small ones are lighter.
    init(_ text: String, _ size: Double, _ face: TextFace, _ scale: Double, _ icon: String?, _ seed: Int, strong: Bool) {
        art = WordArt(text, size, face, picture: icon != nil, light: .none)
        self.icon = icon; self.seed = seed; self.scale = scale; self.strong = strong
        layer.bounds = CGRect(x: 0, y: 0, width: art.width, height: art.height)
        // It kicks around the middle of its letters.
        layer.anchorPoint = CGPoint(x: art.box.width / 2 / art.width, y: art.middle / art.height)
        body.frame = art.frame
        layer.addSublayer(body); layer.addSublayer(torn)
        layer.opacity = 0; shade.opacity = 0
        if icon != nil {
            let b = art.pictureBox
            picture.anchorPoint = CGPoint(x: 0.5, y: 0.6); picture.bounds = CGRect(origin: .zero, size: b.size)
            picture.position = CGPoint(x: b.midX, y: b.minY + b.height * 0.6)
            layer.addSublayer(picture)
        }
    }

    /// x is the left side of the first letter, the baseline the line that the letters stand on.
    func put(_ x: Double, _ baseline: Double) {
        let pad = art.size * 0.17, left = x - pad, top = baseline - art.size * WordArt.baseline
        layer.position = CGPoint(x: left + art.box.width / 2, y: top + art.middle)
        shade.frame = art.frame.offsetBy(dx: left, dy: top)
        ink = CGRect(x: x, y: baseline - art.size * 0.72, width: max(1, art.width - pad * 2), height: art.size * 0.74)
    }

    /// `age`: seconds since the word came.
    func show(_ age: Double, _ colour: RGB, _ moving: Bool) {
        if age <= 0 { if layer.opacity != 0 { layer.opacity = 0; shade.opacity = 0 }; return }
        layer.opacity = 1
        if shade.contents == nil { shade.contents = art.image(scale * 0.5, art.shadow) }
        shade.opacity = Float(moving ? min(1, age / 0.15) : 1)
        if colour != self.colour {
            self.colour = colour
            let ink = strong ? colour : colour.mixed(RGB(1, 1, 1), 0.72)
            face = art.image(scale) { art.face($0, ink, shadow: false) }
            body.contents = face
            for p in pieces { p.face.contents = face }
            if let icon { picture.contents = IconArt.get(icon, colour) }
            step = Int.min
        }
        let step = moving && age < Self.glitch ? Int(age / Self.step) : -1
        if step != self.step { self.step = step; tear(step) }
        let kick = moving ? 1 + 0.10 * pow(limit(1 - age / 0.14), 2) : 1
        layer.setAffineTransform(CGAffineTransform(scaleX: kick, y: kick))
        if icon != nil { let s = max(0.001, WordVisual.spring(age - 0.05)); picture.setAffineTransform(CGAffineTransform(scaleX: s, y: s)) }
    }

    /// `step`: which moment of the glitch, or -1 for the finished word.
    private func tear(_ step: Int) {
        body.isHidden = step >= 0
        if step < 0 { torn.sublayers?.forEach { $0.removeFromSuperlayer() }; pieces = []; return }
        let size = art.size, f = art.frame, w = Double(f.width), h = Double(f.height)
        if pieces.isEmpty {
            // The two shifted copies are soft and short-lived, so half the detail is enough.
            let red = art.image(scale * 0.5) { art.face($0, RGB(1, 45 / 255, 95 / 255), shadow: false, alpha: 0.84) }, blue = art.image(scale * 0.5) { art.face($0, RGB(40 / 255, 225 / 255, 1), shadow: false, alpha: 0.84) }
            pieces = (0..<Self.slices).map { _ in
                let clip = CALayer(), all = [red, blue, face].map { image -> CALayer in let l = CALayer(); l.contents = image; clip.addSublayer(l); return l }
                clip.masksToBounds = true
                torn.addSublayer(clip)
                return (clip, all[0], all[1], all[2])
            }
        }
        let left = 1 - Double(step) * Self.step / Self.glitch, shift = size * 0.11 * left
        // Always the same for the same moment of the song, on every screen
        func roll(_ k: Int) -> Double { var d = Dice(seed * 7919 + step * 104729 + k * 1299721); return d.roll() * 2 - 1 }
        var y = 0.0
        for (i, p) in pieces.enumerated() {
            let tall = i == Self.slices - 1 ? h - y : min(h - y, h / Double(Self.slices) * (1 + 0.45 * roll(i + 20))), out = abs(roll(i)) > 0.45 ? roll(i + 40) * size * 0.34 * left : 0
            p.clip.isHidden = tall <= 0
            if tall <= 0 { continue }
            p.clip.frame = CGRect(x: Double(f.minX) - size, y: Double(f.minY) + y, width: w + size * 2, height: tall)
            p.red.frame = CGRect(x: size + out - shift * (1 + 0.5 * roll(60)), y: -y, width: w, height: h)
            p.blue.frame = CGRect(x: size + out + shift * (1 + 0.5 * roll(61)), y: -y + shift * 0.25, width: w, height: h)
            p.face.frame = CGRect(x: size + out, y: -y, width: w, height: h)
            // A few slices are still missing at first.
            p.face.isHidden = !(step > 1 || roll(i + 80) > -0.35)
            y += tall
        }
    }
}
