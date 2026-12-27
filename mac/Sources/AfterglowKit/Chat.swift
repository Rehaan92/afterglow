import AppKit

/// Turns a song into a conversation: which bubbles there are, when each arrives and on which side.
final class ChatPlan {
    enum Kind { case title, artist, line, map, typing }
    /// Lines from one map card to the next.
    static let mapEvery = 6
    /// A gap this long shows the typing dots, from a moment after the last word.
    static let typingGap = 4.5, typingDelay = 1.2

    /// `end`: when the bubble goes away by itself. Only the typing dots do.
    struct Bubble { let kind: Kind, right: Bool, start: Double, end: Double, words: [TimedWord], place: Places.Mention? }
    let bubbles: [Bubble]

    private static let guest = try! NSRegularExpression(pattern: #"\s*[\(\[](?:feat\.?|ft\.?|featuring|with)\s+([^)\]]+)[\)\]]"#, options: .caseInsensitive)

    init(_ lyrics: LyricsTimeline, title: String, artist: String) {
        var title = title, artist = artist, all: [Bubble] = []
        let lines = lyrics.lines
        // Both must be up before the singing starts; "0" is before the first frame of a song.
        let first = lines[0].start, second = min(1.1, max(-0.5, first - 0.9)), text = title as NSString
        if let m = Self.guest.firstMatch(in: title, range: NSRange(location: 0, length: text.length)) {
            let other = text.substring(with: m.range(at: 1))
            title = text.replacingCharacters(in: m.range, with: "").trimmingCharacters(in: .whitespaces)
            if artist.range(of: other, options: .caseInsensitive) == nil { artist = (artist.isEmpty ? "" : artist + " ") + "feat. " + other }
        }
        func whole(_ s: String, _ at: Double) -> [TimedWord] { [TimedWord(text: s, start: at, end: at)] }
        if !title.isEmpty { all.append(Bubble(kind: .title, right: false, start: second - 0.8, end: .infinity, words: whole(title, second - 0.8), place: nil)) }
        if !artist.isEmpty { all.append(Bubble(kind: .artist, right: true, start: second, end: .infinity, words: whole(artist, second), place: nil)) }

        var right = false, since = Self.mapEvery - 2, quiet = second + 0.6          // no map in the very first line
        let seed = title.unicodeScalars.reduce(0) { $0 + Int($1.value) }
        for (i, line) in lines.enumerated() {
            if line.start - quiet > Self.typingGap { all.append(Bubble(kind: .typing, right: right, start: quiet + Self.typingDelay, end: line.start, words: [], place: nil)) }
            since += 1
            let place = since >= Self.mapEvery ? Places.find(line.words, seed + i) : nil
            if place != nil { since = 0 }
            all.append(Bubble(kind: place == nil ? .line : .map, right: right, start: line.start, end: .infinity, words: line.words, place: place))
            right.toggle()
            quiet = line.words.last!.end
        }
        bubbles = all
    }

    /// The last bubble that has arrived.
    func index(_ t: Double) -> Int? { lastStart(bubbles.count, t) { bubbles[$0].start } }
}

/// The Chat style: every line is a message that is written as it is sung. The whole song is one scene.
final class ChatScene: LyricScene {
    private static let arriveTime = 0.34, growTime = 0.20, rippleTime = 0.55
    /// Bubbles that stay readable.
    private static let visible = 3.0

    private struct Paints { var accent = RGB(1, 1, 1), onAccent = RGB(0x10 / 255, 0x0D / 255, 0x14 / 255), tint = RGB(0, 0, 0), onTint = RGB(1, 1, 1) }

    private final class Node {
        let bubble: ChatPlan.Bubble, box = CALayer(), body = CALayer(), tail = CAShapeLayer(), rings = [CALayer(), CALayer()], text = CALayer()
        var padX = 0.0, padY = 0.0, rtl = false, words: [WordVisual] = [], map: MapCard?, mapWidth = 0.0, mapHeight = 0.0
        /// Inner size of the bubble once each word is in it.
        var steps: [(width: Double, height: Double)] = []
        var dots: [CALayer] = [], place = CGRect.zero, opacity = 0.0
        init(_ b: ChatPlan.Bubble) { bubble = b }
    }

