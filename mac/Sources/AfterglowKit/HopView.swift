import AppKit

/// The picture between two songs of the DJ: the next cover and its title, in one of six movements. It lies over the lyrics and lets every
/// click through. Nothing in it flashes.
final class HopView: NSView {
    private static let coming = 0.45, least = 0.9, going = 1.0
    private var scene: CALayer?, cover: CALayer?, name: CATextLayer?, by: CATextLayer?, back: CALayer?, side: CGFloat = 0
    private var began = 0.0, turn = 0, kind = HopKind.glide, curtains: [(layer: CALayer, home: CGFloat)] = []

    override init(frame: NSRect) { super.init(frame: frame); wantsLayer = true; autoresizingMask = [.width, .height]; setAccessibilityElement(false) }
    required init?(coder: NSCoder) { fatalError() }
    override func hitTest(_ point: NSPoint) -> NSView? { nil }

    func show(_ s: Deck.Scene) {
        switch s {
        case .begin(let kind, let title, let artist, let art, let old): begin(kind, title, artist, art, old)
        case .land(let title, let artist, let art): land(title, artist, art)
        case .cancel: fade(0, 0.3)
        }
    }

    private var middle: CGPoint { CGPoint(x: bounds.midX, y: bounds.midY + bounds.height * 0.06) }
    private var scale: CGFloat { window?.backingScaleFactor ?? 2 }

    /// Stays at its last value until the layer goes.
    private func move(_ l: CALayer, _ path: String, _ from: Any, _ to: Any, _ seconds: Double, delay: Double = 0, forever: Bool = false, ease: CAMediaTimingFunctionName = .easeInEaseOut) {
        let a = CABasicAnimation(keyPath: path)
        a.fromValue = from; a.toValue = to; a.duration = seconds; a.beginTime = CACurrentMediaTime() + delay
        a.timingFunction = CAMediaTimingFunction(name: ease)
        a.fillMode = .both; a.isRemovedOnCompletion = false
        if forever { a.repeatCount = .infinity }
        l.add(a, forKey: path)
    }

    /// Slowly there and slowly away again, over and over.
    private func breathe(_ l: CALayer, _ top: Double, _ seconds: Double, delay: Double) {
        let a = CAKeyframeAnimation(keyPath: "opacity")
        a.values = [0, top, top * 0.7, 0]; a.keyTimes = [0, 0.3, 0.7, 1]; a.duration = seconds; a.beginTime = CACurrentMediaTime() + delay
        a.fillMode = .both; a.isRemovedOnCompletion = false; a.repeatCount = .infinity
        l.opacity = 0
        l.add(a, forKey: "opacity")
    }

    private func text(_ s: String, _ size: CGFloat, _ weight: NSFont.Weight, _ alpha: CGFloat, y: CGFloat) -> CATextLayer {
        let t = CATextLayer()
        t.contentsScale = scale; t.alignmentMode = .center; t.truncationMode = .end
        t.frame = CGRect(x: bounds.width * 0.1, y: y, width: bounds.width * 0.8, height: size * 1.35)
        write(t, s, size, weight, alpha)
        return t
    }
    private func write(_ t: CATextLayer, _ s: String, _ size: CGFloat, _ weight: NSFont.Weight, _ alpha: CGFloat) {
        t.string = NSAttributedString(string: s, attributes: [.font: NSFont.systemFont(ofSize: size, weight: weight), .foregroundColor: NSColor(white: 1, alpha: alpha)])
    }
    private var nameSize: CGFloat { max(16, bounds.height * 0.042) }

