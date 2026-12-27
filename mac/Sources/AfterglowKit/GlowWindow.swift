import AppKit
import Metal

/// The light around the edges of one screen. Clicks go through it.
final class GlowWindow: NSPanel {
    let display: NSScreen, light: CAMetalLayer?

    init(_ screen: NSScreen) {
        display = screen
        light = Gpu.shared?.layer(solid: false)
        super.init(contentRect: screen.frame, styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        level = .screenSaver
        collectionBehavior = [.canJoinAllSpaces, .stationary, .ignoresCycle, .fullScreenAuxiliary]
        isOpaque = false
        backgroundColor = .clear
        hasShadow = false
        ignoresMouseEvents = true
        hidesOnDeactivate = false
        isReleasedWhenClosed = false
        let view = NSView(frame: NSRect(origin: .zero, size: screen.frame.size)), root = CALayer()
        view.layer = root
        view.wantsLayer = true
        if let light {
            // Such soft light needs only one pixel for each point.
            light.frame = view.bounds
            light.contentsScale = 1
            light.contentsGravity = .resize
            light.drawableSize = screen.frame.size
            root.addSublayer(light)
        }
        contentView = view
        setFrame(screen.frame, display: false)
    }

    override var canBecomeKey: Bool { false }

    static func image(_ size: CGSize, _ l: Look, _ pair: ColourPair, bass: Double, beat: Double) -> CGImage? { Glow.image(size, l, pair, bass: bass, beat: beat) }
}

/// Runs the light on all screens. Nothing is drawn once it has faded out, or while it stands still.
final class Glow {
    /// How strong the light stays while a song is paused and the full-screen view is open.
    private static let rest = 0.36, fadeIn = 0.8, fadeOut = 1.0

    /// Set while the full-screen view is open.
    var restWhenPaused = false
    /// Set while the Mac is locked or its screen is off.
    var suspended = false
    private(set) var windows: [GlowWindow] = []
    private var ticker: Ticker?, fade = 0.0, lap = 0.0, motion = 0.0, flare = 0.0, drive = 0.0, travel = 0.0, wave = 0.0, flashing = 0.0, last = 0.0
    private var travelMode = GlowMode.liquid
    private let beats = BeatFlash(), bass = Sound.Listener(), settings: Settings
    private var player: Player { .shared }

    init(_ settings: Settings = .shared) { self.settings = settings }

    /// Brightens the light for a moment, when the cover wakes up.
    func flareUp() { if fade > 0 { flare = 1 } }

    /// Someone who asked the Mac for less movement gets a still light.
    private var mode: GlowMode { NSWorkspace.shared.accessibilityDisplayShouldReduceMotion ? .still : settings.look.mode }
    private var wanted: Bool { settings.look.glow && !suspended && player.steady }
    private var goal: Double { wanted ? 1 : settings.look.glow && !suspended && restWhenPaused && player.track != nil ? Self.rest : 0 }

    /// Screens were added, removed or changed, or one of them should have no light.
    func arrange(_ screens: [NSScreen]) {
        if windows.map(\.display.frame) == screens.map(\.frame), windows.count == screens.count { return }
        ticker?.stop(); ticker = nil
        windows.forEach { $0.orderOut(nil) }
        windows = screens.map(GlowWindow.init)
        refresh()
    }

    /// Call after anything that may affect the light.
    func refresh() {
        guard let first = windows.first else { return }
        if ticker == nil { ticker = Ticker(first.contentView!) { [weak self] in self?.tick() } }
        if wanted, mode != .still { bass.start() } else { bass.stop() }
        if fade == 0, goal == 0 { return }
        if ticker?.on != true {
            last = Player.now()
            for w in windows where !w.isVisible { w.orderFrontRegardless() }
            ticker?.start()
        }
    }

    private func tick() {
        let now = Player.now()
        if now - last < 0.0125 { return }
        let dt = min(now - last, 0.1), on = wanted, goal = self.goal
        last = now
        fade = fade < goal ? min(goal, fade + dt / Self.fadeIn) : max(goal, fade - dt / Self.fadeOut)
        motion = limit(motion + (on ? dt / Self.fadeIn : -dt / Self.fadeOut))
        let (values, reach) = look(dt)
        for w in windows { draw(w, values, reach) }
        if fade == 0, goal == 0 {
            ticker?.stop()
            windows.forEach { $0.orderOut(nil) }
        } else if fade == goal, flare == 0, !player.shown.active, on ? mode == .still && motion == 1 && travel == 0 && flashing == 0 : motion == 0 {
            ticker?.stop()          // it stands still, so there is nothing to draw until something changes
        }
    }

