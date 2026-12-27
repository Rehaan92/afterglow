import AppKit
import ImageIO
import Metal
import simd

typealias Place3 = SIMD3<Double>

/// The planets and pictures that are part of the app, and the person's own photos.
public enum Heavens {
    struct Body {
        /// Colour of the air, or of the light at the edge, and how far it reaches, 1 for the Earth.
        let glow: RGB, air: Double
        /// Size and distance from the Sun in the solar system view.
        let size: Double, orbit: Double
    }
    static let order: [SpaceBody] = [.sun, .mercury, .venus, .earth, .moon, .mars, .jupiter, .saturn, .uranus, .neptune, .pluto]
    static let all: [SpaceBody: Body] = {
        func b(_ r: Double, _ g: Double, _ b: Double, _ air: Double, _ size: Double, _ orbit: Double) -> Body { Body(glow: RGB(r / 255, g / 255, b / 255), air: air, size: size, orbit: orbit) }
        return [
            .sun: b(255, 150, 50, 4, 3.1, 0), .mercury: b(214, 204, 194, 0.45, 0.42, 5.2), .venus: b(255, 214, 140, 1.1, 0.66, 6.9), .earth: b(96, 168, 255, 1, 0.7, 8.8),
            .moon: b(206, 218, 255, 0.5, 0.2, 0), .mars: b(255, 150, 104, 0.7, 0.54, 10.8), .jupiter: b(255, 206, 164, 0.9, 1.7, 14.2), .saturn: b(250, 222, 170, 0.9, 1.35, 18.4),
            .uranus: b(160, 238, 246, 1, 1.0, 22), .neptune: b(92, 142, 255, 1, 0.98, 25.2), .pluto: b(236, 206, 188, 0.6, 0.32, 27.8),
        ]
    }()
    /// Those that go around the Sun, from the nearest to the furthest.
    static let planets = order.filter { all[$0]!.orbit > 0 }

    /// Where the pictures are.
    public static var folder: URL? = Bundle.main.resourceURL?.appendingPathComponent("sky")
    static var credits: String { folder.flatMap { try? String(contentsOf: $0.appendingPathComponent("CREDITS.txt"), encoding: .utf8) } ?? "" }

    /// Another planet than the one before.
    static func another(_ now: SpaceBody) -> SpaceBody { order.filter { $0 != now }.randomElement()! }

    // ---- reading ----

    /// A picture, not wider or higher than needed. Phones save photos lying on their side with a note on how to turn them; that is followed.
    static func read(_ file: URL, _ size: Int) -> CGImage? {
        guard let s = CGImageSourceCreateWithURL(file as CFURL, nil) else { return nil }
        return CGImageSourceCreateThumbnailAtIndex(s, 0, [kCGImageSourceCreateThumbnailFromImageAlways: true, kCGImageSourceCreateThumbnailWithTransform: true, kCGImageSourceThumbnailMaxPixelSize: size, kCGImageSourceShouldCacheImmediately: true] as CFDictionary)
    }

    static func picture(_ name: String, _ size: Int) -> CGImage? { folder.flatMap { read($0.appendingPathComponent(name == "ring" ? "ring.png" : name + ".jpg"), size) } }

    private static var small: [String: NSImage] = [:]
    /// A little picture for the menus: a file name of the app, or one of the photos.
    static func thumb(_ name: String, photo: Bool = false) -> NSImage? {
        if let there = small[name] { return there }
        let image = photo ? read(photoFolder.appendingPathComponent(name), 240) : picture("thumb-" + name, 320)
        guard let image else { return nil }
        let made = NSImage(cgImage: image, size: NSSize(width: image.width / 2, height: image.height / 2))
        small[name] = made
        return made
    }

    private static let shelf = NSMapTable<NSString, AnyObject>.strongToWeakObjects(), lock = NSLock()
    /// A map on the graphics chip. Several screens can share one; it goes when nobody shows it any more. Call it away from the main thread.
    static func map(_ name: String, _ size: Int) -> MTLTexture? {
        let key = "\(name) \(size)" as NSString
        lock.lock()
        let there = shelf.object(forKey: key) as? MTLTexture
        lock.unlock()
        if let there { return there }
        guard let gpu = Gpu.shared, let image = picture(name, size), let t = gpu.texture(image) else { return nil }
        lock.lock(); shelf.setObject(t, forKey: key); lock.unlock()
        return t
    }

    // ---- photos ----

