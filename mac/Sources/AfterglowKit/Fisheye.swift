import AppKit
import Metal

/// The turns of the Fisheye wheel: one word each, or a short phrase where the words come too quickly to follow one by one.
final class WheelPlan {
    /// A turn lasts at least this long, if the words stay short enough together.
    static let shortest = 0.28
    private static let maxChars = 15
    /// A pause this long clears the screen.
    private static let sectionGap = 4.0

    struct Turn { var text: String, start: Double, end: Double, icon: String? }
    private(set) var turns: [Turn] = []
    private var sections: [Range<Int>] = []

    init(_ lyrics: LyricsTimeline) {
        for line in lyrics.lines {
            var open: Turn?
            for w in line.words {
                let gap = w.spaceBefore ? " " : ""
                if var o = open, w.start - o.start < Self.shortest, o.text.count + gap.count + w.text.count <= Self.maxChars {
                    o.text += gap + w.text; o.end = w.end; o.icon = w.icon ?? o.icon
                    open = o
                } else {
                    if let o = open { turns.append(o) }
                    open = Turn(text: w.text, start: w.start, end: w.end, icon: w.icon)
                }
            }
            guard let o = open else { continue }
            // A quick last word joins the turn before it rather than flashing by when the next line starts.
            if let l = turns.last, line.end - o.start < Self.shortest, o.start - l.start < 1, o.start > line.words[0].start, l.text.count + 1 + o.text.count <= Self.maxChars {
                turns[turns.count - 1] = Turn(text: l.text + " " + o.text, start: l.start, end: o.end, icon: o.icon ?? l.icon)
            } else { turns.append(o) }
        }
        var from = 0
        for i in 1...max(1, turns.count) where i == turns.count || turns[i].start - turns[i - 1].end > Self.sectionGap { sections.append(from..<i); from = i }
    }

    func section(_ i: Int) -> Range<Int> { sections.first { i < $0.upperBound }! }
    /// The last turn that has started.
    func index(_ t: Double) -> Int? { lastStart(turns.count, t) { turns[$0].start } }
}

/// The Fisheye style: three words stacked as if on a curved lens. Each word is a picture stretched over a small net
/// whose points are bent anew for every frame, so the graphics chip does the drawing.
final class FisheyeScene: LyricScene {
    private static let columns = 24, rows = 5, samples = 4
    /// How long the camera shutter seems to be open, which gives the motion blur.
    private static let shutter = 0.026, stay = 0.9, clearTime = 0.5, bulge = 0.32, middle = 0.18

    private final class Node {
        let art: WordArt, icon: String?, side: Double, tilt: Double
        var colour: RGB?, face: MTLTexture?, lit: MTLTexture?, place = CGRect.null, opacity = 0.0
        init(_ art: WordArt, _ icon: String?, _ side: Double, _ tilt: Double) { self.art = art; self.icon = icon; self.side = side; self.tilt = tilt }
    }
    /// Where one word is on the wheel, before the lens bends it.
    private struct Pose { var y = 0.0, scale = 1.0, alpha = 1.0, lit = 1.0, tilt = 0.0 }

    private let plan: WheelPlan, l: StageLayout, range: Range<Int>, size: Double, gpu = Gpu.shared, sheet: CAMetalLayer?
    private var nodes: [Int: Node] = [:]
    private static let corners: (buffer: MTLBuffer, count: Int)? = {
        var all: [UInt16] = []
        for r in 0..<rows { for c in 0..<columns { let a = UInt16(r * (columns + 1) + c), d = a + UInt16(columns) + 1; all += [a, d, a + 1, a + 1, d, d + 1] } }
        return Gpu.shared?.device.makeBuffer(bytes: all, length: all.count * 2, options: .storageModeShared).map { ($0, all.count) }
    }()

    init(_ plan: WheelPlan, _ index: Int, _ layout: StageLayout) {
        self.plan = plan; l = layout; range = plan.section(index)
        size = min(270 * layout.unit * layout.textSize, layout.free.height * 0.31)
        sheet = gpu?.layer(solid: false)
        super.init(layout)
        if let sheet {
            sheet.frame = layer.bounds
            sheet.contentsScale = layout.scale
            sheet.drawableSize = CGSize(width: (layout.width * layout.scale).rounded(), height: (layout.height * layout.scale).rounded())
            layer.addSublayer(sheet)
        }
    }

