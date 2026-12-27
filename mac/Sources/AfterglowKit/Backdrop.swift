import AppKit
import CoreImage
import Metal

/// Everything behind the words, drawn by the graphics chip: the picture with its colour filter and the darkness behind the words, specks of
/// light that drift over it, and the round visualizer. A new picture is made ready elsewhere and then fades in over the old one.
final class Backdrop {
    /// What one frame needs to know.
    struct Frame {
        var look: Look, background: Background, colours: ColourPair
        var art: CGImage?
        /// The words are going to be here, measured in points from the top left.
        var words = CGRect.zero
        var dt = 0.0, bass = 0.0
        /// The loudness of each note for the visualizer.
        var levels: [Double] = []
        /// Where the visualizer is when the person has not moved it, as a share of the screen.
        var ringHome = CGPoint(x: 0.5, y: 0.57), ring = 0.0
        /// No words will be on it.
        var alone = false
        var playing = true
    }
    private struct Want: Equatable { var background = Background.black, body: SpaceBody?, angle: SpaceAngle?, photo: String?, art: ObjectIdentifier?, alone = false, size = CGSize.zero, scale = 0.0 }

    static let fadeTime = 1.3
    let layer: CAMetalLayer
    /// Something has been loaded, so a frame is needed even while the music is paused.
    var ready: () -> Void = {}
    private let gpu: Gpu, loader = DispatchQueue(label: "afterglow.pictures", qos: .userInitiated)
    private var size = CGSize.zero, scale = 1.0, want = Want(), now: SkyScene?, old: SkyScene?, fade = 1.0, loading = false, drawn = -Double.infinity
    private var turn = 0.0, drift = 0.0, turning = 0.0, drifting = 0.0, beating = 0.0, sway = 0.0
    private var first: MTLTexture?, second: MTLTexture?, aid: MTLTexture?, soft: (CGImage, CGImage)?
    private let specks = Specks(), ring = SoundRing()

    init?(_ gpu: Gpu? = .shared) {
        guard let gpu else { return nil }
        self.gpu = gpu
        layer = gpu.layer(solid: true)
        layer.contentsGravity = .resize
        ring.ready = { [weak self] in self?.ready() }
    }

    /// Something is still changing, even while the music is paused.
    var busy: Bool { loading || fade < 1 || now?.lively == true }
    /// There is a picture, so the words need lighter colours.
    var onPicture: Bool { want.background != .black }
    var scene: SkyScene? { now }
    func planet(at share: CGPoint) -> SpaceBody? { (now as? SolarScene)?.planet(at: share) }

    func resize(_ size: CGSize, _ scale: Double) {
        if size == self.size, scale == self.scale { return }
        self.size = size; self.scale = scale
        layer.frame = CGRect(origin: .zero, size: size)
        let k = pixels(2560)
        layer.drawableSize = CGSize(width: k.0, height: k.1)
    }
    /// Fine enough for soft pictures, and not more than needed on the largest screens
    private func pixels(_ most: Double) -> (Int, Int) {
        let k = min(scale, most / max(1, max(size.width, size.height)))
        return (max(1, Int((size.width * k).rounded())), max(1, Int((size.height * k).rounded())))
    }

    /// The cover, small and soft; stretched over the screen nobody can tell.
    static func blurred(_ image: CGImage) -> CGImage? {
        let small = CIImage(cgImage: image).transformed(by: CGAffineTransform(scaleX: 200 / CGFloat(image.width), y: 200 / CGFloat(image.height)))
        let soft = small.clampedToExtent().applyingGaussianBlur(sigma: 9).cropped(to: CGRect(x: 0, y: 0, width: 200, height: 200))
        return painter.createCGImage(soft, from: soft.extent)
    }
    private static let painter = CIContext(options: [.cacheIntermediates: false])

    // ---- choosing ----