    static var photoFolder: URL = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0].appendingPathComponent("Afterglow/photos")

    /// Copies a photo into the app's folder, so that it stays when the original is moved. Returns its name there, or nil if it is not a picture.
    static func add(_ file: URL) -> String? {
        guard let s = CGImageSourceCreateWithURL(file as CFURL, nil), CGImageSourceGetCount(s) > 0, read(file, 32) != nil else { return nil }
        let name = UUID().uuidString.prefix(12).lowercased() + "." + file.pathExtension.lowercased()
        do {
            try FileManager.default.createDirectory(at: photoFolder, withIntermediateDirectories: true)
            try FileManager.default.copyItem(at: file, to: photoFolder.appendingPathComponent(name))
            return name
        } catch { NSLog("Afterglow: %@", "\(error)"); return nil }
    }

    /// Deletes the app's copy, never the original.
    static func drop(_ name: String) {
        small[name] = nil
        if !name.isEmpty, !name.contains("/") { try? FileManager.default.removeItem(at: photoFolder.appendingPathComponent(name)) }
    }

    /// The luminance that all but the brightest few parts stay below. The poles of a planet are hardly in sight, so they do not count.
    static func brightness(_ image: CGImage, planet: Bool = false, share: Double = 0.92) -> Double {
        let w = 64, h = 32
        guard let c = Canvas.make(w, h, down: false) else { return 0.3 }
        c.draw(image, in: CGRect(x: 0, y: 0, width: w, height: h))
        guard let p = c.data?.assumingMemoryBound(to: UInt8.self) else { return 0.3 }
        var all = (0..<w * h).map { RGB(Double(p[$0 * 4]) / 255, Double(p[$0 * 4 + 1]) / 255, Double(p[$0 * 4 + 2]) / 255).luminance }
        if planet { all = Array(all[all.count / 5..<all.count * 4 / 5]) }
        all.sort()
        return all[Int(Double(all.count) * share)]
    }

    // ---- stars ----

    /// Stars, always the same ones. They are drawn dot by dot, so there is no picture to load.
    static func stars(_ w: Int, _ h: Int, _ many: Double) -> MTLTexture? {
        var px = [UInt8](repeating: 0, count: w * h * 4), dice = Dice(7)
        for i in stride(from: 3, to: px.count, by: 4) { px[i] = 255 }
        px.withUnsafeMutableBufferPointer { px in
            for _ in 0..<Int(Double(w * h) / 1500 * many) {
                let x: Double = dice.roll() * Double(w), y: Double = dice.roll() * Double(h), size: Double = pow(dice.roll(), 9)
                let glow: Double = 0.20 + 0.42 * dice.roll() + 0.6 * size, warm: Double = dice.roll(), radius: Double = 0.55 + 1.15 * size
                let red: Double = 0.72 + 0.28 * warm, blue: Double = 0.72 + 0.28 * (1 - warm)
                for yy in max(0, Int(y) - 3)...min(h - 1, Int(y) + 3) {
                    for xx in max(0, Int(x) - 3)...min(w - 1, Int(x) + 3) {
                        let dx: Double = Double(xx) - x, dy: Double = Double(yy) - y, i: Int = (yy * w + xx) * 4
                        let a: Double = 255 * glow * exp(-(dx * dx + dy * dy) / (radius * radius))
                        add(px, i, a * red); add(px, i + 1, a * 0.86); add(px, i + 2, a * blue)
                    }
                }
            }
        }
        return Gpu.shared?.texture(bytes: px, w, h)
    }

    private static func add(_ px: UnsafeMutableBufferPointer<UInt8>, _ i: Int, _ by: Double) { px[i] = UInt8(min(255, Double(px[i]) + by)) }

    /// One layer of a clear night, square. With `sky` it has the dark blue behind the stars; the other layers are transparent. `dot`: pixels for one point of the screen.
    static func night(_ n: Int, _ dot: Double, _ seed: Int, _ count: Double, _ small: Double, _ large: Double, sky: Bool) -> MTLTexture? {
        var px = [UInt8](repeating: 0, count: n * n * 4)
        px.withUnsafeMutableBufferPointer { px in
            let all = px
            if sky {
                DispatchQueue.concurrentPerform(iterations: n) { y in
                    var dice = Dice(y)
                    for x in 0..<n {
                        // Two faint clouds of light. The noise keeps such dark colours from showing as steps.
                        let u: Double = Double(x) / Double(n) - 0.5, v: Double = Double(y) / Double(n) - 0.5, band: Double = u * 0.5 + v * 0.86 + 0.05 * sin(u * 9)
                        let far: Double = (u - 0.12) * (u - 0.12) + (v + 0.1) * (v + 0.1), cloud: Double = exp(-band * band * 26), spot: Double = exp(-far * 14)
                        let i: Int = (y * n + x) * 4, noise: Double = dice.roll()
                        all[i] = UInt8(7 + 17 * cloud + 23 * spot + noise)
                        all[i + 1] = UInt8(10 + 21 * cloud + 7 * spot + noise)
                        all[i + 2] = UInt8(20 + 46 * cloud + 26 * spot + noise)
                        all[i + 3] = 255
                    }
                }
            }
            var dice = Dice(seed)
            for _ in 0..<Int(count * Double(n) / dot / 2264) {               // more on a large screen
                let cx: Double = dice.roll() * Double(n), cy: Double = dice.roll() * Double(n), rare: Double = pow(dice.roll(), 5), radius: Double = max(0.55, (small + (large - small) * rare) * dot)
                let chance: Double = dice.roll(), power: Double = sky ? 0.30 + 0.6 * chance : 0.7 + 0.3 * chance, warm: Double = dice.roll(), reach: Int = Int((radius * 5).rounded(.up))
                let red: Double = 0.72 + 0.28 * warm, blue: Double = 1 - 0.35 * warm
                for y in max(0, Int(cy) - reach)..<min(n, Int(cy) + reach) {
                    for x in max(0, Int(cx) - reach)..<min(n, Int(cx) + reach) {
                        let d: Double = hypot(Double(x) - cx, Double(y) - cy) / radius, halo: Double = sky ? 0 : 0.26 * exp(-d * 1.1)
                        let a: Double = 255 * power * (exp(-d * d) + halo)
                        if a < 1 { continue }
                        let i: Int = (y * n + x) * 4
                        add(px, i, a * red); add(px, i + 1, a * 0.88); add(px, i + 2, a * blue)
                        if !sky { add(px, i + 3, a) }
                    }
                }
            }
        }
        return Gpu.shared?.texture(bytes: px, n, n)
    }
}

