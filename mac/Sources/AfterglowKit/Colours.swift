import AppKit

public struct RGB: Equatable {
    public var r: Double, g: Double, b: Double
    public init(_ r: Double, _ g: Double, _ b: Double) { self.r = r; self.g = g; self.b = b }
    public var ns: NSColor { NSColor(srgbRed: r, green: g, blue: b, alpha: 1) }
    public var cg: CGColor { ns.cgColor }
    func tint(_ alpha: Double) -> CGColor { CGColor(srgbRed: r, green: g, blue: b, alpha: alpha) }
    public func mixed(_ o: RGB, _ t: Double) -> RGB { RGB(r + (o.r - r) * t, g + (o.g - g) * t, b + (o.b - b) * t) }

    public var luminance: Double {
        func lin(_ x: Double) -> Double { x <= 0.04045 ? x / 12.92 : pow((x + 0.055) / 1.055, 2.4) }
        return 0.2126 * lin(r) + 0.7152 * lin(g) + 0.0722 * lin(b)
    }

    /// Lightened until it reads well on black, and black reads well on it.
    public var forText: RGB {
        var c = self
        for _ in 0..<20 where c.luminance < 0.30 { c = c.mixed(RGB(1, 1, 1), 0.08) }
        return c
    }

    public var hsv: (h: Double, s: Double, v: Double) {
        let hi = max(r, g, b), d = hi - min(r, g, b)
        let h = d == 0 ? 0 : hi == r ? 60 * ((g - b) / d).truncatingRemainder(dividingBy: 6) : hi == g ? 60 * ((b - r) / d + 2) : 60 * ((r - g) / d + 4)
        return ((h + 360).truncatingRemainder(dividingBy: 360), hi == 0 ? 0 : d / hi, hi)
    }

    public init(h: Double, s: Double, v: Double) {
        func f(_ n: Double) -> Double { let k = (n + h / 60).truncatingRemainder(dividingBy: 6); return v - v * s * max(0, min(k, 4 - k, 1)) }
        self.init(f(5), f(3), f(1))
    }
}

public struct ColourPair: Equatable {
    public var a: RGB, b: RGB
    public init(_ a: RGB, _ b: RGB) { self.a = a; self.b = b }
    public static let standard = ColourPair(RGB(139 / 255, 123 / 255, 1), RGB(56 / 255, 214 / 255, 232 / 255))
}

/// Finds two vivid, clearly different colours in a picture.
public enum Palette {
    private static let bins = 36
    /// For a cover in black and white.
    static let grey = ColourPair(RGB(201 / 255, 214 / 255, 1), RGB(126 / 255, 140 / 255, 196 / 255))

    public static func extract(_ pixels: [RGB]) -> ColourPair {
        var weight = [Double](repeating: 0, count: bins), sine = weight, cosine = weight, sat = weight
        for p in pixels {
            let (h, s, v) = p.hsv
            if s < 0.18 || v < 0.15 { continue }
            let w = s * s * v                          // vivid pixels count for more than large dull areas
            let bin = Int(h / 360 * Double(bins)) % bins
            weight[bin] += w; sine[bin] += sin(h * .pi / 180) * w; cosine[bin] += cos(h * .pi / 180) * w; sat[bin] += s * w
        }
        let sum = weight.reduce(0, +)
        if pixels.isEmpty || sum < Double(pixels.count) * 0.004 { return grey }

        func score(_ b: Int) -> Double { weight[b] + 0.5 * (weight[(b + 1) % bins] + weight[(b + bins - 1) % bins]) }
        func hue(_ b: Int) -> Double { (atan2(sine[b], cosine[b]) * 180 / .pi + 360).truncatingRemainder(dividingBy: 360) }
        func vivid(_ h: Double, _ s: Double) -> RGB { RGB(h: h, s: min(0.95, max(0.62, s * 1.15)), v: 1) }
        let used = (0..<bins).filter { weight[$0] > 0 }
        let first = used.max { score($0) < score($1) }!
        let h1 = hue(first), s1 = sat[first] / weight[first]
        func value(_ b: Int) -> Double { score(b) * (0.6 + distance(hue(b), h1) / 180) }
        if let second = used.filter({ distance(hue($0), h1) >= 35 }).max(by: { value($0) < value($1) }), score(second) > sum * 0.015 {
            return ColourPair(vivid(h1, s1), vivid(hue(second), sat[second] / weight[second]))
        }
        return ColourPair(vivid(h1, s1), vivid((h1 + 48).truncatingRemainder(dividingBy: 360), s1))      // one hue only: use a neighbour
    }

    public static func distance(_ a: Double, _ b: Double) -> Double { let d = abs(a - b).truncatingRemainder(dividingBy: 360); return d > 180 ? 360 - d : d }

    public static func extract(_ image: CGImage) -> ColourPair {
        let n = 64
        var bytes = [UInt8](repeating: 0, count: n * n * 4)
        bytes.withUnsafeMutableBytes { p in
            let c = CGContext(data: p.baseAddress, width: n, height: n, bitsPerComponent: 8, bytesPerRow: n * 4, space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
            c.interpolationQuality = .medium
            c.draw(image, in: CGRect(x: 0, y: 0, width: n, height: n))
        }
        return extract(stride(from: 0, to: bytes.count, by: 4).filter { bytes[$0 + 3] > 127 }.map { RGB(Double(bytes[$0]) / 255, Double(bytes[$0 + 1]) / 255, Double(bytes[$0 + 2]) / 255) })
    }
}
