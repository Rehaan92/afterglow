import AppKit

/// What a full-screen view shows.
enum ViewRole {
    /// The cover, which opens into the lyrics.
    case lyrics
    /// The two halves of two-screen mode: the cover with the controls, and the lyrics without any.
    case controls, stage
    /// Only the cover page, or only the picture.
    case cover, albumArt
    case wallpaper
    /// A small live copy of the lyrics in the Edit panel.
    case preview
}

/// The full-screen view: the cover page, and the clock and lyrics it opens into. All places are measured from the top left.
final class LyricsView: NSView {
    /// Seconds for the cover to wake up, to turn into the lyrics, and to come back.
    private static let wakeTime = 0.9, leaveTime = 1.0, returnTime = 0.75, openTime = 1.5, foldTime = 1.05, artFade = 0.6

    var role: ViewRole { didSet { if role != oldValue { if fixedPage == .lyrics { shift = 1 }; stage.reset(); refresh() } } }
    /// How far the songs around the moon reach from the bottom left corner. The words stay out of there.
    var aside: CGFloat = 0 { didSet { if aside != oldValue { refresh() } } }
    /// The buttons at the bottom, which the stars keep away from.
    var bar = CGRect.zero
    /// The Edit panel is open, so the lyrics stay in sight.
    var editing = false { didSet { if editing != oldValue { refresh() } } }
    /// Nobody can see this view, so nothing is drawn.
    var asleep = false { didSet { if asleep != oldValue { refresh() } } }
    private(set) var page = Page.cover
    var pageChanged: () -> Void = {}

    private let canvas = CALayer(), box = CALayer(), dim = CALayer(), coverPage = CALayer(), halo = CALayer(), cover = CALayer(), oldCover = CALayer()
    /// Where the songs are, in the small copy.
    private let moonMark = CALayer()
    private let title = CATextLayer(), artist = CATextLayer(), note = CATextLayer(), date = CATextLayer(), time = CATextLayer(), smallDate = CATextLayer(), smallTime = CATextLayer()
    let backdrop = Backdrop()
    private(set) var stage: LyricsStage!
    private lazy var ticker = Ticker(self) { [weak self] in self?.tick() }
    private let beat = Sound.Listener(), notes = Sound.shared.spectrum(), settings: Settings
    /// The size everything is laid out for; the preview is a smaller picture of a whole screen.
    private let whole: CGSize?
    private var size: CGSize { whole ?? bounds.size }
    var wholeSize: CGSize { size }
    /// 0 is asleep or cover, 1 is awake or lyrics.
    private(set) var shift = 0.0
    private var wake = 0.0, breath = 0.0, last = 0.0, artSince = -Double.infinity, dimmed = 0.0, ringOn = 0.0
    private var shownArt: CGImage?, artKnown = false, minute = -1, clock: Timer?, settling: Timer?
    private var laid: CGRect?, slide = CGPoint.zero, key: LayoutKey?, spot: [Double?] = [nil, nil], free = CGRect(x: 0, y: 0, width: 100, height: 100)
    private struct LayoutKey: Equatable { var style: LyricsStyle, font: String, textSize: Double, orbit: Bool, aside: CGFloat, clock: ClockPlace, size: CGSize, scale: CGFloat }
    private var player: Player { .shared }
    private var look: Look { settings.look }