extension Gpu {
    /// Copies pixels (red, green, blue, alpha) to the graphics chip.
    func texture(bytes: [UInt8], _ w: Int, _ h: Int) -> MTLTexture? {
        let d = MTLTextureDescriptor.texture2DDescriptor(pixelFormat: .rgba8Unorm, width: w, height: h, mipmapped: true)
        guard let t = device.makeTexture(descriptor: d) else { return nil }
        t.replace(region: MTLRegionMake2D(0, 0, w, h), mipmapLevel: 0, withBytes: bytes, bytesPerRow: w * 4)
        if t.mipmapLevelCount > 1, let b = queue.makeCommandBuffer(), let e = b.makeBlitCommandEncoder() { e.generateMipmaps(for: t); e.endEncoding(); b.commit() }
        return t
    }
}

/// One moment for the pictures behind the words.
struct SpaceMoment {
    /// Seconds of slow turning so far, which stands still when the motion is Still, and the same for the slow drift.
    var turn = 0.0, drift = 0.0
    /// 0 to 1: how strongly the light at the edge follows the bass now.
    var beat = 0.0, dt = 0.0
    var focus: SpaceBody?
}

/// Something that fills the screen behind the words.
class SkyScene {
    let size: CGSize
    /// How bright it gets, 0 to 1. The darkness behind the words follows it.
    var light = 0.3
    /// How far everything had turned when this one came, so that each planet starts with its best side.
    var born = (turn: 0.0, drift: 0.0)
    /// The filters are for space and photos, not for the album cover, which is made ready with its own darkness.
    var plain: Bool { false }
    /// It reaches up to the clock, so it is darker there too.
    var full: Bool { false }
    var lively: Bool { false }
    init(_ size: CGSize) { self.size = size }
    func draw(_ buffer: MTLCommandBuffer, _ to: MTLTexture, _ m: SpaceMoment) {}
}

/// How a ball is turned, as the shader wants it: the ball's own three directions.
private func turned(_ lean: simd_quatd, _ spin: Double) -> [Four] {
    let q = lean * simd_quatd(angle: spin * .pi / 180, axis: Place3(0, 1, 0))
    return [Four(q.act(Place3(1, 0, 0))), Four(q.act(Place3(0, 1, 0))), Four(q.act(Place3(0, 0, 1)))]
}
private func lean(_ x: Double, _ y: Double, _ z: Double, _ angle: Double) -> simd_quatd { simd_quatd(angle: angle * .pi / 180, axis: Place3(x, y, z)) }

/// One planet, large.
final class PlanetScene: SkyScene {
    /// Where the ball is on the screen, and where its light comes from.
    private struct Pose { var x: Double, y: Double, r: Double, sun: Place3, dark: Double, lean: simd_quatd, start: Double }
    private let body: SpaceBody, pose: Pose, speed: Double, map: MTLTexture, night: MTLTexture?, ring: MTLTexture?, stars: MTLTexture, rings: Double

