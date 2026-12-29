import AppKit

/// Calls back for every picture the screen shows.
final class Ticker: NSObject {
    private weak var view: NSView?
    private let tick: () -> Void
    private var link: AnyObject?, timer: Timer?

    init(_ view: NSView, _ tick: @escaping () -> Void) { self.view = view; self.tick = tick }

    var on: Bool { link != nil || timer != nil }

    func start() {
        if on { return }
        if #available(macOS 14, *), let view {
            let l = view.displayLink(target: self, selector: #selector(arrived))
            l.add(to: .main, forMode: .common)
            link = l
        } else {
            let t = Timer(timeInterval: 1 / 60, target: self, selector: #selector(arrived), userInfo: nil, repeats: true)
            RunLoop.main.add(t, forMode: .common)
            timer = t
        }
    }

    func stop() {
        if #available(macOS 14, *) { (link as? CADisplayLink)?.invalidate() }
        link = nil
        timer?.invalidate(); timer = nil
    }

    @objc private func arrived() { tick() }
}

/// Draws the moon from a map of it. Where each point of the ball is on the map is worked out once, so turning it is quick.
public final class MoonBall {
    static let wide = 1024, high = 512
    /// The map's brightness, row by row from the north.
    public static var map: [UInt8]? = Bundle.main.url(forResource: "moon", withExtension: "jpg").flatMap(read)

    public static func read(_ file: URL) -> [UInt8]? {
        guard let data = try? Data(contentsOf: file), let image = NSBitmapImageRep(data: data)?.cgImage else { return nil }
        var bytes = [UInt8](repeating: 0, count: wide * high)
        let ok = bytes.withUnsafeMutableBytes { p -> Bool in
            guard let c = CGContext(data: p.baseAddress, width: wide, height: high, bitsPerComponent: 8, bytesPerRow: wide, space: CGColorSpaceCreateDeviceGray(), bitmapInfo: CGImageAlphaInfo.none.rawValue) else { return false }
            c.draw(image, in: CGRect(x: 0, y: 0, width: wide, height: high))
            return true
        }
        return ok ? bytes : nil
    }

    private let n: Int, map: [UInt8]
    private var across: [Float], down: [Float], light: [Float]

    init?(size: Int) {
        guard let map = Self.map, size > 1 else { return nil }
        self.map = map; n = size
        across = []; down = []; light = []
        across.reserveCapacity(n * n); down.reserveCapacity(n * n); light.reserveCapacity(n * n)
        let r = Double(n) / 2, tilt = -12 * Double.pi / 180, sun = (0.323, 0.692, 0.646)
        for j in 0..<n {
            for i in 0..<n {
                var x = (Double(i) + 0.5) / r - 1, y = 1 - (Double(j) + 0.5) / r
                let far = (x * x + y * y).squareRoot()
                if far > 1 { x /= far; y /= far }
                let z = max(0, 1 - x * x - y * y).squareRoot()
                let a = x * cos(tilt) + y * sin(tilt), b = y * cos(tilt) - x * sin(tilt)
                across.append(Float((atan2(a, z) / (2 * .pi) + 0.5) * Double(Self.wide)))
                down.append(Float(min(max((0.5 - asin(min(1, max(-1, b))) / .pi) * Double(Self.high) - 0.5, 0), Double(Self.high) - 1.001)))
                light.append(Float(min(1, 0.09 + 1.15 * max(0, x * sun.0 + y * sun.1 + z * sun.2))))
            }
        }
    }

    /// `spin` in degrees
    func image(_ spin: Double) -> CGImage? {
        let w = Self.wide, turn = Float((spin / 360 - (spin / 360).rounded(.down)) * Double(w))
        var out = [UInt8](repeating: 0, count: n * n)
        out.withUnsafeMutableBufferPointer { o in map.withUnsafeBufferPointer { m in across.withUnsafeBufferPointer { ax in down.withUnsafeBufferPointer { dn in light.withUnsafeBufferPointer { li in
            for k in 0..<o.count {
                let u = ax[k] + turn, v = dn[k], c = Int(u), row = Int(v) * w, fu = u - Float(c), fv = v - Float(Int(v))
                let l = c & (w - 1), r = (c + 1) & (w - 1)
                let top = Float(m[row + l]) * (1 - fu) + Float(m[row + r]) * fu, low = Float(m[row + w + l]) * (1 - fu) + Float(m[row + w + r]) * fu
                o[k] = UInt8(min(255, (top * (1 - fv) + low * fv) * li[k]))
            }
        } } } } }
        guard let p = CGDataProvider(data: Data(out) as CFData) else { return nil }
        return CGImage(width: n, height: n, bitsPerComponent: 8, bitsPerPixel: 8, bytesPerRow: n, space: CGColorSpaceCreateDeviceGray(), bitmapInfo: CGBitmapInfo(rawValue: CGImageAlphaInfo.none.rawValue), provider: p, decode: nil, shouldInterpolate: true, intent: .defaultIntent)
    }
}

/// A small moon in the bottom left corner with songs around its edge: earlier ones above, the current one brightest, and the ones to
/// come below. When the song changes, everything turns by one place. The person can turn it too, like a wheel; a click plays a song.
final class MoonWheel: NSView {
    /// Sizes on a screen that is 1080 high.
    private static let moon: CGFloat = 128, start: CGFloat = 156, side: CGFloat = 50, text: CGFloat = 220
    static let reach = start + side + 14 + text + 14
    private static let step = 15.5, first = 3.0, last = 86.0
    private static let turnTime = 1.1, wheelTime = 0.3, backTime = 0.8

