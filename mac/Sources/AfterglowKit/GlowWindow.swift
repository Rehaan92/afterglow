import AppKit

/// Light around the edges of one screen. The graphics chip moves it, so it costs the processor almost nothing.
final class GlowWindow: NSPanel {
    private let all = CALayer(), holder = CALayer(), colours = CAGradientLayer(), shape = CALayer()
    private var on = false

    init(_ screen: NSScreen) {
        super.init(contentRect: screen.frame, styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        level = .screenSaver
        collectionBehavior = [.canJoinAllSpaces, .stationary, .ignoresCycle, .fullScreenAuxiliary]
        isOpaque = false
        backgroundColor = .clear
        hasShadow = false
        ignoresMouseEvents = true
        hidesOnDeactivate = false
        isReleasedWhenClosed = false
        let view = NSView(frame: NSRect(origin: .zero, size: screen.frame.size))
        view.layer = all
        view.wantsLayer = true
        contentView = view

        let size = screen.frame.size, reach = hypot(size.width, size.height)
        all.opacity = 0
        holder.frame = CGRect(origin: .zero, size: size)
        shape.frame = holder.frame
        shape.contents = Self.falloff(size)
        holder.mask = shape
        colours.bounds = CGRect(x: 0, y: 0, width: reach, height: reach)
        colours.position = CGPoint(x: size.width / 2, y: size.height / 2)
        colours.startPoint = CGPoint(x: 0, y: 0.5)
        colours.endPoint = CGPoint(x: 1, y: 0.5)
        colours.setAffineTransform(CGAffineTransform(rotationAngle: 0.6))
        holder.addSublayer(colours)
        all.addSublayer(holder)
        setFrame(screen.frame, display: false)
    }

    override var canBecomeKey: Bool { false }

    func show(_ on: Bool, _ pair: ColourPair) {
        CATransaction.begin()
        CATransaction.setAnimationDuration(1)
        colours.colors = [pair.a.cg, pair.b.cg]
        all.opacity = on ? 1 : 0
        CATransaction.commit()
        if on == self.on { return }
        self.on = on
        if on {
            orderFrontRegardless()
            if !NSWorkspace.shared.accessibilityDisplayShouldReduceMotion {
                let turn = CABasicAnimation(keyPath: "transform.rotation.z")
                turn.byValue = 2 * Double.pi; turn.duration = 26; turn.repeatCount = .infinity
                colours.add(turn, forKey: "turn")
                let breath = CABasicAnimation(keyPath: "opacity")
                breath.fromValue = 0.66; breath.toValue = 1; breath.duration = 1.6; breath.autoreverses = true; breath.repeatCount = .infinity
                breath.timingFunction = CAMediaTimingFunction(name: .easeInEaseOut)
                holder.add(breath, forKey: "breath")
            }
        } else {
            DispatchQueue.main.asyncAfter(deadline: .now() + 1.1) { [weak self] in
                guard let self, !self.on else { return }
                self.colours.removeAllAnimations(); self.holder.removeAllAnimations(); self.orderOut(nil)       // nothing left to draw
            }
        }
    }

    /// How strong the light is at each place. A quarter of the size is enough, because it is smooth.
    static func falloff(_ size: CGSize) -> CGImage {
        let w = max(1, Int(size.width / 4)), h = max(1, Int(size.height / 4)), halfW = Double(size.width) / 2, halfH = Double(size.height) / 2
        let small = Double(min(size.width, size.height)), near = small * 0.07, far = small * 0.17, round = far * 0.6
        var bytes = [UInt8](repeating: 0, count: w * h * 4)
        for y in 0..<h {
            for x in 0..<w {
                // Distance to the edge of a rounded rectangle
                let qx = abs((Double(x) + 0.5) * 4 - halfW) - halfW + round, qy = abs((Double(y) + 0.5) * 4 - halfH) - halfH + round
                let inside = -(hypot(max(qx, 0), max(qy, 0)) + min(max(qx, qy), 0) - round)
                func part(_ reach: Double) -> Double { let f = min(1, max(0, 1 - inside / reach)); return f * f * f }
                let v = 1 - (1 - part(far) * 0.6) * (1 - part(near) * 0.7) * (1 - part(6) * 0.8)
                if v <= 0 { continue }
                // The noise is less than one step of brightness; it breaks up bands in the faint part.
                bytes[(y * w + x) * 4 + 3] = UInt8(min(255, v * 255 + Double((x * 7 + y * 13) % 16) / 16))
            }
        }
        let provider = CGDataProvider(data: Data(bytes) as CFData)!
        return CGImage(width: w, height: h, bitsPerComponent: 8, bitsPerPixel: 32, bytesPerRow: w * 4, space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGBitmapInfo(rawValue: CGImageAlphaInfo.premultipliedLast.rawValue), provider: provider, decode: nil, shouldInterpolate: true, intent: .defaultIntent)!
    }
}