    private static func find(_ body: SpaceBody, _ angle: SpaceAngle, _ w: Double, _ h: Double) -> Pose {
        let small = min(w, h), ring = body == .saturn ? 0.62 : 1
        // The side worth seeing first: the Pacific is less interesting than Africa, and Pluto's heart is on one side only.
        let start: Double = body == .earth ? -20 : body == .mars ? 70 : body == .jupiter ? 130 : 0
        let usual = lean(0, 0, 1, body == .uranus ? 82 : -14) * lean(1, 0, 0, body == .saturn ? 21 : body == .pluto ? 26 : 12)
        switch angle {
        case .horizon:
            let big = max(w * 0.95, h * 0.8), across: simd_quatd
            // The axis lies across the screen, so the ground comes towards you as if you were flying over it, and the poles are never in sight.
            switch body {
            case .saturn: across = lean(0, 0, 1, -10) * lean(1, 0, 0, 33)                                  // high enough above the rings to see them rise behind the planet
            case .jupiter, .neptune, .venus: across = lean(0, 0, 1, -8) * lean(1, 0, 0, -44)               // their bands run along the horizon
            default: across = lean(0, 0, 1, 78)
            }
            return Pose(x: w / 2, y: h * 0.555 + big, r: big, sun: Place3(0.18, 0.80, -0.22), dark: 14, lean: across, start: start + 60)
        case .closeUp: return Pose(x: w * 0.72, y: h * 0.78, r: max(h * 0.88, w * 0.5) * (ring < 1 ? 0.7 : 1), sun: Place3(-0.62, 0.52, 0.58), dark: 6, lean: usual, start: start)
        case .nightSide: return Pose(x: w * 0.5, y: h * 0.52, r: small * 0.40 * ring, sun: Place3(0.86, 0.34, -0.52), dark: 7, lean: usual, start: start - 60)
        case .fullPlanet: return Pose(x: w * 0.5, y: h * 0.55, r: small * 0.385 * ring, sun: Place3(-0.55, 0.36, 0.76), dark: 9, lean: usual, start: start)
        }
    }

    init?(_ body: SpaceBody, _ angle: SpaceAngle, _ size: CGSize, _ scale: Double) {
        let w = Double(size.width), h = Double(size.height), pose = Self.find(body, angle, w, h)
        // One pixel of the map for one of the screen where the ball faces you, as far as the map goes.
        let wide = min(4096, max(1024, Int((2 * .pi * pose.r * scale / 1024).rounded(.up)) * 1024)), across = Int(min(2560, w * scale))
        guard let map = Heavens.map(body.rawValue, wide), let stars = Heavens.stars(across, max(1, Int(Double(across) * h / w)), body == .sun ? 0.3 : 1) else { return nil }
        self.body = body; self.pose = pose; self.map = map; self.stars = stars
        night = body == .earth && angle == .nightSide ? Heavens.map("earth-night", 3072) : nil
        ring = body == .saturn ? Heavens.map("ring", 2048) : nil
        rings = angle == .nightSide ? 0.16 : 0.8
        speed = angle == .horizon ? 0.55 : 1.5
        super.init(size)
        let strong = body == .sun ? 1.1 : angle == .nightSide ? 0.45 : angle == .horizon ? 0.9 : 1
        // The light at the edge is bright too, whatever the planet is like.
        light = max(1.3 * (Heavens.picture(body.rawValue, 128).map { Heavens.brightness($0, planet: true) } ?? 0.3) * strong, angle == .horizon ? 0.52 : angle == .nightSide ? 0.27 : 0.16)
    }

    override func draw(_ buffer: MTLCommandBuffer, _ to: MTLTexture, _ m: SpaceMoment) {
        guard let brush = Gpu.shared?.pass(buffer, to) else { return }
        let w = Double(size.width), h = Double(size.height), about = Heavens.all[body]!, unit = min(w, h), sun = body == .sun
        let a = m.drift * 0.11, on = m.drift > 0 ? min(1, m.drift / 3) : 0, toward = simd_normalize(pose.sun), across = simd_normalize(SIMD2(pose.sun.x, -pose.sun.y))
        // The sharpest part of the light at the edge is only as wide as a hair. Large balls have it a little wider.
        let near = unit * 0.0075 * about.air.squareRoot(), wide = unit * (sun ? 0.13 : 0.05) * about.air, inside = unit * 0.045 * about.air
        var u = [Four(w, h, pose.x, pose.y), Four(pose.r, w / Double(to.width), sun ? 1 : 0, 0.9), Four(toward, pose.dark / 255)]
        u += turned(pose.lean, pose.start + m.turn * speed)
        u.append(Four(1 + on * (0.035 + 0.015 * sin(a * 0.8)), on * w * 0.014 * sin(a), on * h * 0.012 * sin(a * 0.73 + 1), on * w * 0.005 * sin(a)))
        u += [Four(about.glow, min(1, m.beat)), Four(near, wide, inside, ring == nil ? 0 : rings), Four(across.x, across.y, night == nil ? 0 : 1), Four(pose.lean.act(Place3(0, 1, 0)))]
        brush.rect("planet", size, u, [stars, map, night, ring])
        brush.end()
    }
}