    private func begin(_ wanted: HopKind, _ title: String?, _ artist: String, _ art: CGImage?, _ old: CGImage?) {
        if bounds.width < 10 { return }
        turn += 1
        scene?.removeFromSuperlayer()
        curtains = []
        began = Player.now()
        let calm = NSWorkspace.shared.accessibilityDisplayShouldReduceMotion
        kind = calm ? .glide : wanted
        side = min(bounds.width, bounds.height) * 0.34
        let pair = Player.shared.shown.current, all = CALayer(), back = CALayer(), cover = CALayer()
        CATransaction.begin(); CATransaction.setDisableActions(true)
        defer { CATransaction.commit() }
        all.frame = bounds; all.masksToBounds = true
        all.backgroundColor = CGColor(srgbRed: 0.03, green: 0.028, blue: 0.045, alpha: 0.72)
        back.frame = bounds
        cover.bounds = CGRect(x: 0, y: 0, width: side, height: side); cover.position = middle
        cover.cornerRadius = side * 0.05; cover.masksToBounds = true; cover.contentsGravity = .resizeAspectFill
        cover.backgroundColor = pair.a.mixed(RGB(0, 0, 0), 0.6).tint(1)
        cover.contents = art
        let name = text(title ?? "Next song", nameSize, .bold, 1, y: middle.y - side / 2 - nameSize * 2.3), by = text(artist, nameSize * 0.62, .regular, 0.75, y: middle.y - side / 2 - nameSize * 3.35)
        [back, cover, name, by].forEach(all.addSublayer)
        layer?.addSublayer(all)
        (scene, self.back, self.cover, self.name, self.by) = (all, back, cover, name, by)
        move(all, "opacity", 0, 1, Self.coming)
        move(name, "opacity", 0, 1, 0.5, delay: 0.25)
        move(by, "opacity", 0, 1, 0.5, delay: 0.35)

        switch kind {
        case .starJump: stars(back, pair); move(cover, "transform.scale", 0.55, 1, 0.9, ease: .easeOut)
        case .ripples: ripples(back, pair); move(cover, "transform.scale", 0.9, 1, 0.9, ease: .easeOut)
        case .curtain: curtain(back, pair); move(cover, "opacity", 0, 1, 0.5, delay: 0.3)
        case .turntable: record(back, cover, pair)
        case .mosaic: mosaic(back, cover, art, pair)
        case .auto, .glide:
            if calm { break }
            let away = bounds.width / 2 + side
            if let old {
                let last = CALayer()
                last.bounds = cover.bounds; last.position = middle; last.cornerRadius = cover.cornerRadius; last.masksToBounds = true; last.contentsGravity = .resizeAspectFill; last.contents = old
                back.addSublayer(last)
                move(last, "position.x", middle.x, middle.x - away, 0.9, ease: .easeIn)
            }
            move(cover, "position.x", middle.x + away, middle.x, 0.95, delay: 0.1, ease: .easeOut)
        }
    }

    /// Thin lines that fly outwards, like stars beside a fast ship.
    private func stars(_ back: CALayer, _ pair: ColourPair) {
        let reach = hypot(bounds.width, bounds.height) / 2
        for k in 0..<3 {
            let l = CAShapeLayer(), path = CGMutablePath()
            for _ in 0..<46 {
                let a = CGFloat.random(in: 0..<(2 * .pi)), r = reach * CGFloat.random(in: 0.12...0.6), long = reach * CGFloat.random(in: 0.03...0.1)
                path.move(to: CGPoint(x: cos(a) * r, y: sin(a) * r)); path.addLine(to: CGPoint(x: cos(a) * (r + long), y: sin(a) * (r + long)))
            }
            l.path = path; l.position = middle; l.lineWidth = 1.3; l.lineCap = .round; l.fillColor = nil
            l.strokeColor = (k == 1 ? pair.b.forText : k == 0 ? pair.a.forText : RGB(1, 1, 1)).tint(1)
            back.addSublayer(l)
            move(l, "transform.scale", 0.25, 2.6, 2.1, delay: Double(k) * 0.7, forever: true, ease: .easeIn)
            breathe(l, 0.75, 2.1, delay: Double(k) * 0.7)
        }
    }

    private func ripples(_ back: CALayer, _ pair: ColourPair) {
        for k in 0..<4 {
            let l = CAShapeLayer(), r = side * 0.72
            l.path = CGPath(ellipseIn: CGRect(x: -r, y: -r, width: 2 * r, height: 2 * r), transform: nil)
            l.position = middle; l.fillColor = nil; l.lineWidth = 3
            l.strokeColor = (k % 2 == 0 ? pair.a : pair.b).forText.tint(1)
            back.addSublayer(l)
            move(l, "transform.scale", 0.7, 2.8, 3.2, delay: Double(k) * 0.8, forever: true, ease: .easeOut)
            breathe(l, 0.6, 3.2, delay: Double(k) * 0.8)
        }
    }

    /// Two curtains of light that close, and open again on the next song.
    private func curtain(_ back: CALayer, _ pair: ColourPair) {
        let w = bounds.width / 2 + 2
        for left in [true, false] {
            let l = CAGradientLayer(), colour = left ? pair.a : pair.b, folds = 9
            l.bounds = CGRect(x: 0, y: 0, width: w, height: bounds.height)
            l.startPoint = CGPoint(x: 0, y: 0.5); l.endPoint = CGPoint(x: 1, y: 0.5)
            l.colors = (0..<folds).map { colour.mixed(RGB(0, 0, 0), $0 % 2 == 0 ? 0.72 : 0.45).tint(0.92) }
            let home = left ? w / 2 : bounds.width - w / 2, away = left ? -w / 2 : bounds.width + w / 2
            l.position = CGPoint(x: home, y: bounds.midY)
            back.addSublayer(l)
            curtains.append((l, away))
            move(l, "position.x", away, home, 0.6, ease: .easeOut)
        }
    }

