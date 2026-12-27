import AppKit
import CoreImage
import CoreText

/// A font for the lyrics. All of them come with macOS. Letters are outlined with a round-jointed pen of their own colour,
/// which thickens them and rounds their corners; how much depends on the font.
final class TextFace {
    let name: String
    /// Width of that pen, and extra room between letters, in letter sizes.
    let outline: Double, space: Double
    private let make: (CGFloat) -> NSFont?
    /// Font size at which its capitals are as tall as those of the others, so that changing the font keeps the layout.
    private(set) lazy var fit: Double = { let f = plain(100); return f.capHeight > 30 ? 70 / Double(f.capHeight) : 1 }()

    private init(_ name: String, _ outline: Double, _ space: Double, _ make: @escaping (CGFloat) -> NSFont?) { self.name = name; self.outline = outline; self.space = space; self.make = make }

    static let all = [
        TextFace("Rounded", 0.022, 0.025) { LyricsView.font($0, .heavy) },
        TextFace("Poster", 0.006, 0.02) { NSFont(name: "Impact", size: $0) },
        TextFace("Road sign", 0.012, 0.02) { NSFont(name: "DINAlternate-Bold", size: $0) },
        TextFace("Storybook", 0.016, 0.01) { NSFont(name: "Georgia-Bold", size: $0) },
        TextFace("Handwritten", 0.02, 0) { NSFont(name: "Noteworthy-Bold", size: $0) },
        TextFace("Typewriter", 0.016, 0) { NSFont(name: "AmericanTypewriter-Bold", size: $0) },
    ]
    /// A saved choice; anything unknown is the first font.
    static func find(_ name: String) -> TextFace { all.first { $0.name == name } ?? all[0] }

    var there: Bool { make(20) != nil }
    private func plain(_ size: CGFloat) -> NSFont { make(size) ?? LyricsView.font(size, .heavy) }
    func font(_ size: Double) -> NSFont { plain(CGFloat(size * fit)) }
}

/// How a word looks while it is sung.
enum WordLight { case box, bright, none }

/// The shape of one word or line: where its letters, its highlight and its picture go, and how to draw them once into an image.
/// Everything is measured from the top left, with y running down.
final class WordArt {
    /// Where the letters stand, and how high a row is, in letter sizes.
    static let baseline = 1.079, tall = 1.43

    let size: Double, width: Double, height: Double
    /// The highlight. Its padding is part of the word, so neighbouring boxes never touch the letters.
    let box: CGRect
    /// Where the emoji or icon goes; empty without one.
    let pictureBox: CGRect
    /// Middle of the letters, from the top.
    let middle: Double
    private let glyphs: CGPath, colourful: [(CTRun, CGPoint)], face: TextFace, light: WordLight, note: Bool

    /// Room around the word for the shadow, outlines and tails that reach past it.
    var edge: Double { size * 0.2 }