    private final class Row {
        let song: Spotify.Song, look: CALayer
        var from = 0.0, to = 0.0, fromSeen = 0.0, toSeen = 0.0, angle = 0.0, seen = 0.0
        init(_ song: Spotify.Song, _ look: CALayer) { self.song = song; self.look = look }
    }

    private let unit: CGFloat, all = CALayer(), glow = CAGradientLayer(), path = CALayer(), ball = CALayer(), edge = CALayer(), label = CATextLayer()
    private var rows: [String: Row] = [:]
    private var songs: [Spotify.Song] = [], ids: [String] = [], place = -1, offset = 0
    private var ahead = false, demo = false
    private var since = -Double.infinity, time = turnTime, spinFrom = 0.0, spinTo = 0.0
    private var wheel = 0.0, back: Timer?
    private var globe: MoonBall?
    private lazy var ticker = Ticker(self) { [weak self] in self?.update() }

    /// The person has turned the wheel and it is not back yet.
    private(set) var browsed = false
    /// A song that is not the current one was chosen; true when it is one of the songs to come.
    var clicked: (Spotify.Song, Bool) -> Void = { _, _ in }
    /// How long the wheel stays where the person has turned it. The checks make it short.
    var patience = 6.0
    var colour = RGB(1, 1, 1) { didSet { if colour != oldValue { paint() } } }
    private var at: Int { place + offset }
    /// The brightest song: the one that plays, or the one the person has turned to.
    var chosen: Spotify.Song? { songs.indices.contains(at) ? songs[at] : nil }
    /// How far the songs reach from the corner, or 0 when there are none.
    var radius: CGFloat { songs.isEmpty ? 0 : Self.reach * unit }
    var reachForChecks: CGFloat { Self.reach * unit * 1.06 }
    /// Songs from the top to the bottom, for the checks.
    var shown: [(title: String, angle: Double, seen: Double)] { rows.values.filter { $0.toSeen > 0.01 }.sorted { $0.to > $1.to }.map { ($0.song.title, $0.to, $0.toSeen) } }

    /// `least`: how small it may get in a small window.
    init(screen: CGSize, least: CGFloat = 0) {
        unit = max(least, min(screen.height, screen.width / 1.6) / 1080)
        let side = Self.reach * unit
        super.init(frame: NSRect(x: 0, y: 0, width: side, height: side))
        layer = all
        wantsLayer = true
        let c = centre
        func circle(_ l: CALayer, _ r: CGFloat) { l.frame = CGRect(x: c.x - r, y: c.y - r, width: 2 * r, height: 2 * r); l.cornerRadius = r }
        circle(glow, Self.moon * unit * 1.55); circle(path, (Self.start - 13) * unit); circle(ball, Self.moon * unit); circle(edge, Self.moon * unit + 1)
        glow.type = .radial
        glow.startPoint = CGPoint(x: 0.5, y: 0.5); glow.endPoint = CGPoint(x: 1, y: 1)
        glow.locations = [0.60, 0.72, 1]
        glow.cornerRadius = 0
        path.borderWidth = 1; edge.borderWidth = 2
        ball.masksToBounds = true
        ball.backgroundColor = CGColor(gray: 0.12, alpha: 1)
        label.font = LyricsView.font(14 * unit, .medium); label.fontSize = 14 * unit
        label.foregroundColor = CGColor(gray: 1, alpha: 0.55)
        label.frame = CGRect(x: (Self.start + Self.side + 22) * unit, y: 12 * unit, width: 240 * unit, height: 19 * unit)
        label.opacity = 0
        [glow, path, ball, edge, label].forEach(all.addSublayer)
        paint()
    }

    required init?(coder: NSCoder) { fatalError() }

    private var centre: CGPoint { CGPoint(x: 14 * unit, y: 14 * unit) }
    override func viewDidMoveToWindow() { super.viewDidMoveToWindow(); label.contentsScale = scale; if window == nil { ticker.stop(); back?.invalidate() } }
    private var scale: CGFloat { window?.backingScaleFactor ?? 2 }