    init(frame: NSRect, role: ViewRole = .lyrics, whole: CGSize? = nil, settings: Settings = .shared) {
        self.role = role; self.whole = whole; self.settings = settings
        super.init(frame: frame)
        let root = CALayer()
        root.backgroundColor = .black
        root.masksToBounds = true
        layer = root
        wantsLayer = true
        stage = LyricsStage { [weak self] in self?.arrange() }
        // Everything is measured from the top. macOS decides about this for the view's own layer, so it is said one layer further in.
        canvas.isGeometryFlipped = true
        canvas.anchorPoint = .zero
        canvas.masksToBounds = true
        root.addSublayer(canvas)
        halo.contentsGravity = .resize
        for c in [cover, oldCover] { c.masksToBounds = true; c.contentsGravity = .resizeAspectFill; c.backgroundColor = RGB(0.106, 0.10, 0.14).cg }
        for l in [title, artist, note, date, time] { l.alignmentMode = .center; l.truncationMode = .end }
        [halo, oldCover, cover, title, artist, note].forEach(coverPage.addSublayer)
        box.addSublayer(stage.layer)
        dim.backgroundColor = .black; dim.opacity = 0
        if let backdrop { canvas.addSublayer(backdrop.layer); backdrop.ready = { [weak self] in self?.refresh() } }
        [box, date, time, smallDate, smallTime, coverPage, dim].forEach(canvas.addSublayer)
        if role == .preview { moonMark.contents = Self.smallMoon; moonMark.shadowColor = .white; moonMark.shadowOpacity = 0.5; canvas.addSublayer(moonMark) }
        if fixedPage == .lyrics { shift = 1; page = .lyrics }
        wake = player.steady ? 1 : 0
        spot = [look.lyricsX, look.lyricsY]
    }

    required init?(coder: NSCoder) { fatalError() }

    /// Only some views turn from the cover to the lyrics and back.
    private var fixedPage: Page? {
        switch role {
        case .stage, .wallpaper, .preview: return .lyrics
        case .controls, .cover: return .cover
        case .albumArt: return player.art == nil ? .cover : .lyrics
        case .lyrics: return editing ? .lyrics : nil
        }
    }
    private var isStage: Bool { role == .stage || role == .wallpaper || role == .preview }
    private var unit: Double { max(0.4, min(size.height / 1080, size.width / 1700)) }
    private var zoom: Double { whole.map { Double(bounds.width / max(1, $0.width)) } ?? 1 }
    private var scale: Double { Double(window?.backingScaleFactor ?? 2) * zoom }

    static func font(_ size: CGFloat, _ weight: NSFont.Weight) -> NSFont {
        let f = NSFont.systemFont(ofSize: size, weight: weight)
        return f.fontDescriptor.withDesign(.rounded).flatMap { NSFont(descriptor: $0, size: size) } ?? f
    }

    private static let smallMoon = MoonBall(size: 160)?.image(0)

    /// For the checks: the top of the page is at the top of the screen.
    var upright: Bool { guard let layer else { return false }; return (layer.convert(CGPoint(x: 1, y: 1), from: canvas).y > bounds.midY) != layer.isGeometryFlipped }

    /// Text in the middle of a picture of the given size.
    static func drawing(_ text: String, _ font: NSFont, _ colour: NSColor, _ size: CGSize, _ scale: CGFloat) -> CGImage? {
        guard let c = Canvas.make(max(1, Int((size.width * scale).rounded(.up))), max(1, Int((size.height * scale).rounded(.up))), down: false) else { return nil }
        c.scaleBy(x: scale, y: scale)
        NSGraphicsContext.saveGraphicsState()
        NSGraphicsContext.current = NSGraphicsContext(cgContext: c, flipped: false)
        let s = NSAttributedString(string: text, attributes: [.font: font, .foregroundColor: colour]), z = s.size()
        s.draw(at: NSPoint(x: (size.width - z.width) / 2, y: (size.height - z.height) / 2))
        NSGraphicsContext.restoreGraphicsState()
        return c.makeImage()
    }

    // ---- places ----

    private var hasOrbit: Bool { aside > 0 && role != .albumArt }
    /// The songs keep the bottom left corner for themselves.
    private var clockAt: ClockPlace { look.clock == .bottomLeft && hasOrbit ? .topLeft : look.clock }
    private var clockAbove: Bool { clockAt == .topLeft || clockAt == .topRight }
    private var clockBelow: Bool { clockAt == .bottomLeft || clockAt == .bottomRight }