/// A picture that fills the screen: the Milky Way, the nebula, a photo, or the album cover with its darkness.
final class PictureScene: SkyScene {
    private let image: MTLTexture, cover: Bool
    override var plain: Bool { cover }
    override var full: Bool { !cover }

    /// The Milky Way or the nebula, or a photo of the person's.
    init?(_ name: String, photo: Bool, _ size: CGSize, _ scale: Double) {
        // Large enough to fill the screen whichever way it is cut
        let wide = Int(min(4096, (max(size.width, size.height * 16 / 9) * scale * 1.05).rounded(.up)))
        guard let picture = photo ? Heavens.read(Heavens.photoFolder.appendingPathComponent(name), wide) : Heavens.picture(name, wide), let t = Gpu.shared?.texture(picture) else { return nil }
        (image, cover) = (t, false)
        super.init(size)
        light = max(0.55, Heavens.brightness(picture) * 3.4)
    }

    /// The album cover, sharp in the middle and melting into a soft copy that reaches the edges, or only the soft copy. `alone`: no words will be on it, so it can be brighter.
    init?(cover art: CGImage, soft: CGImage, sharp: Bool, alone: Bool, _ size: CGSize, _ scale: Double) {
        let w = Double(size.width), h = Double(size.height), scale = min(scale, 2560 / max(w, h)), side = min(w, h), all = CGRect(origin: .zero, size: size), black = CGColorSpaceCreateDeviceGray()
        guard let c = Canvas.make(Int((w * scale).rounded(.up)), Int((h * scale).rounded(.up))) else { return nil }
        c.scaleBy(x: scale, y: scale)
        func fill(_ image: CGImage, _ r: CGRect) {
            let k = max(r.width / Double(image.width), r.height / Double(image.height)), a = Double(image.width) * k, b = Double(image.height) * k
            c.saveGState(); c.clip(to: r); Canvas.put(image, CGRect(x: r.midX - a / 2, y: r.midY - b / 2, width: a, height: b), c); c.restoreGState()
        }
        func dark(_ a: Double) { c.setFillColor(CGColor(gray: 0, alpha: a)); c.fill(all) }
        fill(soft, all)
        if sharp {
            dark(0.38)
            let feather = min(0.16, abs(w - h) / max(1, side) * 0.8), r = CGRect(x: (w - side) / 2, y: (h - side) / 2, width: side, height: side)
            c.saveGState(); c.clip(to: r)
            c.beginTransparencyLayer(auxiliaryInfo: nil)
            fill(art, r)
            if feather > 0.005 {
                // Soft steps, because a straight ramp still shows where it begins and ends
                let steps = (0...8).map { Double($0) / 8 }, places = steps.map { $0 * feather } + steps.reversed().map { 1 - $0 * feather }, tones = (steps + steps.reversed()).map { CGColor(gray: 0, alpha: smooth($0)) }
                c.setBlendMode(.destinationIn)
                if let g = CGGradient(colorsSpace: black, colors: tones as CFArray, locations: places.map { CGFloat($0) }) { c.drawLinearGradient(g, start: r.origin, end: w >= h ? CGPoint(x: r.maxX, y: r.minY) : CGPoint(x: r.minX, y: r.maxY), options: []) }
            }
            c.endTransparencyLayer()
            c.restoreGState()
        }
        // How dark the layer over the picture must be for light words to stay readable on it
        dark(alone ? 0.06 : limit(1 - pow(0.075 / max(Heavens.brightness(soft, share: 0.95), 0.001), 1 / 2.2), 0.30, 0.72))
        if !alone {
            // A little darker behind the clock and towards the corners
            if let g = CGGradient(colorsSpace: black, colors: [CGColor(gray: 0, alpha: 0.41), CGColor(gray: 0, alpha: 0)] as CFArray, locations: nil) { c.drawLinearGradient(g, start: .zero, end: CGPoint(x: 0, y: h * 0.42), options: []) }
            c.translateBy(x: w / 2, y: h / 2); c.scaleBy(x: w, y: h)
            if let g = CGGradient(colorsSpace: black, colors: [CGColor(gray: 0, alpha: 0), CGColor(gray: 0, alpha: 0.35)] as CFArray, locations: [0.55, 1]) { c.drawRadialGradient(g, startCenter: .zero, startRadius: 0, endCenter: .zero, endRadius: 0.75, options: [.drawsAfterEndLocation]) }
        }
        guard let made = c.makeImage(), let t = Gpu.shared?.texture(made) else { return nil }
        (image, cover) = (t, true)
        super.init(size)
        light = 0
    }