    private func paint() {
        CATransaction.begin(); CATransaction.setAnimationDuration(0.6)
        func c(_ a: CGFloat) -> CGColor { colour.cg.copy(alpha: a)! }
        glow.colors = [c(0.59), c(0.22), c(0)]
        path.borderColor = c(0.25); edge.borderColor = c(0.59)
        CATransaction.commit()
    }

    // Songs

    /// The songs have changed.
    func set(_ songs: [Spotify.Song], _ place: Int?, demo: Bool = false) {
        let place = place ?? -1
        // The same song may be in the queue and in the list of earlier ones; the one nearer to now keeps the plain name.
        var made = [String](repeating: "", count: songs.count), taken = Set<String>()
        for i in Array(songs.indices.filter { $0 >= place }) + songs.indices.filter({ $0 < place }).reversed() {
            var id = "\(songs[i].artist)|\(songs[i].title)".lowercased()
            while !taken.insert(id).inserted { id += "+" }
            made[i] = id
        }
        let was = ids.indices.contains(self.place) ? ids[self.place] : nil, now = made.indices.contains(place) ? made[place] : nil
        let other = was != now
        // Another song plays, so the wheel is there and no longer where the person turned it.
        if other { offset = 0; if browsed { browse(false) } }
        self.songs = songs; ids = made; self.place = place; self.demo = demo
        ahead = place >= 0 && place + 1 < songs.count
        offset = songs.isEmpty ? 0 : min(max(offset, min(0, -place)), max(0, songs.count - 1 - place))
        isHidden = songs.isEmpty
        arrange(0, Self.turnTime, other)
    }

    private func browse(_ on: Bool) {
        browsed = on; wheel = 0
        back?.invalidate(); back = nil
        if on { wait() }
    }

    private func wait() {
        back?.invalidate()
        let t = Timer(timeInterval: patience, repeats: false) { [weak self] _ in self?.rest() }
        RunLoop.main.add(t, forMode: .common)
        back = t
    }

    /// Turns the wheel: forward to the songs to come, back to earlier ones. Trackpads send small parts of a step.
    func turn(_ by: Double) {
        if songs.isEmpty || place < 0 { return }
        if browsed { wait() } else { browse(true) }
        if wheel * by < 0 { wheel = 0 }
        wheel += by
        let whole = wheel.rounded(.towardZero)
        wheel -= whole
        let to = min(max(offset + Int(whole), -place), songs.count - 1 - place), steps = to - offset
        offset = to
        arrange(steps, Self.wheelTime)
    }

    /// Turns back to the song that plays.
    func rest() {
        guard browsed else { return }
        let by = -offset
        offset = 0
        browse(false)
        arrange(by, Self.backTime)
    }

    /// Plays the song that the wheel has been turned to.
    func choose() { if browsed { pick(at) } }

    private func pick(_ i: Int) {
        guard songs.indices.contains(i), i != place else { return }
        if browsed { wait() }
        clicked(songs[i], i > place)
    }

    /// `by`: how many places the person has turned; 0 when the songs themselves have changed.
    private func arrange(_ by: Int, _ time: Double, _ other: Bool = false) {
        let current = at, fresh = rows.isEmpty, middle = ahead || browsed ? 44.0 : 12.0, way = by == 0 ? Self.step : Double(by) * Self.step
        var wanted = Set<String>(), moved = false
        CATransaction.begin(); CATransaction.setDisableActions(true)
        for r in rows.values { r.from = r.angle; r.fromSeen = r.seen }
        for (i, song) in songs.enumerated() {
            let to = middle + Double(current - i) * Self.step
            if to < Self.first - Self.step || to > Self.last + Self.step { continue }
            let id = ids[i]
            wanted.insert(id)
            let seen = to < Self.first - 1 || to > Self.last ? 0 : i == current ? 1 : max(0.16, 0.62 - 0.11 * Double(abs(i - current) - 1))
            var row = rows[id]
            if row?.song != song {
                // A cover that has just arrived replaces the row where it is.
                let made = Row(song, look(song))
                made.from = row?.from ?? (fresh ? to : to - way); made.fromSeen = row?.fromSeen ?? 0
                row?.look.removeFromSuperlayer()
                all.addSublayer(made.look)
                rows[id] = made
                row = made
            }
            guard let row else { continue }
            if abs(row.from - to) > 0.5 || abs(row.fromSeen - seen) > 0.01 { moved = true }
            row.to = to; row.toSeen = seen
        }
        for (id, r) in rows where !wanted.contains(id) { r.to = r.from + way; r.toSeen = 0; moved = true }
        CATransaction.commit()
        label.string = browsed ? "Click a song to play it" : demo ? "Up next" : "Up next on Spotify"
        label.opacity = ahead || browsed ? 1 : 0
        if moved {
            let spin = self.spin
            if !(fresh || by == 0 && !other) { spinTo += way }
            spinFrom = spin
            since = Player.now(); self.time = time
            ticker.start()
        }
        update()
    }