    override func layout() {
        super.layout()
        guard bounds.width > 0 else { return }
        CATransaction.begin(); CATransaction.setDisableActions(true)
        let w = Double(size.width), h = Double(size.height), u = unit, all = CGRect(origin: .zero, size: size)
        canvas.bounds = all; canvas.position = .zero
        canvas.setAffineTransform(CGAffineTransform(scaleX: zoom, y: zoom))
        canvas.cornerRadius = role == .preview ? 8 / zoom : 0
        for l in [box, dim, coverPage] { l.frame = all }
        stage.layer.frame = all
        backdrop?.resize(size, scale)

        // The cover page: the picture with the title and the artist below it, a little above the middle because of the buttons
        let side = (min(h * 0.46, w * 0.4)).rounded(), gap = 46 * u, big = max(24, 50 * u), small = max(15, 28 * u), tiny = max(12, 19 * u), top = max(24 * u, (h - side - gap - big * 1.3 - small * 1.4 - tiny * 2) / 2 - 34 * u)
        for c in [cover, oldCover] { c.bounds = CGRect(x: 0, y: 0, width: side, height: side); c.position = CGPoint(x: w / 2, y: top + side / 2); c.cornerRadius = side * 0.05 }
        halo.bounds = CGRect(x: 0, y: 0, width: side * 1.9, height: side * 1.9); halo.position = cover.position
        func place(_ l: CATextLayer, _ size: Double, _ weight: NSFont.Weight, _ alpha: Double, _ r: CGRect) {
            l.font = Self.font(size, weight); l.fontSize = size; l.contentsScale = scale; l.foregroundColor = CGColor(gray: 1, alpha: alpha)
            // Not the frame: the layer may be moved by an animation right now.
            l.bounds = CGRect(origin: .zero, size: r.size); l.position = CGPoint(x: r.midX, y: r.midY)
        }
        func row(_ l: CATextLayer, _ size: Double, _ weight: NSFont.Weight, _ alpha: Double, _ y: Double) { place(l, size, weight, alpha, CGRect(x: w * 0.1, y: y, width: w * 0.8, height: size * 1.35)) }
        row(title, big, .bold, 1, top + side + gap)
        row(artist, small, .medium, 0.75, top + side + gap + big * 1.32)
        row(note, tiny, .regular, 0.6, top + side + gap + big * 1.32 + small * 1.75)
        // The clock: large at the top, or small in a corner
        row(date, 26 * u, .semibold, 0.8, 62 * u)
        row(time, 138 * u, .bold, 0.96, 62 * u + 26 * u * 1.2)
        let right = clockAt == .topRight || clockAt == .bottomRight, width = 320 * u, x = right ? w - 44 * u - width : 44 * u, y = clockAbove ? 34 * u : h - 34 * u - 80 * u
        for l in [smallDate, smallTime] { l.alignmentMode = right ? .right : .left }
        place(smallTime, 44 * u, .bold, 0.92, CGRect(x: x, y: y, width: width, height: 54 * u))
        place(smallDate, 16 * u, .semibold, 0.7, CGRect(x: x, y: y + 53 * u, width: width, height: 22 * u))
        let r = 150 * u
        moonMark.frame = CGRect(x: 14 * u - r, y: h - 14 * u - r, width: r * 2, height: r * 2); moonMark.shadowRadius = 30 * u
        moonMark.isHidden = aside == 0
        minute = -1
        CATransaction.commit()
        refresh()
    }

    override func viewDidChangeBackingProperties() { super.viewDidChangeBackingProperties(); needsLayout = true }