    private let plan: ChatPlan, l: StageLayout, u: Double, left: Double, right: Double, bottom: Double
    private var nodes: [Int: Node] = [:], colour: RGB?, paints = Paints()

    init(_ plan: ChatPlan, _ layout: StageLayout) {
        self.plan = plan; l = layout; u = layout.unit
        let column = min(layout.free.width, 1180 * u)
        left = layout.free.minX + (layout.free.width - column) / 2
        right = left + column
        // Above the controls, which appear when the mouse moves
        bottom = min(layout.free.maxY, layout.taken.count > 2 ? layout.taken[2].minY : .infinity) - 16 * u
        super.init(layout)
    }

    static func end(_ plan: ChatPlan) -> Double { plan.bubbles.last.map { ($0.words.last?.end ?? -6) + 6 } ?? 0 }
    override var shown: [(index: Int, place: CGRect, opacity: Double)] { nodes.filter { $0.value.opacity > 0.02 }.map { ($0, $1.place, $1.opacity) } }

    override func update(_ m: Moment) {
        if m.colour != colour { recolour(m.colour) }
        let t = m.t, all = plan.bubbles, index = plan.index(t) ?? 0
        // Typing dots go by quickly, so they don't count towards the bubbles that stay.
        var first = index, kept = 0.0
        let last = min(all.count - 1, index + 1)
        while first > 0, kept <= Self.visible { if all[first].kind != .typing { kept += 1 }; first -= 1 }
        for i in nodes.keys where i < first || i > last { nodes[i]!.box.removeFromSuperlayer(); nodes[i] = nil }
        for i in first...last where nodes[i] == nil { let n = build(all[i]); nodes[i] = n; layer.addSublayer(n.box) }
        var y = bottom, rank = 0.0
        for i in stride(from: last, through: first, by: -1) {
            let n = nodes[i]!, here = smooth((t - n.bubble.start) / Self.arriveTime) * (1 - smooth((t - n.bubble.end) / 0.2))
            y -= here * (move(n, t, y, here, rank) + 18 * u)
            rank += here
        }
    }

    private static func ease(_ x: Double) -> Double { let x = limit(x); return 1 - pow(1 - x, 3) }