    static func end(_ plan: WheelPlan, _ i: Int) -> Double { plan.turns[plan.section(i).upperBound - 1].end + stay + clearTime }
    override var shown: [(index: Int, place: CGRect, opacity: Double)] { nodes.filter { $0.value.opacity > 0.02 && !$0.value.place.isNull }.map { ($0, $1.place, $1.opacity) } }

    override func update(_ m: Moment) {
        let t = m.t, index = min(max(plan.index(t) ?? 0, range.lowerBound), range.upperBound - 1)
        let first = max(range.lowerBound, index - 2), last = min(range.upperBound - 1, index + 2)
        var spare = true
        for i in nodes.keys where i < first || i > last { nodes[i] = nil }
        for i in first...last {
            if nodes[i] == nil { nodes[i] = build(i); spare = false }
            // The word after the next can't be seen yet, so its two pictures are made in frames of their own.
            if i <= index + 1 || !m.drawing { while paint(nodes[i]!, m.colour) {} } else if spare { spare = !paint(nodes[i]!, m.colour) }
        }
        let age = t - plan.turns[index].start
        // The next turn waits for this one, so very quick turns run faster.
        let quick = index + 1 < range.upperBound ? max(1, WheelPlan.shortest / max(0.03, plan.turns[index + 1].start - plan.turns[index].start)) : 1
        let fade = 1 - smooth((t - plan.turns[range.upperBound - 1].end - Self.stay) / Self.clearTime)
        // While the wheel turns, each word is drawn a few times along its way, like a photo of something moving.
        let samples = abs(Self.roll((age + 0.004) * quick) - Self.roll((age - Self.shutter) * quick)) > 0.02 ? Self.samples : 1
        var sheets: [(points: [Four], texture: MTLTexture, alpha: Double)] = []
        for i in first...last {
            let node = nodes[i]!
            node.place = .null; node.opacity = 0
            for k in (0..<samples).reversed() {
                let a = max(0, age - Self.shutter * Double(k) / Double(Self.samples)) * quick, p = Self.roll(a)
                let pose = Self.between(place(i, index - 1), place(i, index), p), stretch = sin(.pi * limit(a / 0.17))
                // The furthest back is solid and each one above it counts for less, which adds up to an even mix.
                let share = 1 / Double(samples - k), alpha = pose.alpha * fade
                if k == 0 { node.opacity = alpha }
                if alpha * share <= 0.004 { continue }
                let points = bend(node, pose, p, index, stretch)
                if pose.lit < 0.995, let f = node.face { sheets.append((points, f, alpha * share)) }
                if pose.lit > 0.004, let f = node.lit { sheets.append((points, f, alpha * pose.lit * share)) }
            }
        }
        guard let gpu, let sheet, let corners = Self.corners, let drawable = sheet.nextDrawable(), let buffer = gpu.queue.makeCommandBuffer(), let brush = gpu.pass(buffer, drawable.texture) else { return }
        for s in sheets { brush.net(s.points, corners.buffer, corners.count, s.texture, s.alpha) }
        brush.end()
        buffer.present(drawable)
        buffer.commit()
    }

    /// A turn of the wheel: quick, a little too far, and back.
    private static func roll(_ a: Double) -> Double { a <= 0 ? 0 : a > 0.7 ? 1 : 1 - exp(-13 * a) * (cos(15 * a) + 13.0 / 15 * sin(15 * a)) }
    private func half(_ i: Int) -> Double { (nodes[i].map { Double($0.art.box.height) } ?? size * 1.2) / 2 }

    /// Where word i belongs while word `current` is in the middle.
    private func place(_ i: Int, _ current: Int) -> Pose {
        let step = i - current
        if step == 0 { return Pose() }
        let n = nodes[i]!, small = half(i) * n.side, high = Double(l.free.height)
        // The lens pushes outwards and the wheel swings a little too far, and neither may reach the clock.
        let away = min(half(current) * (1 + Self.bulge * 0.7) + small * 1.05 + 12 * l.unit, (high * 0.5 - 6 * l.unit) / 1.26 - small * 1.15), way = Double(step.signum())
        if abs(step) == 1 { return Pose(y: way * away, scale: n.side, alpha: way < 0 ? 0.72 : 0.5, lit: 0, tilt: n.tilt * way) }
        return Pose(y: way * (away + small * 0.5), scale: n.side * 0.7, alpha: 0, lit: 0, tilt: n.tilt * way * 2)
    }