    /// `picture`: leaves room for one. `note`: a musical note instead of text. `maxWidth`: the text is centred in this width, on up to two lines.
    init(_ text: String, _ size: Double, _ face: TextFace, picture: Bool = false, note: Bool = false, maxWidth: Double = 0, light: WordLight = .box) {
        self.size = size; self.face = face; self.light = light; self.note = note
        let pad = size * 0.17, base = size * Self.baseline
        let line = Self.line(text, size, face)
        let natural = Self.width(line, text, size, face)
        let width = maxWidth > 0 ? maxWidth : natural
        var h = size * Self.tall
        let path = CGMutablePath()
        var pictures: [(CTRun, CGPoint)] = []
        if note {
            // Nothing to write
        } else if maxWidth > 0, natural > maxWidth {
            // Two lines, the second one cut off with dots if it has to be
            let setter = CTLineGetStringRange(line).length, whole = Self.words(text, size, face), typesetter = CTTypesetterCreateWithAttributedString(whole)
            let first = max(1, CTTypesetterSuggestLineBreak(typesetter, 0, maxWidth))
            let one = CTTypesetterCreateLine(typesetter, CFRange(location: 0, length: first))
            var two = CTTypesetterCreateLine(typesetter, CFRange(location: first, length: max(0, setter - first)))
            if first < setter, CTLineGetTypographicBounds(two, nil, nil, nil) > maxWidth {
                two = CTLineCreateTruncatedLine(two, maxWidth, .end, Self.line("\u{2026}", size, face)) ?? two
            }
            let rows: [CTLine] = first < setter ? [one, two] : [one]
            for i in rows.indices {
                let l = rows[i]
                let w = CTLineGetTypographicBounds(l, nil, nil, nil) - CTLineGetTrailingWhitespaceWidth(l)
                Self.add(l, CGPoint(x: pad + (maxWidth - w) / 2, y: base + Double(i) * size * 1.22), path, &pictures)
            }
            if first < setter { h += size * 1.22 }
        } else {
            Self.add(line, CGPoint(x: pad + (width - natural) / 2, y: base), path, &pictures)
        }
        glyphs = path; colourful = pictures; height = h
        // From just above the capitals to just below the tails of g and p.
        var b = CGRect(x: 0, y: size * 0.19, width: width + pad * 2, height: h - size * 0.22)
        middle = Double(b.midY)
        // Some fonts, such as a handwritten one, have longer tails. Their words get a deeper box.
        let tails = path.isEmpty ? 0 : Double(path.boundingBoxOfPath.maxY) + size * (face.outline / 2 + 0.05)
        if tails > Double(b.maxY) { b.size.height = CGFloat(min(tails, h + size * 0.2)) - b.minY }
        box = b
        var w = Double(b.width)
        if picture {
            let side = size * 0.94
            pictureBox = CGRect(x: Double(b.maxX) + size * 0.08, y: middle - side / 2, width: side, height: side)
            w += size * 0.10 + side
        } else { pictureBox = .null }
        self.width = note ? size * 1.1 : w
    }

    static func isRtl(_ text: String) -> Bool { text.unicodeScalars.contains { (0x0590...0x08FF).contains($0.value) || (0xFB1D...0xFEFC).contains($0.value) } }

    /// The outline makes letters fatter, so they get some room. Scripts whose letters join are left alone.
    private static func spaced(_ text: String) -> Bool {
        !text.unicodeScalars.contains { let c = $0.value; return c > 0x24F && !((0x370...0x4FF).contains(c) || (0x2010...0x2026).contains(c) || (0x3040...0x9FFF).contains(c) || (0xAC00...0xD7A3).contains(c)) }
    }

    private static func words(_ text: String, _ size: Double, _ face: TextFace) -> NSAttributedString {
        var with: [NSAttributedString.Key: Any] = [.font: face.font(size)]
        if face.space > 0, spaced(text) { with[.kern] = size * face.space }
        return NSAttributedString(string: text, attributes: with)
    }
    private static func line(_ text: String, _ size: Double, _ face: TextFace) -> CTLine { CTLineCreateWithAttributedString(words(text, size, face)) }
    private static func width(_ line: CTLine, _ text: String, _ size: Double, _ face: TextFace) -> Double {
        CTLineGetTypographicBounds(line, nil, nil, nil) - (face.space > 0 && spaced(text) && !text.isEmpty ? size * face.space : 0)
    }

    /// Width of a word in letter sizes, without building it.
    static func measure(_ face: TextFace, _ text: String, picture: Bool = false) -> Double {
        width(line(text, 100, face), text, 100, face) / 100 + 0.34 + (picture ? 1.04 : 0)
    }

    private static func add(_ line: CTLine, _ at: CGPoint, _ path: CGMutablePath, _ pictures: inout [(CTRun, CGPoint)]) {
        for run in CTLineGetGlyphRuns(line) as! [CTRun] {
            let n = CTRunGetGlyphCount(run), font = (CTRunGetAttributes(run) as NSDictionary)[kCTFontAttributeName as String] as! CTFont
            if CTFontGetSymbolicTraits(font).contains(.traitColorGlyphs) { pictures.append((run, at)); continue }
            var glyphs = [CGGlyph](repeating: 0, count: n), places = [CGPoint](repeating: .zero, count: n)
            CTRunGetGlyphs(run, CFRange(location: 0, length: n), &glyphs)
            CTRunGetPositions(run, CFRange(location: 0, length: n), &places)
            for i in 0..<n {
                guard let shape = CTFontCreatePathForGlyph(font, glyphs[i], nil) else { continue }
                path.addPath(shape, transform: CGAffineTransform(a: 1, b: 0, c: 0, d: -1, tx: at.x + places[i].x, ty: at.y - places[i].y))
            }
        }
    }