    private func choose(_ f: Frame) {
        let l = f.look
        var w = Want(background: f.background, alone: f.alone, size: size, scale: scale)
        switch f.background {
        case .space: w.body = l.space; w.angle = l.space.isPlanet ? l.angle : nil
        case .photo: w.photo = l.photo ?? ""
        case .albumArt, .blurredArt: w.art = f.art.map { ObjectIdentifier($0) }
        case .black: break
        }
        if w == want { return }
        want = w
        loading = true
        let size = self.size, scale = self.scale, art = f.art
        loader.async { [weak self] in
            var made: SkyScene?
            // Someone who clicks through the planets only waits for the last one.
            var still = true
            DispatchQueue.main.sync { still = self?.want == w }
            if !still { return }
            switch w.background {
            case .space:
                switch w.body! {
                case .solarSystem: made = SolarScene(size, scale)
                case .stars, .shootingStars: made = StarScene(shooting: w.body == .shootingStars, size, scale)
                case .milkyWay: made = PictureScene("milkyway", photo: false, size, scale)
                case .nebula: made = PictureScene("nebula", photo: false, size, scale)
                default: made = PlanetScene(w.body!, w.angle ?? .horizon, size, scale)
                }
            case .photo: made = w.photo!.isEmpty ? nil : PictureScene(w.photo!, photo: true, size, scale)
            case .albumArt, .blurredArt: if let art, let soft = Self.blurred(art) { made = PictureScene(cover: art, soft: soft, sharp: w.background == .albumArt, alone: w.alone, size, scale) }
            case .black: break
            }
            DispatchQueue.main.async {
                guard let self, self.want == w else { return }              // something else was chosen meanwhile
                self.loading = false
                self.old = self.now; self.now = made; self.fade = 0
                made?.born = (self.turn, self.drift)
                self.ready()
            }
        }
    }

    /// Gets the picture ready while the cover page hides it.
    func prepare(_ f: Frame) {
        guard size.width > 0 else { return }
        choose(f)
        old = nil; fade = 1; drawn = -Double.infinity
    }

    /// The album cover is there, so that the one on the cover page can melt into it.
    var coverReady: Bool { want.background == .albumArt && now?.plain == true }
    var swayNow: (zoom: Double, x: Double, y: Double) { PictureScene.sway(sway, size) }

    // ---- drawing ----

    /// The chosen picture is there.
    var loaded: Bool { !loading }

    /// Moves everything on by the time since the last frame.
    func move(_ f: Frame) {
        choose(f)
        let l = f.look, dt = f.dt
        func toward(_ x: inout Double, _ on: Bool) { x += ((on ? 1 : 0) - x) * (1 - exp(-dt / 0.8)) }
        toward(&turning, l.motion == .slowSpin || l.motion == .beatPulse); toward(&drifting, l.motion == .slowDrift); toward(&beating, l.motion == .beatPulse)
        if f.playing { turn += dt * (turning + 0.25 * drifting); drift += dt * drifting; sway += dt }
        if fade < 1 { fade = min(1, fade + dt / Self.fadeTime); if fade >= 1 { old = nil } }
        gone += dt
        if l.specks != .off, onPicture { specks.update(size, l.specks, dt, f.bass) }
        if f.ring > 0 { ring.update(f, size, dt) }

    }

    /// Moves everything on and draws it, unless the last picture is new enough. `still`: draws this one in any case.
    func update(_ f: Frame, still: Bool = false) {
        guard size.width > 0 else { return }
        move(f)
        let l = f.look, space = f.background == .space || f.background == .photo
        // Slow things look the same with half as many pictures, and the Mac stays cool.
        let time = Player.now(), lively = fade < 1 || f.ring > 0 || space && l.motion == .beatPulse || now?.lively == true || l.specks == .heavy
        if !still, time - drawn < (lively ? 1 / 75.0 : 1 / 34.0) { return }
        drawn = time
        guard let drawable = layer.nextDrawable(), let buffer = gpu.queue.makeCommandBuffer() else { return }
        draw(f, buffer, drawable.texture, gone)
        gone = 0
        buffer.present(drawable)
        buffer.commit()
    }
    private var gone = 0.0

    /// The same picture as an image, for the checks.
    func image(_ f: Frame, width: Int = 1280) -> CGImage? {
        let k = Double(width) / size.width
        guard let t = gpu.target(width, Int(size.height * k)), let b = gpu.queue.makeCommandBuffer() else { return nil }
        draw(f, b, t, 0)
        b.commit(); b.waitUntilCompleted()
        return gpu.image(t)
    }