    private static func between(_ a: Pose, _ b: Pose, _ p: Double) -> Pose {
        let q = limit(p)
        return Pose(y: mix(a.y, b.y, p), scale: mix(a.scale, b.scale, p), alpha: mix(a.alpha, b.alpha, b.alpha == 0 ? min(1, q * 1.8) : q), lit: mix(a.lit, b.lit, q), tilt: mix(a.tilt, b.tilt, p))
    }

    /// Half the width over which the lens curves: that of the middle word, so that even "I" bulges.
    private func lens(_ current: Int) -> Double { limit((nodes[current]?.art.width ?? size * 2.4) * 0.56, size * 0.75, l.width * 0.5) }

    private func bend(_ node: Node, _ pose: Pose, _ p: Double, _ index: Int, _ stretch: Double) -> [Four] {
        let art = node.art, tall = Double(l.free.height) * 0.5
        // Further from the middle the lens is narrower, so the small words arch as clearly as the large one bulges.
        let lens = mix(self.lens(index - 1), self.lens(index), limit(p)) * (1 - 0.5 * min(1, abs(pose.y) / tall))
        let w = (art.width + art.edge * 2) * pose.scale * (1 - 0.10 * stretch), h = (art.height + art.edge * 2) * pose.scale * (1 + 0.30 * stretch)
        // The box is not quite in the middle of its picture.
        let lift = (art.height / 2 - art.middle) * pose.scale, c = cos(pose.tilt), s = sin(pose.tilt), midX = Double(l.free.midX), midY = Double(l.free.minY) + tall, inner = art.edge * pose.scale
        var points: [Four] = []
        points.reserveCapacity((Self.columns + 1) * (Self.rows + 1))
        var left = Double.infinity, right = -left, top = left, bottom = -left
        for r in 0...Self.rows {
            for k in 0...Self.columns {
                let u = Double(k) / Double(Self.columns), v = Double(r) / Double(Self.rows), fx = (u - 0.5) * w, fy = (v - 0.5) * h + lift
                let x = fx * c - fy * s, y = fx * s + fy * c + pose.y, nx = x / lens, ny = y / tall, curve = (1 - nx * nx) / (1 + 0.6 * nx * nx)
                // Sideways the middle of the lens magnifies; towards the top and bottom everything gets narrower and flatter.
                let bx = x * (1 + Self.middle * curve) * (1 - 0.20 * ny * ny) + midX, by = y * (1 + Self.bulge * curve) * (1 - 0.10 * ny * ny) + midY
                points.append(Four(bx / l.width * 2 - 1, 1 - by / l.height * 2, u, v))
                // What the eye sees ends at the box, not at the soft edge around it
                if abs(fx) > w / 2 - inner || abs(fy - lift) > h / 2 - inner { continue }
                left = min(left, bx); right = max(right, bx); top = min(top, by); bottom = max(bottom, by)
            }
        }
        if left < right { node.place = node.place.union(CGRect(x: left, y: top, width: right - left, height: bottom - top)) }
        return points
    }

    private func build(_ i: Int) -> Node {
        let turn = plan.turns[i]
        // A trial word tells how much a long one has to shrink. The lens widens the middle a little too.
        let em = WordArt.measure(l.face, turn.text, picture: turn.icon != nil), room = min(Double(l.free.width), l.width * 0.9), size = min(self.size, room / (em * 1.10))
        return Node(WordArt(turn.text, size, l.face, picture: turn.icon != nil), turn.icon, min(self.size * 0.40, room * 0.72 / em) / size, (i % 2 == 0 ? 1 : -1) * 0.055)
    }

    /// Draws one picture that is missing or out of date; false if there was nothing to do.
    private func paint(_ n: Node, _ colour: RGB) -> Bool {
        guard let gpu else { return false }
        if n.colour != colour { n.colour = colour; n.face = nil; n.lit = nil }
        if n.face != nil, n.lit != nil { return false }
        let lit = n.face != nil
        let image = n.art.image(min(l.scale, 2)) { c in
            if lit { n.art.lit(c, colour) } else { n.art.face(c, colour) }
            if let icon = n.icon, let p = IconArt.get(icon, colour) { Canvas.put(p, n.art.pictureBox, c) }
        }
        let texture = image.flatMap { gpu.texture($0) } ?? gpu.black
        if lit { n.lit = texture } else { n.face = texture }
        return true
    }
}