    // Drawing, in a context whose y runs down

    /// A soft dark rim, invisible on black, that lifts the letters off a bright picture.
    func shadow(_ c: CGContext) {
        if note { return }
        c.setStrokeColor(CGColor(gray: 0, alpha: 26 / 255)); c.setLineJoin(.round)
        for reach in [0.34, 0.27, 0.20, 0.14] { c.setLineWidth(size * reach); c.addPath(glyphs); c.strokePath() }
    }

    private func letters(_ c: CGContext, _ colour: CGColor) {
        if note {
            c.saveGState()
            let side = size * 0.8 / 24
            c.translateBy(x: size * 0.15, y: middle - 12 * side); c.scaleBy(x: side, y: side)
            IconShapes.draw("note", c, colour)
            c.restoreGState()
            return
        }
        c.setFillColor(colour); c.setStrokeColor(colour); c.setLineJoin(.round); c.setLineWidth(size * max(face.outline, 0.001))
        c.addPath(glyphs); c.drawPath(using: .fillStroke)
        for (run, at) in colourful {
            c.saveGState()
            c.translateBy(x: at.x, y: at.y); c.scaleBy(x: 1, y: -1)
            c.textMatrix = .identity; c.textPosition = .zero
            CTRunDraw(run, c, CFRange(location: 0, length: 0))
            c.restoreGState()
        }
    }

    func face(_ c: CGContext, _ colour: RGB, shadow: Bool = true, alpha: Double = 1) {
        if shadow { self.shadow(c) }
        letters(c, colour.cg(alpha))
    }

    func lit(_ c: CGContext, _ colour: RGB) {
        if light == .bright { letters(c, colour.mixed(RGB(1, 1, 1), 0.6).cg); return }
        c.setFillColor(colour.cg); c.addPath(rounded(box, size * 0.2)); c.fillPath()
        letters(c, CGColor(gray: 0, alpha: 1))
    }

    /// Where an image from `image` belongs.
    var frame: CGRect { CGRect(x: -edge, y: -edge, width: width + 2 * edge, height: height + 2 * edge) }

    /// Draws into an image with `edge` added on every side.
    func image(_ scale: Double, _ draw: (CGContext) -> Void) -> CGImage? {
        guard let c = Canvas.make(Int((frame.width * scale).rounded(.up)), Int((frame.height * scale).rounded(.up))) else { return nil }
        c.scaleBy(x: scale, y: scale); c.translateBy(x: edge, y: edge)
        draw(c)
        return c.makeImage()
    }
}

/// One word (or line) on screen, with its entrance, highlight and picture.
final class WordVisual {
    let layer = CALayer(), art: WordArt
    private let face = CALayer(), lit = CALayer(), soft = CALayer(), picture = CALayer(), icon: String?, shadow: Bool, scale: Double
    private var colour: RGB?, litDrawn = false, pictureDrawn = false, softDrawn = false
    private var size = CGSize(width: 1, height: 1), move = CGPoint.zero
    private var home = CGPoint.zero

    var width: Double { art.width }
    var height: Double { art.height }
    var middle: Double { art.middle }