    private var ease: Double {
        let t = min(1, max(0, (Player.now() - since) / time))
        return time < Self.turnTime ? 1 - pow(1 - t, 3) : t < 0.5 ? 4 * t * t * t : 1 - pow(2 - 2 * t, 3) / 2
    }
    private var spin: Double { spinFrom + (spinTo - spinFrom) * ease }

    /// Puts everything where it belongs now.
    func update() {
        if globe == nil { globe = MoonBall(size: Int(Self.moon * unit * 2 * scale)); ball.contents = globe?.image(spin * 1.5) }
        let t = ease
        CATransaction.begin(); CATransaction.setDisableActions(true)
        for (id, r) in rows {
            r.angle = r.from + (r.to - r.from) * t
            r.seen = r.fromSeen + (r.toSeen - r.fromSeen) * t
            if t >= 1, r.toSeen == 0 { r.look.removeFromSuperlayer(); rows[id] = nil; continue }
            r.look.opacity = Float(r.seen * min(1, max(0, (r.angle - Self.first + 6) / 5)))
            r.look.setAffineTransform(CGAffineTransform(rotationAngle: r.angle * .pi / 180))
        }
        if ticker.on { ball.contents = globe?.image(spin * 1.5) }
        CATransaction.commit()
        if t >= 1 { ticker.stop() }
    }

    /// One song, lying to the right of the moon's middle, so that turning it moves it around the edge.
    private func look(_ song: Spotify.Song) -> CALayer {
        let u = unit, high = (Self.side + 6) * u, all = CALayer(), cover = CALayer(), left = (Self.start + Self.side + 14) * u
        all.anchorPoint = CGPoint(x: 0, y: 0.5)
        all.bounds = CGRect(x: 0, y: 0, width: Self.reach * u, height: high)
        all.position = centre
        all.opacity = 0
        cover.frame = CGRect(x: Self.start * u, y: 3 * u, width: Self.side * u, height: Self.side * u)
        cover.cornerRadius = 4 * u; cover.masksToBounds = true; cover.contentsGravity = .resizeAspectFill
        cover.backgroundColor = CGColor(srgbRed: 0.18, green: 0.17, blue: 0.22, alpha: 1)
        cover.contents = song.picture ?? LyricsView.drawing("\u{266A}", .systemFont(ofSize: 24 * u), NSColor(white: 1, alpha: 0.6), cover.bounds.size, scale)
        cover.allowsEdgeAntialiasing = true
        all.addSublayer(cover)
        func words(_ text: String, _ size: CGFloat, _ weight: NSFont.Weight, _ alpha: CGFloat, _ y: CGFloat) {
            let l = CATextLayer()
            l.string = text; l.font = LyricsView.font(size * u, weight); l.fontSize = size * u; l.contentsScale = scale
            l.foregroundColor = CGColor(gray: 1, alpha: alpha); l.truncationMode = .end
            l.frame = CGRect(x: left, y: y * u, width: Self.text * u, height: size * 1.3 * u)
            all.addSublayer(l)
        }
        if song.artist.isEmpty { words(song.title, 19, .semibold, 1, 16) }
        else { words(song.title, 19, .semibold, 1, 27); words(song.artist, 15, .regular, 0.7, 6) }
        return all
    }

    // Mouse

    /// What is at a point of this view: a song's place, or the place the wheel is at for the moon itself.
    func target(_ p: CGPoint) -> Int? {
        if songs.isEmpty { return nil }
        let x = Double(p.x - centre.x), y = Double(p.y - centre.y), far = hypot(x, y), u = Double(unit)
        if far <= Double(Self.moon) * u { return browsed && at != place ? at : nil }
        guard far >= Double(Self.start) * u, far <= Double(Self.reach) * u else { return nil }
        let angle = atan2(y, x) * 180 / .pi
        guard let hit = rows.filter({ $0.value.seen > 0.1 }).min(by: { abs($0.value.angle - angle) < abs($1.value.angle - angle) }), abs(sin((hit.value.angle - angle) * .pi / 180)) * far <= Double(Self.side / 2 + 3) * u else { return nil }
        guard let i = ids.firstIndex(of: hit.key), i != place else { return nil }
        return i
    }

    /// Everywhere else the mouse belongs to what is behind.
    override func hitTest(_ point: NSPoint) -> NSView? { !isHidden && target(convert(point, from: superview)) != nil ? self : nil }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
    override func mouseDown(with event: NSEvent) {}
    override func mouseUp(with event: NSEvent) { if let i = target(convert(event.locationInWindow, from: nil)) { pick(i) } }

    func stop() { ticker.stop(); back?.invalidate(); back = nil }
}