    /// How the album cover moves: a very slow zoom and drift that never shows an edge, because the picture is always a little too large.
    static func sway(_ drift: Double, _ size: CGSize) -> (zoom: Double, x: Double, y: Double) {
        (1.05 + 0.025 * sin(drift * 0.09), size.width * 0.010 * sin(drift * 0.061), size.height * 0.010 * sin(drift * 0.047 + 1))
    }

    override func draw(_ buffer: MTLCommandBuffer, _ to: MTLTexture, _ m: SpaceMoment) {
        guard let brush = Gpu.shared?.pass(buffer, to) else { return }
        let w = Double(size.width), h = Double(size.height), first = Four(w, h, Double(image.width), Double(image.height))
        if cover {
            let s = Self.sway(m.drift, size)
            brush.rect("picture", size, [first, Four(s.zoom, 1, 0, 0), Four(s.x, s.y)], [image])
        } else {
            // Turned a little, a picture must be larger to still reach the corners.
            let a: Double = m.drift * 0.09, on: Double = m.drift > 0 ? min(1, m.drift / 3) : 0, turn: Double = 2.6 * sin(m.turn * 0.035) * Double.pi / 180
            let room: Double = cos(turn) + sin(abs(turn)) * max(w / h, h / w), zoom: Double = room * (1 + on * (0.055 + 0.025 * sin(a)) + 0.008 * m.beat)
            let x: Double = on * w * 0.014 * sin(a * 0.7), y: Double = on * h * 0.014 * sin(a * 0.53 + 1)
            brush.rect("picture", size, [first, Four(zoom, cos(turn), sin(turn), m.beat), Four(x, y)], [image])
        }
        brush.end()
    }
}

/// A clear night: stars that turn slowly and twinkle, with or without shooting stars.
final class StarScene: SkyScene {
    /// Seconds a shooting star can be seen, and how often each of the three comes.
    private static let flight = 0.95, every = [5.3, 8.9, 13.7]
    private let layers: [MTLTexture], shooting: Bool, side: Double
    override var lively: Bool { shooting }

    init?(shooting: Bool, _ size: CGSize, _ scale: Double) {
        // Square and as wide as the screen is from corner to corner, so that it can turn all the way round.
        side = Double(hypot(size.width, size.height)).rounded(.up)
        let px = Int(min(2560, side * scale)), dot = Double(px) / side
        layers = [Heavens.night(px, dot, 11, 6200, 0.55, 1.1, sky: true), Heavens.night(px, dot, 23, 620, 1.0, 2.5, sky: false), Heavens.night(px, dot, 37, 480, 1.0, 2.9, sky: false)].compactMap { $0 }
        self.shooting = shooting
        super.init(size)
        light = 0.16
        if layers.count < 3 { return nil }
    }

    override func draw(_ buffer: MTLCommandBuffer, _ to: MTLTexture, _ m: SpaceMoment) {
        guard let brush = Gpu.shared?.pass(buffer, to) else { return }
        let time = m.turn + m.drift * 0.75, turn = time * 0.2 * .pi / 180, w = Double(size.width), h = Double(size.height)
        func shine(_ i: Double) -> Double { min(1, 0.72 + 0.22 * sin(time * (0.9 + 0.35 * i) + i * 2) + 0.3 * m.beat) }
        brush.rect("starry", size, [Four(w, h, side), Four(cos(turn), sin(turn), shine(0), shine(1))], layers)
        for i in 0..<(shooting ? 3 : 0) {
            // The first one is on its way when the picture appears.
            let at = time + (i == 0 ? 0.5 * Self.flight : Self.every[i] * 0.45), share = at.truncatingRemainder(dividingBy: Self.every[i]) / Self.flight
            if share >= 1 { continue }
            var dice = Dice(i * 7919 + Int(at / Self.every[i]))
            let left = dice.roll() < 0.5, slope = 18 + 22 * dice.roll(), angle = (left ? 180 - slope : slope) * .pi / 180
            let x = w * (left ? 0.45 + 0.5 * dice.roll() : 0.05 + 0.5 * dice.roll()), y = h * (0.04 + 0.36 * dice.roll()), way = w * 0.42 * share
            let head = CGPoint(x: x + way * cos(angle), y: y + way * sin(angle)), long = w * 0.17, thick = max(1.4, h * 0.0026) / 1.6
            let middle = CGPoint(x: Double(head.x) - cos(angle) * long / 2, y: Double(head.y) - sin(angle) * long / 2), strong: Double = sin(Double.pi * pow(share, 0.7))
            brush.rect("meteor", size, middle, CGSize(width: long / 2 + 20, height: long / 2 + 20), [Four(strong), Four(Double(head.x), Double(head.y), long, thick), Four(cos(angle), sin(angle))])
        }
        brush.end()
    }
}