    /// The lyrics stay clear of the clock and the songs in the corner.
    private func arrange() -> StageLayout? {
        let w = Double(size.width), h = Double(size.height), u = unit, corner = 124 * u
        guard w > 0 else { return nil }
        let clock = 540 * u, bottom = clockAt == .large ? 270 * u : clockAbove ? corner : 44 * u
        var side = 48 * u, below = clockBelow ? corner : 40 * u, taken = [CGRect(x: (w - clock) / 2, y: 0, width: clock, height: bottom)]
        if bar.width > 0 { taken.append(CGRect(x: bar.minX - 25 * u, y: bar.minY - 16 * u, width: bar.width + 50 * u, height: h - bar.minY + 16 * u)) }
        if hasOrbit {
            // The songs take a quarter of a circle. On a wide screen the words keep to its right, on a tall one above it.
            let reach = Double(aside)
            taken.append(CGRect(x: 0, y: h - reach, width: reach * 0.94, height: reach))
            if w > h * 1.2 { side = max(side, reach * (look.style == .chat ? 0.98 : 0.74)) } else { below = max(below, reach * 0.86) }
        }
        free = CGRect(x: side, y: bottom, width: max(100, w - side * 2), height: max(100, h - bottom - below))
        let (place, moved) = region()
        laid = place
        return StageLayout(width: w, height: h, unit: u, free: moved ? place : free, middleY: moved ? Double(place.midY) : middle, taken: taken, face: TextFace.find(look.font), textSize: look.textSize, moved: moved, scale: scale)
    }

    /// The height at which lyrics are centred: a little below the middle, or higher when the free space ends early.
    private var middle: Double { min(size.height * 0.57, free.minY + free.height * 0.56) }

    /// The place of a style that is not in the middle.
    private var styleSpot: CGPoint? { look.style == .poster ? CGPoint(x: size.width > size.height ? (hasOrbit ? 0.36 : 0.29) : 0.5, y: hasOrbit ? 0.50 : 0.58) : nil }

    /// Where the lyrics go: where the style puts them, or around the place the person chose.
    private func region() -> (CGRect, Bool) {
        let w = Double(size.width), h = Double(size.height), l = look, spot = styleSpot
        if l.lyricsX == nil, l.lyricsY == nil, spot == nil {
            let half = min(middle - free.minY, free.maxY - middle)
            return (CGRect(x: free.minX, y: middle - half, width: free.width, height: half * 2), false)
        }
        let (wide, high) = l.style == .focus ? (0.40, 0.24) : l.style == .poster ? (w > h ? 0.46 : 0.90, 0.54) : (0.54, 0.54)
        return (StageLayout.around(free, w * (l.lyricsX ?? Double(spot?.x ?? 0.5)), h * (l.lyricsY ?? Double(spot?.y ?? 0.57)), w * wide, h * high), true)
    }

    private var ringHome: CGPoint { (styleSpot?.x ?? 0.5) < 0.5 ? CGPoint(x: 0.755, y: 0.56) : CGPoint(x: 0.5, y: 0.57) }
    private func share(_ r: CGRect) -> CGRect { CGRect(x: r.minX / size.width, y: r.minY / size.height, width: r.width / size.width, height: r.height / size.height) }
    /// For the Edit panel, as shares of the screen.
    var lyricsPlace: CGRect { _ = arrange(); return share(region().0) }
    var ringPlace: CGRect? { look.ring ? share(Backdrop.ringPlace(look, size, ringHome)) : nil }

    // ---- state ----

    /// A conversation has a black background of its own.
    private var back: Background {
        if role == .albumArt { return .albumArt }
        return look.style == .chat && (look.background == .albumArt || look.background == .blurredArt) ? .black : look.background
    }

    /// Something about the song or the settings changed.
    func refresh() {
        guard window != nil, bounds.width > 0 else { return }
        let song = player.track
        CATransaction.begin(); CATransaction.setDisableActions(true)
        title.string = song?.title ?? "Nothing playing"
        artist.string = song?.artist ?? ""
        note.string = message
        if !artKnown || shownArt !== player.art { showArt() }
        settingsChanged()
        stage.set(player.timeline)
        CATransaction.commit()
        step()
        run(moving)
        if clock == nil {
            let t = Timer(timeInterval: 5, repeats: true) { [weak self] _ in self?.showTime() }
            t.tolerance = 1
            RunLoop.main.add(t, forMode: .common)
            clock = t
        }
    }

