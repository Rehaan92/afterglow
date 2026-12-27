import AppKit

/// The lyrics over the normal desktop. Clicks go through them, and nothing is drawn while there is nothing to sing.
final class DesktopLyrics: NSPanel {
    private let stage: LyricsStage, canvas = CALayer(), hint = CATextLayer(), frameLayer = CALayer(), settings = Settings.shared
    private var ticker: Ticker!, slow: Timer?, last = 0.0, fade = 0.0, hintUntil = 0.0, emptySince = 0.0
    private struct Key: Equatable { var style: LyricsStyle, font: String, text: Double, size: Double }
    private struct Spot: Equatable { var across: Double, down: Double, size: Double, style: LyricsStyle, opacity: Double, screen: String? }
    private var key: Key?, spot: Spot?
    private(set) var on: NSScreen?
    private var player: Player { .shared }
    /// The full-screen view covers the same screen and shows the lyrics itself, or the Mac is locked.
    var covered = false { didSet { if covered != oldValue { wake() } } }

    init() {
        let root = CALayer()
        canvas.isGeometryFlipped = true; canvas.anchorPoint = .zero
        root.addSublayer(canvas)
        var ask: () -> StageLayout? = { nil }
        stage = LyricsStage(bare: true) { ask() }
        super.init(contentRect: NSRect(x: 0, y: 0, width: 100, height: 100), styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        ask = { [weak self] in self?.arrange() }
        level = .statusBar
        collectionBehavior = [.canJoinAllSpaces, .stationary, .ignoresCycle, .fullScreenAuxiliary]
        isOpaque = false; backgroundColor = .clear; hasShadow = false
        ignoresMouseEvents = true; hidesOnDeactivate = false; isReleasedWhenClosed = false
        let view = NSView(frame: .zero)
        view.layer = root
        view.wantsLayer = true
        contentView = view
        stage.onPicture = true
        canvas.addSublayer(stage.layer)
        frameLayer.borderColor = CGColor(gray: 1, alpha: 0.6); frameLayer.borderWidth = 2; frameLayer.cornerRadius = 16
        frameLayer.backgroundColor = CGColor(srgbRed: 0.07, green: 0.067, blue: 0.094, alpha: 0.5)
        hint.string = "Lyrics appear here"; hint.alignmentMode = .center
        frameLayer.addSublayer(hint)
        frameLayer.isHidden = true
        canvas.addSublayer(frameLayer)
        ticker = Ticker(view) { [weak self] in self?.step() }
        settingsChanged()
        hintUntil = 0
    }

    override var canBecomeKey: Bool { false }

    /// Share of the screen each style needs, at normal size.
    private static func need(_ style: LyricsStyle) -> (Double, Double) {
        switch style {
        case .fisheye: return (0.46, 0.40)
        case .chat: return (0.42, 0.42)
        case .constellation: return (0.62, 0.50)
        case .poster: return (0.40, 0.42)
        case .focus: return (0.62, 0.24)
        }
    }

    /// The window's place, always completely on the screen.
    static func area(_ screen: CGRect, _ c: Choices, _ style: LyricsStyle) -> CGRect {
        let (wide, high) = need(style), sw = Double(screen.width), sh = Double(screen.height)
        // On a tall screen the words need more of its width and less of its height.
        let shape = limit(sw / sh / 1.6, 0.4, 1.6), w = sw * limit(wide / shape * c.desktopSize, 0.2, 0.96), h = sh * limit(high * min(1, shape) * c.desktopSize, 0.1, 0.9), edge = 14.0
        return CGRect(x: Double(screen.minX) + edge + (sw - w - 2 * edge) * c.desktopAcross, y: Double(screen.maxY) - edge - h - (sh - h - 2 * edge) * c.desktopDown, width: w, height: h)
    }

    func place() {
        let c = settings.choices
        guard let screen = NSScreen.screens.first(where: { Screens.key($0) == c.desktopScreen }) ?? NSScreen.screens.first else { return }
        on = screen
        setFrame(Self.area(screen.frame, c, settings.look.style), display: false)
        CATransaction.begin(); CATransaction.setDisableActions(true)
        let r = CGRect(origin: .zero, size: frame.size), text = min(30, r.height * 0.3)
        canvas.bounds = r; canvas.position = .zero
        stage.layer.frame = r
        frameLayer.frame = r.insetBy(dx: 2, dy: 2)
        hint.font = LyricsView.font(text, .semibold); hint.fontSize = text; hint.contentsScale = screen.backingScaleFactor
        hint.frame = CGRect(x: 0, y: (r.height - text * 1.3) / 2, width: r.width - 4, height: text * 1.3)
        CATransaction.commit()
        alphaValue = c.desktopOpacity
    }

    private func arrange() -> StageLayout? {
        guard let on else { return nil }
        let w = Double(frame.width), h = Double(frame.height), u = max(0.4, min(on.frame.height / 1080, on.frame.width / 1700)) * settings.choices.desktopSize * 0.62
        return StageLayout(width: w, height: h, unit: u, free: CGRect(x: 22 * u, y: 4 * u, width: max(10, w - 44 * u), height: max(10, h - 8 * u)), middleY: h / 2, taken: [], face: TextFace.find(settings.look.font), textSize: settings.look.textSize, scale: Double(on.backingScaleFactor))
    }

    func settingsChanged() {
        let l = settings.look, c = settings.choices
        let k = Key(style: l.style, font: l.font, text: l.textSize, size: c.desktopSize), s = Spot(across: c.desktopAcross, down: c.desktopDown, size: c.desktopSize, style: l.style, opacity: c.desktopOpacity, screen: c.desktopScreen)
        if k != key { key = k; stage.reset() }
        if s != spot { spot = s; place(); hintUntil = Player.now() + 2.5 }
        wake()
    }

    /// Something changed: look whether there is anything to show.
    func wake() {
        stage.set(player.timeline)
        emptySince = Player.now()
        slow?.invalidate(); slow = nil
        if !isVisible { orderFrontRegardless() }
        if !ticker.on { last = Player.now(); ticker.start() }
    }

    private func step() {
        let now = Player.now()
        if now - last < 0.0125 { return }
        let dt = limit(now - last, 0, 0.3), playing = player.steady && !covered
        last = now
        CATransaction.begin(); CATransaction.setDisableActions(true)
        defer { CATransaction.commit() }
        fade = limit(fade + (playing ? dt : -dt) / 0.45)
        if fade == 0, !playing { stage.clear() } else { stage.update(player.lyricsTime, player.track, settings.look.style, player.shown, open: true, drawing: true) }
        stage.layer.opacity = Float(smooth(fade))
        let empty = stage.current == nil && !stage.busy, hinting = now < hintUntil && empty
        frameLayer.isHidden = !hinting
        if !empty || hinting { emptySince = now; return }
        if now - emptySince < 0.5 { return }
        // Nothing to show: look for the next line now and then, and not at all while the music is paused.
        ticker.stop()
        if !playing { slow?.invalidate(); slow = nil }
        else if slow == nil {
            slow = Timer.scheduledTimer(withTimeInterval: 0.05, repeats: true) { [weak self] _ in self?.step(); if self?.stage.current != nil { self?.wake() } }
        }
    }

    override func close() { ticker.stop(); slow?.invalidate(); super.close() }
}

/// Which screen shows what.
enum Screens {
    /// A name to remember a screen by. Two of the same kind are told apart by their order.
    static func key(_ s: NSScreen) -> String {
        let same = NSScreen.screens.filter { $0.localizedName == s.localizedName }
        return same.count < 2 ? s.localizedName : "\(s.localizedName) \((same.firstIndex(of: s) ?? 0) + 1)"
    }
    private static func builtIn(_ s: NSScreen) -> Bool { (s.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? NSNumber).map { CGDisplayIsBuiltin($0.uint32Value) != 0 } ?? false }