/// The Sun with all its planets. The camera can fly to one of them and stay beside it.
final class SolarScene: SkyScene {
    private static let flyTime = 2.8, field = 44.0, home = Place3(0, 27, 66)
    /// Where they are at first: spread out, and none in front of another. 0 is towards the camera.
    private static let starts = [1.2, -1.0, 0.5, 2.4, -1.9, 1.5, 2.5, -2.4, -1.2]
    private let maps: [SpaceBody: MTLTexture], ring: MTLTexture, stars: MTLTexture
    private var depth: MTLTexture?, eye = Place3(), look = Place3(), fromEye = Place3(), fromLook = Place3(), fly = 1.0, at: SpaceBody?, placed = false, places: [SpaceBody: Place3] = [:]
    override var lively: Bool { fly < 1 }

    init?(_ size: CGSize, _ scale: Double) {
        var maps: [SpaceBody: MTLTexture] = [:]
        // The ones that can fill a large part of the screen need more detail.
        for b in Heavens.order { maps[b] = Heavens.map(b.rawValue, b == .moon || b == .mercury ? 1024 : 2048) }
        let across = Int(min(2560, size.width * scale))
        guard maps.count == Heavens.order.count, let ring = Heavens.map("ring", 2048), let stars = Heavens.stars(across, max(1, Int(Double(across) * size.height / size.width)), 1) else { return nil }
        self.maps = maps; self.ring = ring; self.stars = stars
        super.init(size)
    }

    private func radius(_ b: SpaceBody) -> Double { Heavens.all[b]!.size }
    private var lens: Double { size.width / 2 / tan(Self.field * .pi / 360) }

    /// Beside the chosen planet, on the side where the Sun lights it, or above everything.
    private func goal() -> (Place3, Place3) {
        guard let at, let place = places[at] else { return (Self.home, Place3(0, -1.5, 0)) }
        if at == .sun { return (Place3(0, 4, 17), Place3(0, -0.4, 0)) }
        let r = at == .moon ? 0.26 : radius(at) * (at == .saturn ? 1.7 : 1), sunward = simd_normalize(Place3(-place.x, 0, -place.z)), side = simd_cross(sunward, Place3(0, 1, 0))
        return (place + (sunward * 0.62 + side * 0.72 + Place3(0, 0.30, 0)) * r * 6.2, place + Place3(0, -0.12 * r, 0))
    }

    private var axes: (ahead: Place3, right: Place3, up: Place3) {
        let ahead = simd_normalize(look - eye), right = simd_normalize(simd_cross(ahead, Place3(0, 1, 0)))
        return (ahead, right, simd_cross(right, ahead))
    }

    /// The place on the screen, and how far in front of the camera.
    private func project(_ p: Place3) -> (CGPoint, Double) {
        let a = axes, to = p - eye, deep = simd_dot(to, a.ahead), k = lens / max(deep, 0.01)
        return (CGPoint(x: size.width / 2 + simd_dot(to, a.right) * k, y: size.height / 2 - simd_dot(to, a.up) * k), deep)
    }

    /// The nearest planet at this place (as shares of the screen). Small ones are easier to hit than they look.
    func planet(at share: CGPoint) -> SpaceBody? {
        guard placed else { return nil }
        let p = CGPoint(x: share.x * size.width, y: share.y * size.height)
        var best: SpaceBody?, nearest = Double.infinity
        for b in [SpaceBody.sun] + Heavens.planets {
            let (at, deep) = project(places[b]!)
            if deep <= 0 { continue }
            let r = radius(b) / deep * lens, away = Double(hypot(at.x - p.x, at.y - p.y))
            if away > max(r, size.width * 0.022) { continue }
            // Inside a disc counts most; then the closest.
            let score = away < r ? deep * 0.001 : away
            if score < nearest { (nearest, best) = (score, b) }
        }
        return best
    }