    private var message: String {
        if let app = player.refused { return "Afterglow may not see \(app) yet. Allow it in System Settings > Privacy & Security > Automation." }
        guard player.track != nil else { return "Play a song in Spotify or Apple Music" }
        switch player.lyrics {
        case .searching: return "Looking for lyrics\u{2026}"
        case .offline: return "Can't reach the lyrics service. Trying again soon."
        case .none: return "No timed lyrics for this song"
        case .found: return ""
        }
    }

    private func settingsChanged() {
        let l = look, now = LayoutKey(style: l.style, font: l.font, textSize: l.textSize, orbit: hasOrbit, aside: aside, clock: l.clock, size: size, scale: scale)
        if now != key {
            let was = key
            key = now
            if was?.clock != now.clock || was?.orbit != now.orbit { needsLayout = true }
            if was?.style != now.style || was?.size != now.size { stage.reset() } else { stage.relay() }
        }
        if spot != [l.lyricsX, l.lyricsY] {
            // The words follow the mouse as they are, and are laid out for their new place when it rests.
            spot = [l.lyricsX, l.lyricsY]
            if let laid { let to = region().0; slide = CGPoint(x: to.midX - laid.midX, y: to.midY - laid.midY); box.position = CGPoint(x: size.width / 2 + slide.x, y: size.height / 2 + slide.y) }
            settling?.invalidate()
            settling = Timer.scheduledTimer(withTimeInterval: 0.16, repeats: false) { [weak self] _ in
                guard let self else { return }
                self.slide = .zero
                CATransaction.begin(); CATransaction.setDisableActions(true)
                self.box.position = CGPoint(x: self.size.width / 2, y: self.size.height / 2)
                CATransaction.commit()
                self.stage.relay()
                self.refresh()
            }
        }
    }

    private func showArt() {
        if artKnown { oldCover.contents = cover.contents; artSince = Player.now() }
        artKnown = true
        shownArt = player.art
        let side = cover.bounds.size
        cover.contents = player.art ?? Self.drawing("\u{266A}", Self.font(side.width * 0.3, .medium), NSColor(white: 1, alpha: 0.3), side, 1)
        // The light behind it: a soft copy that fades away from the middle.
        halo.contents = player.art.flatMap(Backdrop.blurred).flatMap { soft -> CGImage? in
            guard let c = Canvas.make(256, 256), let g = CGGradient(colorsSpace: CGColorSpaceCreateDeviceGray(), colors: [1, 0.51, 0.2, 0.055, 0].map { CGColor(gray: 0, alpha: $0) } as CFArray, locations: [0.36, 0.54, 0.7, 0.85, 1]) else { return nil }
            Canvas.put(soft, CGRect(x: 0, y: 0, width: 256, height: 256), c)
            c.setBlendMode(.destinationIn)
            c.drawRadialGradient(g, startCenter: CGPoint(x: 128, y: 128), startRadius: 0, endCenter: CGPoint(x: 128, y: 128), endRadius: 128, options: [.drawsBeforeStartLocation, .drawsAfterEndLocation])
            return c.makeImage()
        }
    }

    private func showTime() {
        let now = Date(), m = Int(now.timeIntervalSince1970 / 60)
        if m == minute { return }
        minute = m
        CATransaction.begin(); CATransaction.setDisableActions(true)
        time.string = now.formatted(date: .omitted, time: .shortened)
        date.string = now.formatted(.dateTime.weekday(.wide).day().month(.wide))
        smallTime.string = time.string
        smallDate.string = now.formatted(.dateTime.weekday(.abbreviated).day().month(.abbreviated))
        CATransaction.commit()
    }

    // ---- movement ----