    /// The screens with the controls and with the lyrics in two-screen mode, or nil while it is off or there is only one screen.
    static func two(_ c: Choices) -> (control: NSScreen, stage: NSScreen)? {
        let all = NSScreen.screens
        guard c.twoScreens, all.count > 1 else { return nil }
        // The laptop's own screen has the controls. On a desktop Mac, the one with the menu bar.
        let one = all.first(where: builtIn) ?? all[0], other = all.first { $0 != one }!
        return c.swapped ? (other, one) : (one, other)
    }

    static func problem(_ c: Choices) -> String? {
        if !c.twoScreens || NSScreen.screens.count > 1 { return nil }
        return "Only one screen can be used. Plug in your monitor, and in System Settings > Displays choose \u{201C}Extended display\u{201D}, not \u{201C}Mirror\u{201D}. Two screens then starts by itself."
    }

    /// What each screen shows while the lyrics are open. `near`: the screen the person is at, which has the lyrics when no other screen was chosen for them.
    static func roles(_ c: Choices, near: NSScreen?) -> [(screen: NSScreen, role: ViewRole)] {
        if let (control, stage) = two(c) { return [(control, .controls), (stage, .stage)] + others(c, [control, stage]) }
        let all = NSScreen.screens
        let main = all.first { c.screens[key($0)] == .lyrics } ?? near.flatMap { n in all.first { $0 == n && c.screens[key($0)] != .off } } ?? all.first
        guard let main else { return [] }
        return [(main, .lyrics)] + others(c, [main])
    }
    private static func others(_ c: Choices, _ taken: [NSScreen]) -> [(screen: NSScreen, role: ViewRole)] {
        NSScreen.screens.filter { !taken.contains($0) }.compactMap { s in
            switch c.screens[key(s)] {
            case .lyrics: return (s, .stage)
            case .albumArt: return (s, .albumArt)
            case .cover: return (s, .cover)
            default: return nil
            }
        }
    }
    /// Every screen has the light, unless it is switched off there.
    static func lit(_ c: Choices) -> [NSScreen] { NSScreen.screens.filter { c.screens[key($0)] != .off } }
}