    /// Draws one scene, soft if it should be. Returns the picture of it.
    private func paint(_ scene: SkyScene?, _ f: Frame, _ buffer: MTLCommandBuffer, _ place: inout MTLTexture?, _ to: MTLTexture, _ dt: Double) -> MTLTexture {
        guard let scene else { return gpu.black }
        let blur = scene.plain ? 0 : f.look.blur * f.look.blur * 30 * min(size.width / 1700, size.height / 1080), px = Double(to.width) / size.width
        // A soft picture needs no fine detail, so it is worked out at a smaller size.
        let k = blur * px < 0.6 ? 1 : min(0.5, 8 / (blur * px)), w = max(1, Int(Double(to.width) * k)), h = max(1, Int(Double(to.height) * k))
        if place?.width != w || place?.height != h { place = gpu.target(w, h) }
        guard let picture = place else { return gpu.black }
        scene.draw(buffer, picture, SpaceMoment(turn: turn - scene.born.turn, drift: scene.plain ? sway : drift - scene.born.drift, beat: f.bass * beating, dt: dt, focus: f.look.focus))
        if k < 1 {
            if aid?.width != w || aid?.height != h { aid = gpu.target(w, h) }
            let sigma = blur * px * k, all = CGSize(width: 2, height: 2)
            if let aid, let one = gpu.pass(buffer, aid) { one.rect("blur", all, [Four(1 / Double(w), 0, sigma)], [picture]); one.end() }
            if let aid, let two = gpu.pass(buffer, picture) { two.rect("blur", all, [Four(0, 1 / Double(h), sigma)], [aid]); two.end() }
        }
        return picture
    }

    private func draw(_ f: Frame, _ buffer: MTLCommandBuffer, _ to: MTLTexture, _ dt: Double) {
        let l = f.look, w = size.width, h = size.height, p = smooth(fade)
        let a = paint(old, f, buffer, &first, to, dt), b = paint(now, f, buffer, &second, to, dt)
        guard let brush = gpu.pass(buffer, to) else { return }

        // A little darker behind the words, and behind the clock when the picture reaches up there
        func dark(_ s: SkyScene?) -> (Double, Double) {
            guard let s, !s.plain else { return (0, 0) }
            let d = limit(1 - pow(0.105 / max(s.light * pow(l.brightness, 2.2), 0.001), 1 / 2.2), 0.20, 0.78)
            return (d, s.full ? min(0.6, d) : 0)
        }
        let was = dark(old), will = dark(now), grade = l.brightness != 1 || l.filter != .natural && l.filterStrength > 0
        var u = [Four(w, h, p, 1)] + Self.filter(l, f.colours)
        let reachX = Double(f.words.width) * 0.95, reachY = Double(max(f.words.height, h * 0.3)) * 1.05
        u.append(Four(Double(f.words.midX), Double(f.words.midY), reachX, reachY))
        u.append(Four(mix(was.0, will.0, p), mix(was.1, will.1, p), grade && old?.plain == false ? 1 : 0, grade && now?.plain == false ? 1 : 0))
        brush.rect("finish", size, u, [a, b])
        if l.specks != .off, onPicture { specks.draw(brush, size, f.colours.a.forText, now == nil ? 1 - p : old == nil ? p : 1) }
        if f.ring > 0 { ring.draw(brush, f, size, Double(to.width) / size.width) }
        brush.end()
    }

    /// The colour filters. Saturation, contrast, lifted blacks and the share of two colours; then a tint.
    private static func filter(_ l: Look, _ album: ColourPair) -> [Four] {
        var look = Four(1.0, 1.0, 0.0, 0.0), tint = (1.0, 1.0, 1.0), a = RGB(1, 0, 150 / 255), b = RGB(120 / 255, 245 / 255, 1)
        switch l.filter {
        case .natural: break
        case .blackAndWhite: look = Four(0.0, 1.12, 0.0, 0.0)
        case .albumColours: look = Four(1.0, 1.06, 0.0, 0.88); (a, b) = (album.a, album.b.mixed(RGB(1, 1, 1), 0.5))
        case .neon: look = Four(2.0, 1.3, 0.0, 0.62); tint = (1.05, 0.95, 1.15)
        case .warm: look = Four(1.08, 1.02, 0, 0); tint = (1.16, 0.97, 0.7)
        case .cold: look = Four(0.85, 1.04, 0, 0); tint = (0.72, 0.95, 1.24)
        case .vintage: look = Four(0.5, 0.88, 0.028, 0); tint = (1.12, 0.98, 0.76)
        }
        return [look, Four(tint.0, tint.1, tint.2, l.filter == .natural ? 0 : l.filterStrength), Four(a, l.brightness), Four(b, 0)]
    }