    private var dimGoal: Double { role == .stage && !player.steady && player.track != nil ? 1 : 0 }
    /// Whether anything is still changing. A paused song that has settled needs no pictures at all.
    private var moving: Bool {
        if asleep { return false }
        let goal: Double = page == .lyrics ? 1 : 0
        if player.steady || wake != 0 || dimmed != dimGoal || shift != goal || Player.now() - artSince < Self.artFade || player.shown.active || player.flow.waiting { return true }
        return shift > 0 && (backdrop?.busy == true || ringOn != (look.ring && role != .albumArt ? 1 : 0) || stage.busy)
    }

    private func run(_ on: Bool) { if on, window?.isVisible == true { if !ticker.on { last = Player.now() }; ticker.start() } else { ticker.stop() } }

    func stop() { ticker.stop(); clock?.invalidate(); clock = nil; settling?.invalidate(); beat.stop() }

    private func tick() {
        // Fast screens ask 120 times a second; half of that looks just as smooth.
        if Player.now() - last < 0.0125 { return }
        step()
        if !moving { run(false) }
    }

    /// `drawing` is false for the checks, which want everything in its final place.
    func step(drawing: Bool = true) {
        if size.width <= 0 { return }
        let now = Player.now(), dt = limit(now - last, 0, 0.3)
        last = now
        CATransaction.begin(); CATransaction.setDisableActions(true)
        defer { CATransaction.commit() }
        showTime()
        animate(now, dt, drawing)
        if shift == 0 || role == .albumArt { stage.clear(); return }
        stage.onPicture = back != .black
        stage.update(player.lyricsTime, player.track, look.style, player.shown, open: page == .lyrics, drawing: drawing && moving)
    }

    /// Moves the page towards where it should be. All values keep their place, so turning back halfway never jumps.
    private func animate(_ now: Double, _ dt: Double, _ drawing: Bool) {
        let next = fixedPage ?? player.flow.page
        if next != page { page = next; pageChanged() }
        let playing = player.steady && !asleep, opens = back == .albumArt && backdrop?.coverReady == true
        dimmed = dimmed < dimGoal ? min(dimGoal, dimmed + dt / 0.6) : max(dimGoal, dimmed - dt / 0.6)
        dim.opacity = Float(0.62 * smooth(dimmed))
        wake = playing ? min(1, wake + dt / Self.wakeTime) : max(0, wake - dt / Self.wakeTime)
        shift = page == .lyrics ? min(1, shift + dt / (opens ? Self.openTime : Self.leaveTime)) : max(0, shift - dt / (opens ? Self.foldTime : Self.returnTime))
        if !drawing { shift = page == .lyrics ? 1 : 0 }

        let w = smooth(wake), s = smooth(shift), u = unit
        // A slow breath while the music plays. It grows with the waking, so it starts and ends without a step.
        breath += dt * 1.5
        let wave = sin(breath) * w
        coverPage.isHidden = shift >= 1
        coverPage.opacity = Float(opens ? 1 - smooth((shift - 0.72) / 0.2) : 1 - smooth(shift / 0.75))
        // First the picture, then the clock, then the words; backwards, the same in reverse.
        let clock = role == .albumArt ? 0 : smooth((shift - 0.4) / 0.35), large = clockAt == .large, small = clockAbove || clockBelow
        for l in [date, time] { l.isHidden = !large; l.opacity = Float(clock); l.setAffineTransform(CGAffineTransform(translationX: 0, y: -(1 - clock) * 90 * u)) }
        for l in [smallDate, smallTime] { l.isHidden = !small; l.opacity = Float(clock) }
        // On the desktop the words are only there while a song plays.
        box.opacity = Float(smooth((shift - 0.72) / 0.28) * (role == .wallpaper ? w : 1))
        picture(dt, opens, drawing)
        if shift >= 1 { return }

        let grown = 1 + 0.05 * w + 0.007 * wave, y = -6 * wave * u, art = limit((now - artSince) / Self.artFade)
        func move(_ l: CALayer, _ scale: Double, _ y: Double) { l.setAffineTransform(CGAffineTransform(translationX: 0, y: y).scaledBy(x: scale, y: scale)) }
        var seen = smooth(art)
        if opens, let sway = backdrop?.swayNow {
            // The cover grows until it lies exactly on the sharp cover of the background, which then takes over.
            let grow = smooth(shift / 0.55), full = Double(min(size.width, size.height) / max(1, cover.bounds.width)) * sway.zoom, to = Double(size.height / 2 - cover.position.y) + sway.y
            for l in [cover, oldCover] { move(l, grown + (full - grown) * grow, y + (to - y) * grow) }
            move(halo, (0.94 + 0.10 * w + 0.04 * wave) * (1 + 0.8 * grow), y)
            seen *= 1 - smooth((shift - 0.52) / 0.2)
            halo.opacity = Float((0.42 + 0.42 * w + 0.12 * wave) * (1 - smooth(shift / 0.4)))
            for l in [title, artist, note] { l.opacity = Float(1 - smooth((shift - 0.12) / 0.38)) }
        } else {
            for l in [cover, oldCover] { move(l, grown * (1 - 0.5 * s), y - 90 * s * u) }
            move(halo, (0.94 + 0.10 * w + 0.04 * wave) * (1 - 0.4 * s), y - 90 * s * u)
            halo.opacity = Float(0.42 + 0.42 * w + 0.12 * wave)
            for l in [title, artist, note] { l.opacity = Float(1 - smooth(shift / 0.4)) }
        }
        cover.opacity = Float(seen)
        oldCover.isHidden = art >= 1
        if art >= 1 { oldCover.contents = nil }
    }