    /// Places one bubble with its bottom at y, and returns its height.
    private func move(_ n: Node, _ t: Double, _ bottom: Double, _ here: Double, _ rank: Double) -> Double {
        let b = n.bubble
        if here <= 0 { n.box.isHidden = true; n.opacity = 0; return 0 }
        var width = n.mapWidth, height = 0.0, before = 0.0, tall = 0.0
        for (k, step) in n.steps.enumerated() {
            // Each word stretches the bubble from the size it had to the size it needs.
            let grown = k == 0 ? 1 : Self.ease((t - b.words[k].start) / Self.growTime)
            if grown <= 0 { break }
            width = max(width, 0) + (max(step.width, n.mapWidth) - max(before, n.mapWidth)) * grown
            height += (step.height - tall) * grown
            (before, tall) = step
        }
        if b.kind == .typing { width = 96 * u; height = 34 * u }
        let w = width + n.padX * 2, h = height + n.padY * 2 + n.mapHeight, top = bottom - h, x = b.right ? right - w : left
        var alpha = min(1, here * 1.6) * (rank <= 1 ? 1 - 0.12 * rank : 0.88 - 0.88 * smooth((rank - 1) / (Self.visible - 1) * 0.98) * (rank < 2 ? 0.45 : 1))
        // Whatever reaches the clock is gone by then.
        alpha *= smooth((top - l.free.minY) / (46 * u))
        n.opacity = alpha
        n.box.isHidden = alpha <= 0.004
        if alpha <= 0.004 { return h }
        n.box.opacity = Float(alpha)
        // A new bubble grows out of its tail, exactly as fast as the others make room.
        let corner = b.right ? w : 0
        n.place = CGRect(x: x + corner * (1 - here), y: top + h * (1 - here), width: w * here, height: h * here)
        n.box.position = n.place.origin
        n.box.setAffineTransform(CGAffineTransform(scaleX: here, y: here))

        let accent = b.right ? paints.accent : paints.tint, round = min(34 * u, h / 2)
        n.body.frame = CGRect(x: 0, y: 0, width: w, height: h)
        n.body.cornerRadius = round
        n.body.backgroundColor = accent.cg
        n.tail.fillColor = accent.cg
        n.tail.position = CGPoint(x: b.right ? w : 0, y: h)
        // With every word a ring runs outwards, and a second one behind it. They thin out as they run.
        let ripple = b.words.last { $0.start <= t }.map { (t - $0.start) / Self.rippleTime } ?? 1, line = b.right ? paints.accent : paints.tint.mixed(RGB(1, 1, 1), 0.35)
        for (ring, lag) in zip(n.rings, [0.0, 0.22]) {
            let p = (ripple - lag) / (1 - lag)
            ring.isHidden = p <= 0 || p >= 1
            if ring.isHidden { continue }
            let reach = Self.ease(p) * 26 * u
            ring.frame = n.body.frame.insetBy(dx: -reach, dy: -reach)
            ring.cornerRadius = round + reach
            ring.borderWidth = (3.2 - 1.8 * p) * u
            ring.borderColor = line.cg((1 - p) * (1 - p) * (lag > 0 ? 0.28 : 0.5))
        }
        n.map?.update(t - b.start)
        n.text.position = CGPoint(x: n.rtl ? w - n.padX : n.padX, y: n.padY + n.mapHeight)
        for (k, dot) in n.dots.enumerated() {
            let wave = max(0, sin(t * 5.2 - Double(k) * 0.9))
            dot.position = CGPoint(x: (14 + Double(k) * 34) * u, y: (19 - wave * 11) * u)
            dot.opacity = Float(0.45 + 0.55 * wave)
        }
        let ink = b.right ? paints.onAccent : paints.onTint
        for (k, v) in n.words.enumerated() {
            let age = t - b.words[k].start
            if age <= 0 { v.opacity = 0; continue }
            v.paint(ink, 0)
            // The newest word arrives a little larger and settles.
            v.opacity = min(1, age / 0.08)
            v.zoom = b.kind == .title || b.kind == .artist ? 1 : 1.24 - 0.24 * Self.ease(age / 0.26)
            v.pop(age - LyricsStage.lead)
        }
        return h
    }