    static func ringPlace(_ l: Look, _ size: CGSize, _ home: CGPoint) -> CGRect { SoundRing.place(l, size, home) }
}

/// Specks of light that drift over the picture behind the lyrics, near ones large, soft and quick, far ones small and slow.
private final class Specks {
    private struct Speck { let x, y, phase, scale: Double }
    private static let depths: [(size: Double, speed: Double, sway: Double, alpha: Double, count: Double)] = [(6.5, 9, 10, 0.70, 28), (13, 20, 22, 0.72, 18), (36, 42, 40, 0.28, 8)]
    private var all: [[Speck]] = [], made: (CGSize, SpeckLevel)?, flow = 0.0, time = 0.0, bass = 0.0

    /// The specks swell a little and hurry a little with the bass.
    func update(_ size: CGSize, _ level: SpeckLevel, _ dt: Double, _ bass: Double) {
        if made?.0 != size || made?.1 != level {
            made = (size, level)
            var dice = Dice(41)
            let many = (level == .heavy ? 3 : 1) * limit(size.width / max(1, size.height) / 1.6, 0.6, 2.2)
            all = Self.depths.map { d in (0..<Int((d.count * many).rounded())).map { _ in Speck(x: dice.roll(), y: dice.roll(), phase: dice.roll() * 2 * .pi, scale: dice.roll()) } }
        }
        time += dt; flow += dt * (1 + 1.6 * bass); self.bass = bass
    }

    func draw(_ brush: Brush, _ size: CGSize, _ colour: RGB, _ strength: Double) {
        let u = max(0.4, min(size.height / 1080, size.width / 1700)), w = Double(size.width), h = Double(size.height)
        func wrap(_ v: Double, _ n: Double) -> Double { let r = v.truncatingRemainder(dividingBy: n); return r < 0 ? r + n : r }
        var dots: [Four] = []
        for (d, specks) in zip(Self.depths, all) {
            let alpha = d.alpha * (0.72 + 0.28 * bass), margin = d.size * u * 2, tall = h + margin * 2, wide = w + margin * 2
            for s in specks {
                // Down and slightly sideways, with a sway of its own; whatever leaves at the bottom comes back at the top.
                let x = wrap(s.x * wide + flow * d.speed * u * 0.32 * sin(s.phase * 1.7) + d.sway * u * sin(time * 0.5 + s.phase), wide) - margin
                let y = wrap(s.y * tall + flow * d.speed * u * (0.7 + 0.6 * s.scale), tall) - margin
                let twinkle = 0.82 + 0.18 * sin(time * (1.1 + s.scale) + s.phase * 3)
                dots.append(Four(x, y, d.size * u * (0.6 + 0.8 * s.scale) * twinkle * (1 + 0.40 * bass) / 2, alpha))
            }
        }
        brush.many("motes", "mote", [Four(w, h)], dots, corners: 4, [Four(colour.mixed(RGB(1, 1, 1), 0.55), strength)])
    }
}

/// A round disc, such as the moon or the album cover, with bars all the way around it that jump to the notes of the music.
private final class SoundRing {
    var ready: () -> Void = {}
    private var angle = 0.0, pulse = 0.0, body: SpaceBody?, map: MTLTexture?, art: CGImage?, cover: MTLTexture?

    private static func radius(_ l: Look, _ s: CGSize) -> Double { min(s.height, s.width * 0.7) * 0.17 * l.ringSize }
    /// Where it is, also while it is not shown. It never leaves the screen.
    static func place(_ l: Look, _ s: CGSize, _ home: CGPoint) -> CGRect {
        let w = Double(s.width), h = Double(s.height), r = min(radius(l, s) * (1.13 + 0.62 * l.ringLength), min(w, h) / 2), x = limit(w * (l.ringX ?? Double(home.x)), r, w - r), y = limit(h * (l.ringY ?? Double(home.y)), r, h - r)
        return CGRect(x: x - r, y: y - r, width: r * 2, height: r * 2)
    }