    private func record(_ back: CALayer, _ cover: CALayer, _ pair: ColourPair) {
        let disc = CAShapeLayer(), r = side * 0.78
        disc.path = CGPath(ellipseIn: CGRect(x: -r, y: -r, width: 2 * r, height: 2 * r), transform: nil)
        disc.position = middle; disc.fillColor = CGColor(srgbRed: 0.045, green: 0.043, blue: 0.055, alpha: 1)
        disc.strokeColor = pair.a.forText.tint(0.5); disc.lineWidth = 2
        for k in 1..<7 {
            let g = CAShapeLayer(), q = side / 2 + (r - side / 2) * CGFloat(k) / 7
            g.path = CGPath(ellipseIn: CGRect(x: -q, y: -q, width: 2 * q, height: 2 * q), transform: nil)
            g.fillColor = nil; g.strokeColor = CGColor(gray: 1, alpha: 0.09); g.lineWidth = 1
            disc.addSublayer(g)
        }
        // A shine, by which the turning can be seen
        let shine = CAShapeLayer(), p = CGMutablePath()
        for a in [CGFloat.pi / 4, 5 * .pi / 4] { p.move(to: .zero); p.addArc(center: .zero, radius: r * 0.98, startAngle: a - 0.16, endAngle: a + 0.16, clockwise: false); p.closeSubpath() }
        shine.path = p; shine.fillColor = CGColor(gray: 1, alpha: 0.07)
        disc.addSublayer(shine)
        back.addSublayer(disc)
        cover.cornerRadius = side / 2
        for l in [disc as CALayer, cover] { move(l, "transform.rotation.z", 0, -2 * CGFloat.pi, 5, forever: true, ease: .linear) }
        move(disc, "transform.scale", 0.8, 1, 0.7, ease: .easeOut)
    }

    /// The cover puts itself together from its pieces.
    private func mosaic(_ back: CALayer, _ cover: CALayer, _ art: CGImage?, _ pair: ColourPair) {
        let n = 6, w = side / CGFloat(n)
        cover.isHidden = art != nil
        guard let art else { move(cover, "transform.scale", 0.7, 1, 0.8, ease: .easeOut); return }
        let pw = art.width / n, ph = art.height / n
        for x in 0..<n {
            for y in 0..<n {
                guard let piece = art.cropping(to: CGRect(x: x * pw, y: y * ph, width: pw, height: ph)) else { continue }
                let l = CALayer(), home = CGPoint(x: middle.x - side / 2 + (CGFloat(x) + 0.5) * w, y: middle.y + side / 2 - (CGFloat(y) + 0.5) * w)
                l.bounds = CGRect(x: 0, y: 0, width: w + 0.6, height: w + 0.6); l.position = home; l.contents = piece; l.contentsGravity = .resize
                back.addSublayer(l)
                let a = CGFloat.random(in: 0..<(2 * .pi)), far = side * CGFloat.random(in: 0.6...1.8), delay = Double.random(in: 0...0.35)
                move(l, "position", NSValue(point: CGPoint(x: home.x + cos(a) * far, y: home.y + sin(a) * far)), NSValue(point: home), 0.75, delay: delay, ease: .easeOut)
                move(l, "opacity", 0, 1, 0.4, delay: delay)
            }
        }
    }

    private func land(_ title: String, _ artist: String, _ art: CGImage?) {
        guard scene != nil else { return }
        CATransaction.begin(); CATransaction.setDisableActions(true)
        if let name { write(name, title, nameSize, .bold, 1) }
        if let by { write(by, artist, nameSize * 0.62, .regular, 0.75) }
        if let cover, cover.contents == nil { cover.contents = art }
        CATransaction.commit()
        fade(max(0, began + Self.least - Player.now()), Self.going)
    }

    private func fade(_ delay: Double, _ seconds: Double) {
        guard let scene else { return }
        turn += 1
        let mine = turn
        if kind == .curtain { for c in curtains { move(c.layer, "position.x", c.layer.position.x, c.home, seconds * 0.9, delay: delay, ease: .easeIn) } }
        // From where it is now, in case it is still coming
        let now = scene.presentation()?.opacity ?? 1
        DispatchQueue.main.asyncAfter(deadline: .now() + delay) { [weak self] in
            guard let self, mine == self.turn else { return }
            self.move(scene, "opacity", delay > 0 ? 1 : now, 0, seconds)
            DispatchQueue.main.asyncAfter(deadline: .now() + seconds) { [weak self] in
                scene.removeFromSuperlayer()
                if let self, mine == self.turn { (self.scene, self.cover, self.name, self.by, self.back) = (nil, nil, nil, nil, nil); self.curtains = [] }
            }
        }
    }
}