    private func build(_ b: ChatPlan.Bubble) -> Node {
        let n = Node(b), small = b.kind == .title || b.kind == .artist, high = 1.22, limit = (right - left) * (l.width < l.height ? 0.80 : 0.66)
        var size = (small ? 40 : 64) * u * l.textSize, places: [CGPoint] = []
        n.rtl = b.words.contains { WordArt.isRtl($0.text) }
        let ems = b.words.map { WordArt.measure(l.face, $0.text, picture: $0.icon != nil) }
        for _ in 0..<14 {
            places = []; n.steps = []
            // Words carry room for a highlight, which a bubble has no use for.
            let gap = size * 0.17
            var x = 0.0, widest = 0.0, row = 0.0
            for (i, w) in b.words.enumerated() {
                let full = ems[i] * size, wide = full - gap * (w.icon == nil ? 2 : 1)
                var space = x > 0 && w.spaceBefore ? size * 0.26 : 0
                if x > 0, x + space + wide > limit { row += 1; x = 0; space = 0 }
                x += space
                places.append(CGPoint(x: n.rtl ? -x - full + gap : x - gap, y: row * size * high - size * 0.16))
                x += wide
                widest = max(widest, x)
                n.steps.append((widest, (row + 1) * size * high))
            }
            if widest <= limit, row <= 2 { break }
            size *= widest > limit ? max(0.5, limit / widest * 0.99) : 0.88
        }
        n.padX = (small ? 26 : 34) * u; n.padY = (small ? 14 : 18) * u
        n.box.anchorPoint = .zero; n.box.isHidden = true
        n.text.anchorPoint = .zero
        // The tail hangs at the lower corner on the side of whoever speaks.
        let tail = CGMutablePath(), side = b.right ? -1.0 : 1.0
        func p(_ x: Double, _ y: Double) -> CGPoint { CGPoint(x: x * side * u, y: y * u) }
        tail.move(to: p(1, -34))
        tail.addQuadCurve(to: p(-15, -1), control: p(1, -8))
        tail.addQuadCurve(to: p(30, -4), control: p(10, 3))
        tail.closeSubpath()
        n.tail.path = tail
        n.rings.forEach(n.box.addSublayer)
        n.box.addSublayer(n.body); n.box.addSublayer(n.tail)
        if b.kind == .map, let place = b.place {
            let edge = 12 * u
            n.mapHeight = 236 * u
            // Exactly as wide as the finished bubble, so that the card is there from the first word.
            n.mapWidth = max(min(limit, 470 * u), n.steps.last!.width)
            let map = MapCard(place, n.mapWidth + n.padX * 2 - edge * 2, n.mapHeight - edge, u, l.scale)
            map.layer.position = CGPoint(x: edge, y: edge)
            n.box.addSublayer(map.layer)
            n.map = map
        }
        n.box.addSublayer(n.text)
        if b.kind == .typing {
            n.dots = (0..<3).map { _ in let d = CALayer(); d.bounds = CGRect(x: 0, y: 0, width: 20 * u, height: 20 * u); d.cornerRadius = 10 * u; n.text.addSublayer(d); return d }
        }
        for (i, w) in b.words.enumerated() {
            let v = WordVisual(w.text, size, l.face, scale: l.scale, icon: w.icon, light: .none, shadow: false)
            v.put(places[i].x, places[i].y)
            v.opacity = 0
            n.text.addSublayer(v.layer)
            n.words.append(v)
        }
        tint(n)
        return n
    }

    private func recolour(_ c: RGB) {
        colour = c
        let (h, s, _) = c.hsv
        paints.accent = c; paints.tint = RGB(h: h, s: min(s, 0.62), v: 0.27); paints.onTint = RGB(1, 1, 1).mixed(c, 0.10)
        nodes.values.forEach(tint)
    }

    private func tint(_ n: Node) {
        n.map?.paint(paints.accent, paints.tint, paints.onAccent)
        for d in n.dots { d.backgroundColor = (n.bubble.right ? paints.onAccent : paints.onTint).cg }
    }
}

/// A made-up little map with a pin on it. Everything is drawn here from the name of the place; nothing is looked up.
final class MapCard {
    let layer = CALayer()
    private let place: Places.Mention, w: Double, h: Double, u: Double, scale: Double, shadow = CAGradientLayer(), pin = CALayer(), tip: CGPoint

    init(_ place: Places.Mention, _ width: Double, _ height: Double, _ unit: Double, _ scale: Double) {
        self.place = place; w = width; h = height; u = unit; self.scale = scale
        tip = CGPoint(x: width * 0.5, y: height * 0.70)
        layer.anchorPoint = .zero
        layer.bounds = CGRect(x: 0, y: 0, width: w, height: h)
        shadow.type = .radial
        shadow.startPoint = CGPoint(x: 0.5, y: 0.5); shadow.endPoint = CGPoint(x: 1, y: 1)
        shadow.colors = [CGColor(gray: 0, alpha: 0.6), CGColor(gray: 0, alpha: 0)]
        shadow.bounds = CGRect(x: 0, y: 0, width: 48 * u, height: 18 * u)
        shadow.position = tip
        // The tip of the pin is the middle of its lower edge.
        pin.bounds = CGRect(x: 0, y: 0, width: 100 * u, height: 124 * u)
        pin.anchorPoint = CGPoint(x: 0.5, y: 120.0 / 124)
        layer.addSublayer(shadow); layer.addSublayer(pin)
    }