    func update(_ f: Backdrop.Frame, _ size: CGSize, _ dt: Double) {
        pulse += (f.bass - pulse) * (1 - exp(-dt / 0.05))
        if f.look.ringSpin, f.playing { angle += dt * 7 }
        if let b = f.look.ringDisc, b != body {
            body = b
            DispatchQueue.global(qos: .userInitiated).async { [weak self] in
                let t = Heavens.map(b.rawValue, 2048)
                DispatchQueue.main.async { if self?.body == b { self?.map = t; self?.ready() } }
            }
        }
        if f.look.ringDisc == nil, art !== f.art || cover == nil {
            art = f.art
            // Square, whatever the shape of the cover
            if let c = Canvas.make(512, 512) {
                c.setFillColor(RGB(0.12, 0.115, 0.15).cg); c.fill(CGRect(x: 0, y: 0, width: 512, height: 512))
                if let art { let k = 512 / Double(min(art.width, art.height)), w = Double(art.width) * k, h = Double(art.height) * k; Canvas.put(art, CGRect(x: 256 - w / 2, y: 256 - h / 2, width: w, height: h), c) }
                cover = c.makeImage().flatMap { Gpu.shared?.texture($0) }
            }
        }
    }

    func draw(_ brush: Brush, _ f: Backdrop.Frame, _ size: CGSize, _ px: Double) {
        let l = f.look, place = Self.place(l, size, f.ringHome), at = CGPoint(x: place.midX, y: place.midY), r = Self.radius(l, size), disc = r * (1 + 0.025 * pulse), strong = f.ring
        let own = RGB(hex: l.ringOwn) ?? RGB(1, 1, 1), pale = RGB(240 / 255, 243 / 255, 1)
        let (a, b) = l.ringColour == .white ? (pale, pale) : l.ringColour == .mine ? (own, own) : (f.colours.a.forText, f.colours.b.forText)
        let glow = r * 2.35 * (1 + 0.06 * pulse)
        brush.rect("halo", size, at, CGSize(width: glow, height: glow), [Four(a, 0), Four(b, min(1, l.ringGlow * (0.34 + 0.5 * pulse)) * strong)])

        let count = l.ringBars, half = count / 2, from = r * 1.09 * (1 + 0.025 * pulse), thin = min(2 * .pi * from / Double(count) * 0.52, r * 0.035), wide = thin * 1.5
        var all: [Four] = []
        for i in 0..<count {
            // Deep notes at the bottom, high ones at the top, the same on both sides; the colours meet where they started.
            let band = i < half ? i : count - 1 - i, level = band < f.levels.count ? f.levels[band] : 0, share = (Double(i) + 0.5) / Double(count), way = .pi / 2 + share * 2 * .pi
            all.append(Four(cos(way), sin(way), r * 0.62 * l.ringLength * level + 0.01, abs(share * 2 - 1)))
        }
        brush.many("bars", "bar", [Four(size.width, size.height), Four(at.x, at.y, from, thin / 2), Four(wide)], all, corners: 8, [Four(a, l.ringGlow), Four(b, strong)])

        // The words in front of a bright moon would be hard to read.
        let words = f.words, middle = CGRect(x: words.minX + words.width * 0.12, y: words.minY + words.height * 0.2, width: max(1, words.width * 0.76), height: max(1, words.height * 0.6))
        let nx = limit(at.x, middle.minX, middle.maxX) - at.x, ny = limit(at.y, middle.minY, middle.maxY) - at.y, away = Double(hypot(nx, ny)) / disc, dark = 0.52 * limit((1.15 - away) / 0.5)
        let turn = angle * .pi / 180, ball = l.ringDisc != nil, texture = ball ? map : cover
        if ball, texture == nil { return }
        let kind: Double = !ball ? 0 : l.ringDisc == .sun ? 2 : 1
        var u = [Four(at.x, at.y, disc, 1 / px), Four(kind, cos(turn), sin(turn), dark), Four(a, strong)]
        u += ballTurned(-12, angle)
        brush.rect("disc", size, at, CGSize(width: disc + 4, height: disc + 4), u, [texture])
    }
}