    init(_ text: String, _ size: Double, _ face: TextFace, scale: Double, icon: String? = nil, note: Bool = false, maxWidth: Double = 0, light: WordLight = .box, shadow: Bool = true) {
        art = WordArt(text, size, face, picture: icon != nil, note: note, maxWidth: maxWidth, light: light)
        self.icon = icon; self.shadow = shadow; self.scale = scale
        layer.bounds = CGRect(x: 0, y: 0, width: art.width, height: art.height)
        for l in [self.face, lit, soft] { l.frame = art.frame; layer.addSublayer(l) }
        lit.opacity = 0; soft.opacity = 0
        if icon != nil {
            // It grows from a point a little below its middle.
            let b = art.pictureBox
            picture.anchorPoint = CGPoint(x: 0.5, y: 0.6)
            picture.bounds = CGRect(origin: .zero, size: b.size)
            picture.position = CGPoint(x: b.midX, y: b.minY + b.height * 0.6)
            picture.isHidden = true
            layer.addSublayer(picture)
        }
    }

    /// The top left corner.
    func put(_ x: Double, _ y: Double) { home = CGPoint(x: x + width / 2, y: y + height / 2); place() }
    private func place() {
        layer.position = CGPoint(x: home.x + move.x, y: home.y + move.y)
        layer.setAffineTransform(CGAffineTransform(scaleX: size.width, y: size.height))
    }

    var opacity: Double { get { Double(layer.opacity) } set { if Double(layer.opacity) != newValue { layer.opacity = Float(newValue) } } }

    /// Highlight is 0 (coloured text) to 1 (solid box with black text, or a brighter word).
    func paint(_ colour: RGB, _ highlight: Double) {
        if colour != self.colour {
            self.colour = colour
            litDrawn = false; pictureDrawn = false; softDrawn = false
            face.contents = art.image(scale) { art.face($0, colour, shadow: shadow) }
        }
        if highlight > 0, !litDrawn { litDrawn = true; lit.contents = art.image(scale) { art.lit($0, colour) } }
        if Double(lit.opacity) != highlight { lit.opacity = Float(highlight) }
    }

    /// Slide-in progress, 0 (just starting) to 1 (settled).
    func enter(_ p: Double) {
        if p <= 0 { opacity = 0; return }
        let p = min(p, 1), ease = 1 - pow(1 - p, 3), back = 1 + 2.4 * pow(p - 1, 3) + 1.4 * pow(p - 1, 2)      // overshoots slightly, then settles
        opacity = min(1, p * 2.4)
        size = CGSize(width: 1 + 0.26 * (1 - back), height: 1 - 0.20 * (1 - ease))
        move = CGPoint(x: (1 - back) * art.size * 0.35, y: (1 - ease) * art.size * 0.45)
        place()
        blur(1 - ease)
    }

    private static let painter = CIContext(options: [.cacheIntermediates: false])

    /// 0 is sharp, 1 very soft. A soft copy of the word fades into the sharp one.
    func blur(_ amount: Double) {
        if amount > 0.02, !softDrawn, let colour {
            softDrawn = true
            let k = min(scale, 60 / art.size)
            if let small = art.image(k, { art.face($0, colour, shadow: false) }) {
                let i = CIImage(cgImage: small)
                soft.contents = Self.painter.createCGImage(i.applyingGaussianBlur(sigma: art.size * k * 0.10), from: i.extent)
            }
        }
        let on = Float(limit(amount * 1.6))
        if soft.opacity != on { soft.opacity = on; face.opacity = 1 - on * 0.9 }
        if amount <= 0.02, soft.contents != nil { soft.contents = nil }
    }

    /// The picture springs up when its word is sung. Age is in seconds since then.
    func pop(_ age: Double) {
        guard let icon, let colour else { return }
        if !pictureDrawn { pictureDrawn = true; picture.contents = IconArt.get(icon, colour) }
        let s = Self.spring(age)
        if picture.isHidden != (s <= 0) { picture.isHidden = s <= 0 }
        picture.setAffineTransform(CGAffineTransform(scaleX: s, y: s))
    }

    /// 0 to 1 in about half a second, with one small bounce past the end.
    static func spring(_ age: Double) -> Double { age <= 0 ? 0 : age > 0.9 ? 1 : 1 - exp(-9 * age) * cos(13 * age) }

    var offsetY: Double { get { move.y } set { move.y = newValue; place() } }
    var zoom: Double { get { size.width } set { if size.width != newValue { size = CGSize(width: newValue, height: newValue); place() } } }
}