    /// The pin falls onto the map and bounces once.
    func update(_ age: Double) {
        let fall = limit((age - 0.12) / 0.30), after = max(0, age - 0.42)
        let up = (1 - fall * fall) * 150 * u + (after > 0 ? exp(-7 * after) * abs(sin(after * 11)) * 16 * u : 0), squash = after > 0 && after < 0.16 ? 0.10 * sin(after / 0.16 * .pi) : 0
        pin.position = CGPoint(x: tip.x, y: tip.y - up)
        pin.setAffineTransform(CGAffineTransform(scaleX: 1 + squash, y: 1 - squash))
        pin.opacity = Float(limit((age - 0.10) / 0.08))
        let near = 1 - limit(up / (150 * u))
        shadow.setAffineTransform(CGAffineTransform(scaleX: 0.5 + 0.5 * near, y: 0.5 + 0.5 * near))
        shadow.opacity = Float(near)
    }

    func paint(_ accent: RGB, _ tint: RGB, _ ink: RGB) {
        if let c = Canvas.make(Int((w * scale).rounded(.up)), Int((h * scale).rounded(.up))) { c.scaleBy(x: scale, y: scale); draw(c, accent, tint); layer.contents = c.makeImage() }
        guard let c = Canvas.make(Int((100 * u * scale).rounded(.up)), Int((124 * u * scale).rounded(.up))) else { return }
        c.scaleBy(x: scale * u, y: scale * u); c.translateBy(x: 50, y: 120)
        let k = 4.6
        c.saveGState()
        c.scaleBy(x: k, y: k)
        c.addPath(Outline.parse("M0 0 C-3 -5 -9 -9 -9 -15.6 A9 9 0 0 1 9 -15.6 C9 -9 3 -5 0 0 Z"))
        c.setFillColor(accent.cg); c.setStrokeColor(accent.mixed(RGB(1, 1, 1), 0.75).cg); c.setLineWidth(3 / k); c.setLineJoin(.round)
        c.drawPath(using: .fillStroke)
        c.restoreGState()
        let side = 11.4 * k / 24
        c.translateBy(x: -12 * side, y: -15.6 * k - 12 * side); c.scaleBy(x: side, y: side)
        IconShapes.draw(place.icon, c, ink.cg)
        pin.contents = c.makeImage()
    }

    /// Water stays bluish and parks greenish, with a hint of the album.
    private static func towards(_ hue: Double, _ to: Double) -> Double { (to + ((hue - to + 540).truncatingRemainder(dividingBy: 360) - 180) * 0.12 + 360).truncatingRemainder(dividingBy: 360) }