    /// For the checks, as shares of the screen.
    func place(of b: SpaceBody) -> CGPoint { let p = project(places[b] ?? Place3()).0; return CGPoint(x: p.x / size.width, y: p.y / size.height) }

    override func draw(_ buffer: MTLCommandBuffer, _ to: MTLTexture, _ m: SpaceMoment) {
        // The planets move with either motion, and stand still when that is chosen.
        let time = m.turn + m.drift * 0.75
        for (i, b) in Heavens.planets.enumerated() {
            // Real planets further out are slower too; these take from one minute to ten.
            let orbit = Heavens.all[b]!.orbit, a = Self.starts[i] + time * 2 * .pi / (55 * pow(orbit / 5.2, 1.5))
            places[b] = Place3(orbit * sin(a), 0, orbit * cos(a))
        }
        let earth = places[.earth]!, month = time * 0.35
        places[.sun] = Place3()
        places[.moon] = Place3(earth.x + 1.25 * sin(month), 0.12, earth.z + 1.25 * cos(month))
        if m.focus != at || !placed { (fromEye, fromLook, fly) = (eye, look, placed ? 0 : 1); (at, placed) = (m.focus, true) }
        fly = min(1, fly + m.dt / Self.flyTime)
        let (goalEye, goalLook) = goal(), t = smooth(fly)
        // The Sun fills the screen with much more light than a planet.
        light = mix(light, at == .sun ? 0.45 : 0.36, fly >= 1 ? 1 : min(1, m.dt * 1.5))
        eye = fromEye + (goalEye - fromEye) * t
        look = fromLook + (goalLook - fromLook) * t
        // Never through the Sun
        if fly < 1 { let clear = (eye.x * eye.x + eye.z * eye.z).squareRoot(); if clear < 6 { eye.y = max(eye.y, 6 - clear + 1) } }

        guard let gpu = Gpu.shared else { return }
        if depth?.width != to.width || depth?.height != to.height { depth = gpu.target(to.width, to.height, .depth32Float) }
        guard let depth, let brush = gpu.pass(buffer, to, depth: depth) else { return }
        let w = Double(size.width), h = Double(size.height), a = axes, camera = [Four(w, h, lens, w / Double(to.width)), Four(eye), Four(a.ahead), Four(a.right), Four(a.up)]
        brush.rect("picture", size, [Four(w, h, Double(stars.width), Double(stars.height)), Four(1.0, 1.0, 0.0, 0.0), Four(0.0)], [stars])
        let (sun, sunDeep) = project(Place3())
        if sunDeep > 0.5 {
            let r = radius(.sun) / sunDeep * lens * 6 * (1 + 0.16 * m.beat)
            brush.rect("shine", size, sun, CGSize(width: r, height: r), [Four(0.8 + 0.2 * m.beat)])
        }
        // The furthest first, so that each edge melts into what is behind it
        for (b, place) in places.sorted(by: { simd_distance($0.value, eye) > simd_distance($1.value, eye) }) {
            let r = radius(b), (at, deep) = project(place)
            if deep < -r { continue }
            let lying = lean(0, 0, 1, b == .sun || b == .moon ? 0 : b == .uranus ? 82 : b == .venus || b == .jupiter ? -3 : -22)
            let spin = b == .sun ? time * 2 : b == .moon ? month * 180 / .pi : time * 7 + Self.starts[Heavens.planets.firstIndex(of: b)!] * 40
            let u = camera + [Four(place, r)] + turned(lying, spin) + [Four(b == .sun ? 1 : 0)]
            // Near the side of the picture a ball looks longer than it is.
            let half = r / max(deep, 0.01) * lens * 1.7 + 4
            if deep < 3 * r { brush.rect("ball", size, u, [maps[b]], front: true) } else { brush.rect("ball", size, at, CGSize(width: half, height: half), u, [maps[b]], front: true) }
        }
        let axis = lean(0, 0, 1, -22).act(Place3(0, 1, 0))
        brush.rect("rings", size, camera + [Four(places[.saturn]!, radius(.saturn)), Four(axis, 0.75)], [ring], front: true)
        // From nearby the thin lines of the orbits would be broad stripes.
        let lines = 0.22 + 0.78 * (at == nil ? t : 1 - t), o = Heavens.planets.map { Heavens.all[$0]!.orbit }
        brush.rect("orbits", size, camera + [Four(lines), Four(o[0], o[1], o[2], o[3]), Four(o[4], o[5], o[6], o[7]), Four(o[8])], front: true)
        brush.end()
    }
}

/// For the disc of the visualizer.
func ballTurned(_ tilt: Double, _ spin: Double) -> [Four] { turned(lean(0, 0, 1, tilt), spin) }