    /// What the backdrop needs to know now.
    func frame(_ dt: Double, _ bass: Double, _ levels: [Double]) -> Backdrop.Frame {
        let place = region().0
        return Backdrop.Frame(look: look, background: back, colours: player.shown.current, art: player.art, words: place.offsetBy(dx: slide.x, dy: slide.y), dt: dt, bass: bass, levels: levels, ringHome: ringHome, ring: smooth(ringOn) * smooth((shift - 0.45) / 0.45), alone: role == .albumArt, playing: player.steady)
    }

    private func picture(_ dt: Double, _ opens: Bool, _ drawing: Bool) {
        guard let backdrop else { return }
        let ring = look.ring && role != .albumArt && shift > 0
        ringOn = ring ? min(1, ringOn + dt / 0.5) : max(0, ringOn - dt / 0.35)
        let hears = shift > 0 && player.steady && !asleep && drawing && (ring || back != .black && look.specks != .off || back == .space && look.motion == .beatPulse || back == .photo && look.motion == .beatPulse)
        if hears { beat.start() } else { beat.stop() }
        let bass = beat.next(dt)
        if shift == 0 || !drawing { backdrop.layer.opacity = 0; backdrop.prepare(frame(dt, 0, [])); return }
        backdrop.layer.opacity = Float(opens ? smooth((shift - 0.08) / 0.42) : smooth((shift - 0.1) / 0.8))
        if asleep { return }
        backdrop.update(frame(dt, bass, ringOn > 0 ? notes.next(look.ringBars / 2, dt, quiet: !player.steady) : []), still: !ticker.on)
    }

    /// A click in the preview. A planet of the solar system: the camera flies there. Anywhere else, or the same planet again: back to all of them.
    func click(_ at: CGPoint) {
        guard look.background == .space, look.space == .solarSystem else { return }
        var there = backdrop?.planet(at: at)
        if there == look.focus { there = nil }
        if there != look.focus { settings.look.focus = there }
    }

    /// Where the words are, for the checks.
    var places: [(index: Int, place: CGRect, opacity: Double)] { stage.current?.shown ?? [] }
}