    private func draw(_ c: CGContext, _ accent: RGB, _ tint: RGB) {
        var dice = Dice(place.label.unicodeScalars.reduce(17) { ($0 &* 31 &+ Int($1.value)) & 0xFFFFFFF })
        let (hue, sat, _) = tint.hsv, all = CGRect(x: 0, y: 0, width: w, height: h)
        let land = RGB(h: hue, s: sat * 0.75, v: 0.17), street = RGB(h: hue, s: sat * 0.5, v: 0.30), main = RGB(h: hue, s: sat * 0.35, v: 0.44)
        let water = RGB(h: Self.towards(hue, 205), s: 0.55, v: 0.36), park = RGB(h: Self.towards(hue, 140), s: 0.42, v: 0.27)
        c.addPath(rounded(all, 24 * u)); c.clip()
        c.setFillColor(land.cg); c.fill(all)

        // Streets at an angle, with a gap here and there
        let big = hypot(w, h)
        c.saveGState()
        c.translateBy(x: w / 2, y: h / 2); c.rotate(by: (dice.roll() - 0.5) * 50 * .pi / 180); c.translateBy(x: -w / 2, y: -h / 2)
        c.setFillColor(park.cg)
        for _ in 0..<3 {
            let pw = (70 + dice.roll() * 90) * u, ph = (50 + dice.roll() * 60) * u
            c.addPath(rounded(CGRect(x: dice.roll() * w, y: dice.roll() * h, width: pw, height: ph), 12 * u)); c.fillPath()
        }
        func line(_ a: CGPoint, _ b: CGPoint) {
            let wide = dice.roll() < 0.2
            c.setStrokeColor((wide ? main : street).cg); c.setLineWidth((wide ? 7 : 3) * u)
            c.move(to: a); c.addLine(to: b); c.strokePath()
        }
        var x = w / 2 - big / 2, y = h / 2 - big / 2
        while x < w / 2 + big / 2 { line(CGPoint(x: x, y: h / 2 - big / 2), CGPoint(x: x, y: h / 2 + big / 2)); x += (34 + dice.roll() * 26) * u }
        while y < h / 2 + big / 2 { line(CGPoint(x: w / 2 - big / 2, y: y), CGPoint(x: w / 2 + big / 2, y: y)); y += (30 + dice.roll() * 24) * u }
        c.restoreGState()

        // The sea on one side, or a river through the middle
        let coast = ["wave", "sun", "boat", "bridge"].contains(place.icon) || dice.roll() < 0.3, at = coast ? w * (0.74 + 0.08 * dice.roll()) : w * (0.18 + 0.12 * dice.roll()), sway = 34 * u
        let shore = CGMutablePath()
        shore.move(to: CGPoint(x: at + sway, y: -10))
        shore.addCurve(to: CGPoint(x: at - sway, y: h + 10), control1: CGPoint(x: at - sway * 2, y: h * 0.3), control2: CGPoint(x: at + sway * 2.4, y: h * 0.6))
        if coast {
            shore.addLine(to: CGPoint(x: w + 10, y: h + 10)); shore.addLine(to: CGPoint(x: w + 10, y: -10)); shore.closeSubpath()
            c.setFillColor(water.cg); c.setStrokeColor(water.mixed(RGB(1, 1, 1), 0.22).cg); c.setLineWidth(3 * u)
            c.addPath(shore); c.drawPath(using: .fillStroke)
        } else {
            c.setStrokeColor(water.cg); c.setLineWidth(30 * u); c.addPath(shore); c.strokePath()
            c.setStrokeColor(main.cg); c.setLineWidth(7 * u); c.move(to: CGPoint(x: 0, y: h * 0.62)); c.addLine(to: CGPoint(x: at + 60 * u, y: h * 0.54)); c.strokePath()
        }

        // The way there
        c.move(to: CGPoint(x: -6, y: h * (0.2 + 0.3 * dice.roll())))
        c.addCurve(to: tip, control1: CGPoint(x: w * 0.18, y: h * 0.05), control2: CGPoint(x: w * 0.26, y: h * 1.02))
        c.setStrokeColor(accent.cg(0.9)); c.setLineWidth(5 * u); c.setLineCap(.round); c.setLineDash(phase: 0, lengths: [2 * u, 13 * u]); c.strokePath()

        let words = NSAttributedString(string: place.label, attributes: [.font: NSFont.systemFont(ofSize: 25 * u, weight: .semibold), .foregroundColor: NSColor.white])
        var text = CTLineCreateWithAttributedString(words), wide = CTLineGetTypographicBounds(text, nil, nil, nil)
        if wide > w * 0.7 {
            text = CTLineCreateTruncatedLine(text, w * 0.7, .end, CTLineCreateWithAttributedString(NSAttributedString(string: "\u{2026}", attributes: words.attributes(at: 0, effectiveRange: nil)))) ?? text
            wide = CTLineGetTypographicBounds(text, nil, nil, nil)
        }
        let lh = 40 * u, lw = wide + 30 * u, top = h - lh - 9 * u
        c.setFillColor(RGB(8 / 255, 7 / 255, 12 / 255).cg(0.78)); c.addPath(rounded(CGRect(x: (w - lw) / 2, y: top, width: lw, height: lh), lh / 2)); c.fillPath()
        c.translateBy(x: (w - wide) / 2, y: top + lh / 2 + 9 * u); c.scaleBy(x: 1, y: -1)
        c.textMatrix = .identity; c.textPosition = .zero
        CTLineDraw(text, c)
    }
}