    /// The light of this moment, and how far it reaches.
    private func look(_ dt: Double) -> ([Four], Double) {
        let l = settings.look, mode = self.mode, travels = mode == .chase || mode == .split || mode == .liquid, power = l.intensity
        var bass = mode == .still ? 0.3 * motion : self.bass.next(dt) * motion
        // The speed follows the beat through a slower filter: it surges with the music without jerking.
        drive += (bass - drive) * (1 - exp(-dt / 0.18))
        let speed: Double
        switch mode {
        case .chase: speed = (0.55 + 2.2 * drive) / 9
        case .split: speed = (0.55 + 2.2 * drive) / 13
        case .liquid: speed = (0.65 + 1.5 * drive) / 13
        case .pulse, .flash: speed = 1 / 52
        case .still: speed = 0
        }
        lap = (lap + dt * motion * speed).truncatingRemainder(dividingBy: 1)
        travel = limit(travel + (travels && wanted ? dt : -dt) / 0.8)
        wave = (wave + dt * motion * (0.16 + 0.34 * drive)).truncatingRemainder(dividingBy: 1000)
        flare *= exp(-dt / 0.9)
        if flare < 0.005 { flare = 0 }
        // Between beats the border is dim and even; a strong beat lifts all of it at once.
        flashing = limit(flashing + (mode == .flash ? dt : -dt) / 0.6)
        let beat = mode == .flash ? beats.next(bass, dt) * (l.flashOn ? l.flashStrength : 0) * motion : 0
        if mode == .flash { bass = 0 }
        if travels { travelMode = mode }            // so that leaving Chase fades from Chase
        return Self.values(l, player.shown.current, travelMode, bass: bass, beat: beat, flare: flare, strength: smooth(fade) * power, lap: lap, travel: travel, wave: wave, flashing: flashing)
    }

    /// The numbers for the graphics chip.
    static func values(_ l: Look, _ pair: ColourPair, _ mode: GlowMode, bass: Double, beat: Double = 0, flare: Double = 0, strength: Double, lap: Double, travel: Double, wave: Double, flashing: Double = 0) -> ([Four], Double) {
        let line = mix(0.72 + 0.4 * bass, 0.34 + 0.75 * beat, flashing), halo = mix(0.34 + 0.5 * bass, 0.20 + 0.85 * beat, flashing)
        // The waves of Liquid reach much further than an even line, and are thin again in between.
        let liquid = mode == .liquid, thick = liquid ? 3.6 : 1, wide = liquid ? 1.9 : 1, reach = l.spread * 1.3 + l.thickness * 3
        let thickness: Double = l.thickness * thick * (0.75 + (liquid ? 0.35 : 0.9) * bass + 0.7 * beat + 0.5 * flare)
        let length: Double = l.spread * wide * (0.24 + (liquid ? 0.08 : 0.20) * bass + (liquid ? 0.12 : 0.24) * beat + 0.08 * flare)
        let kind: Double = mode == .chase ? 1 : mode == .split ? 2 : liquid ? 3 : 0
        return ([Four(0, 0, 14, reach), Four(pair.a, l.balance), Four(l.twoColours ? pair.b : pair.a, kind), Four(lap, smooth(travel), wave, min(1, bass + 0.5 * flare)),
                 Four(thickness, length, min(1, strength * (line + 0.4 * flare)), strength * (halo + 0.4 * flare))], reach)
    }

    private func draw(_ w: GlowWindow, _ values: [Four], _ reach: Double) {
        guard let gpu = Gpu.shared, let layer = w.light, let drawable = layer.nextDrawable(), let buffer = gpu.queue.makeCommandBuffer() else { return }
        Self.paint(gpu, buffer, drawable.texture, w.frame.size, values, reach)
        buffer.present(drawable)
        buffer.commit()
    }

    /// Draws only along the edges; the middle of the screen stays empty.
    static func paint(_ gpu: Gpu, _ buffer: MTLCommandBuffer, _ to: MTLTexture, _ size: CGSize, _ values: [Four], _ reach: Double) {
        guard let brush = gpu.pass(buffer, to) else { return }
        let w = Double(size.width), h = Double(size.height), deep = min(reach.rounded(.up), min(w, h) / 2)
        var u = values
        u[0] = Four(w, h, 14, min(reach, min(w, h) / 2))
        for (x, y, a, b) in [(w / 2, deep / 2, w, deep), (w / 2, h - deep / 2, w, deep), (deep / 2, h / 2, deep, h - 2 * deep), (w - deep / 2, h / 2, deep, h - 2 * deep)] {
            brush.rect("edge", size, CGPoint(x: x, y: y), CGSize(width: a / 2, height: b / 2), u)
        }
        brush.end()
    }

    /// For the checks and pictures: the light on a screen of this size.
    static func image(_ size: CGSize, _ l: Look, _ pair: ColourPair, bass: Double = 0.4, lap: Double = 0.1, beat: Double = 0) -> CGImage? {
        guard let gpu = Gpu.shared, let t = gpu.target(Int(size.width), Int(size.height)), let b = gpu.queue.makeCommandBuffer() else { return nil }
        let flash = l.mode == .flash, travels = l.mode != .still && l.mode != .pulse && !flash
        let (v, reach) = values(l, pair, l.mode, bass: flash ? 0 : bass, beat: beat, strength: l.intensity, lap: lap, travel: travels ? 1 : 0, wave: 0.3, flashing: flash ? 1 : 0)
        paint(gpu, b, t, size, v, reach)
        b.commit(); b.waitUntilCompleted()
        return gpu.image(t)
    }
}
