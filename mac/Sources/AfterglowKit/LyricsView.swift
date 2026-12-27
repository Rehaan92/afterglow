import AppKit
import CoreImage

/// The full-screen view: the cover while the music is paused or has no lyrics, and a few big words at a time while it plays.
final class LyricsView: NSView {
    private struct Word { let word: TimedWord, group: CALayer, box: CALayer, plain: CALayer, dark: CALayer, emoji: CALayer?, home: CGPoint }

    private let back = CALayer(), shade = CALayer(), stage = CALayer(), coverPage = CALayer(), cover = CALayer(), halo = CALayer()
    private let title = CATextLayer(), artist = CATextLayer(), note = CATextLayer(), date = CATextLayer(), time = CATextLayer()
    private var words: [Word] = []
    private var shown: Phrase?
    private var shownColour: RGB?
    private var shownArt: CGImage?
    private var artKnown = false
    private var minute = -1
    private lazy var ticker = Ticker(self) { [weak self] in self?.step() }
    /// The cover is shown, not the lyrics.
    private(set) var page = true
    /// How far the songs around the moon reach from the bottom left corner. The words stay out of there.
    var aside: CGFloat = 0 { didSet { if aside != oldValue { needsLayout = true } } }
    private var player: Player { .shared }

    override init(frame: NSRect) {
        super.init(frame: frame)
        let root = CALayer()
        root.backgroundColor = .black
        layer = root
        wantsLayer = true
        shade.backgroundColor = CGColor(gray: 0, alpha: 0.6)
        back.contentsGravity = .resizeAspectFill
        back.masksToBounds = true
        cover.cornerRadius = 18; cover.masksToBounds = true; cover.contentsGravity = .resizeAspectFill
        halo.shadowOpacity = 0.7; halo.shadowOffset = .zero
        for l in [title, artist, note, date, time] { l.alignmentMode = .center; l.truncationMode = .end }
        [halo, cover, title, artist, note].forEach(coverPage.addSublayer)
        [back, shade, stage, date, time, coverPage].forEach(root.addSublayer)
    }

    required init?(coder: NSCoder) { fatalError() }

    override func layout() {
        super.layout()
        guard bounds.width > 0 else { return }
        CATransaction.begin(); CATransaction.setDisableActions(true)
        let w = bounds.width, h = bounds.height, scale = window?.backingScaleFactor ?? 2
        for l in [back, shade, stage, coverPage] { l.frame = bounds }
        let side = min(w, h) * 0.46
        cover.frame = CGRect(x: (w - side) / 2, y: h * 0.40, width: side, height: side)
        halo.frame = cover.frame
        halo.shadowPath = CGPath(roundedRect: halo.bounds, cornerWidth: 18, cornerHeight: 18, transform: nil)
        halo.shadowRadius = side * 0.16
        func place(_ l: CATextLayer, _ size: CGFloat, _ weight: NSFont.Weight, _ alpha: CGFloat, _ y: CGFloat) {
            l.font = Self.font(size, weight); l.fontSize = size; l.contentsScale = scale
            l.foregroundColor = CGColor(gray: 1, alpha: alpha)
            let side = max(w * 0.1, aside > h * 0.2 ? aside : 0)
            l.frame = CGRect(x: side, y: y, width: w - 2 * side, height: size * 1.35)
        }
        place(title, h * 0.042, .bold, 1, h * 0.31)
        place(artist, h * 0.024, .medium, 0.78, h * 0.27)
        place(note, h * 0.018, .regular, 0.6, h * 0.22)
        place(date, h * 0.022, .semibold, 0.78, h * 0.885)
        place(time, h * 0.105, .bold, 0.95, h * 0.755)
        shown = nil
        CATransaction.commit()
        refresh()
    }

    static func font(_ size: CGFloat, _ weight: NSFont.Weight) -> NSFont {
        let f = NSFont.systemFont(ofSize: size, weight: weight)
        return f.fontDescriptor.withDesign(.rounded).flatMap { NSFont(descriptor: $0, size: size) } ?? f
    }

    /// Something about the song changed.
    func refresh() {
        guard window != nil else { return }
        let song = player.track
        title.string = song?.title ?? "Nothing playing"
        artist.string = song?.artist ?? ""
        note.string = message
        if !artKnown || shownArt !== player.art {
            artKnown = true
            shownArt = player.art
            cover.contents = player.art
            cover.backgroundColor = player.art == nil ? CGColor(gray: 0.13, alpha: 1) : nil
            back.contents = player.art.flatMap(Self.blurred)
        }
        halo.shadowColor = player.colours.a.cg
        shown = nil
        let coming = player.chose && player.track != nil && (player.lyrics == .searching || player.lyrics == .found)
        page = !(player.clock.playing && player.timeline != nil) && !coming
        CATransaction.begin(); CATransaction.setAnimationDuration(0.6)
        coverPage.opacity = page ? 1 : 0
        for l in [stage, date, time] as [CALayer] { l.opacity = page ? 0 : 1 }
        CATransaction.commit()
        run(!page)
        step()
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

    private static let painter = CIContext(options: [.cacheIntermediates: false])

    /// The cover, small and soft; stretched over the screen nobody can tell.
    private static func blurred(_ image: CGImage) -> CGImage? {
        let small = CIImage(cgImage: image).transformed(by: CGAffineTransform(scaleX: 200 / CGFloat(image.width), y: 200 / CGFloat(image.height)))
        let soft = small.clampedToExtent().applyingGaussianBlur(sigma: 9).cropped(to: CGRect(x: 0, y: 0, width: 200, height: 200))
        return painter.createCGImage(soft, from: soft.extent)
    }

    // Movement

    private func run(_ on: Bool) {
        if on, window?.isVisible == true { ticker.start() } else { ticker.stop() }
    }

    func stop() { ticker.stop() }

    private func step() {
        CATransaction.begin(); CATransaction.setDisableActions(true)
        defer { CATransaction.commit() }
        let now = Date(), m = Int(now.timeIntervalSince1970 / 60)
        if m != minute {
            minute = m
            time.string = now.formatted(date: .omitted, time: .shortened)
            date.string = now.formatted(.dateTime.weekday(.wide).day().month(.wide))
        }
        let t = player.lyricsTime
        guard let line = player.timeline, let i = line.find(t) else { if shown != nil || !words.isEmpty { clear() }; return }
        let phrase = line.phrases[i], colour = player.colours.a.forText
        if phrase != shown || colour != shownColour { build(phrase, colour) }
        move(phrase, t)
    }

    private func clear() { words.forEach { $0.group.removeFromSuperlayer() }; words = []; shown = nil }

    /// Finds the largest size at which the words fit, then makes a picture of each one.
    func build(_ phrase: Phrase, _ colour: RGB) {
        clear()
        shown = phrase; shownColour = colour
        let w = bounds.width, h = bounds.height, scale = window?.backingScaleFactor ?? 2, middle = h * (aside > 0 ? 0.5 : 0.40)
        var size = h * 0.17
        var rows: [[(index: Int, x: CGFloat, box: CGFloat, full: CGFloat)]] = []
        var font = Self.font(size, .heavy)
        /// How wide a row may be. A low one starts where the songs around the moon end.
        func room(_ row: Int, of count: Int) -> CGFloat {
            let bottom = middle + (CGFloat(count - 1) / 2 - CGFloat(row)) * size * 1.32 - size * 0.59
            let edge = bottom < aside ? (aside * aside - max(0, bottom) * max(0, bottom)).squareRoot() : 0
            return w - 2 * max(edge, w * 0.08)
        }
        /// Fills one row after the other, and says whether everything fits in so many.
        func fill(_ count: Int) -> Bool {
            rows = []
            var x: CGFloat = 0, fits = true
            for (i, word) in phrase.words.enumerated() {
                let box = (word.text as NSString).size(withAttributes: [.font: font]).width + size * 0.36
                let full = box + (word.emoji == nil ? 0 : size * 1.05)
                if rows.isEmpty || x + full > room(rows.count - 1, of: count) { rows.append([]); x = 0 }
                if full > room(rows.count - 1, of: count) { fits = false }
                rows[rows.count - 1].append((i, x, box, full))
                x += full + size * 0.06
            }
            return fits && rows.count == count
        }
        while !fill(1), !fill(2), size >= 14 {
            size *= 0.94
            font = Self.font(size, .heavy)
        }
        let line = size * 1.32, top = middle + CGFloat(rows.count - 1) * line / 2, tall = size * 1.18
        for (r, row) in rows.enumerated() {
            let length = row.last!.x + row.last!.full
            for item in row {
                let word = phrase.words[item.index]
                let group = CALayer(), box = CALayer()
                group.bounds = CGRect(x: 0, y: 0, width: item.box, height: tall)
                let home = CGPoint(x: (w - length) / 2 + item.x + item.box / 2, y: top - CGFloat(r) * line)
                group.position = home
                box.frame = group.bounds
                box.backgroundColor = colour.cg
                box.cornerRadius = size * 0.2
                func picture(_ c: NSColor) -> CALayer {
                    let l = CALayer()
                    l.contents = Self.drawing(word.text, font, c, group.bounds.size, scale, capitals: true)
                    l.frame = group.bounds
                    return l
                }
                let plain = picture(colour.ns), dark = picture(.black)
                [box, plain, dark].forEach(group.addSublayer)
                var emoji: CALayer?
                if let e = word.emoji {
                    let l = CALayer(), side = size * 0.98
                    l.contents = Self.drawing(e, NSFont.systemFont(ofSize: size * 0.74), .white, CGSize(width: side, height: side), scale)
                    l.frame = CGRect(x: item.box + size * 0.05, y: (tall - side) / 2, width: side, height: side)
                    group.addSublayer(l)
                    emoji = l
                }
                stage.addSublayer(group)
                words.append(Word(word: word, group: group, box: box, plain: plain, dark: dark, emoji: emoji, home: home))
            }
        }
    }

    /// Text in the middle of a picture of the given size; with `capitals`, the middle of the capital letters.
    static func drawing(_ text: String, _ font: NSFont, _ colour: NSColor, _ size: CGSize, _ scale: CGFloat, capitals: Bool = false) -> CGImage? {
        guard let c = CGContext(data: nil, width: max(1, Int((size.width * scale).rounded(.up))), height: max(1, Int((size.height * scale).rounded(.up))), bitsPerComponent: 8, bytesPerRow: 0, space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue) else { return nil }
        c.scaleBy(x: scale, y: scale)
        NSGraphicsContext.saveGraphicsState()
        NSGraphicsContext.current = NSGraphicsContext(cgContext: c, flipped: false)
        let s = NSAttributedString(string: text, attributes: [.font: font, .foregroundColor: colour])
        let z = s.size()
        s.draw(at: NSPoint(x: (size.width - z.width) / 2, y: capitals ? (size.height - font.capHeight) / 2 + font.descender : (size.height - z.height) / 2))
        NSGraphicsContext.restoreGraphicsState()
        return c.makeImage()
    }

    private func move(_ phrase: Phrase, _ t: Double) {
        func limit(_ x: Double) -> Double { min(1, max(0, x)) }
        let leaving = limit((phrase.end - t) / 0.2)
        for w in words {
            let age = limit((t - w.word.start + 0.06) / 0.3)
            let ease = 1 - pow(1 - age, 3)
            let spring = 1 + 2.4 * pow(age - 1, 3) + 1.4 * pow(age - 1, 2)      // overshoots slightly, then settles
            // The word being sung sits in a solid box; it goes back to coloured text afterwards.
            let lit = limit(min((t - w.word.start) / 0.08, 1 - (t - w.word.end) / 0.18))
            w.group.opacity = Float(age <= 0 ? 0 : min(1, age * 2.4) * leaving)
            w.group.setAffineTransform(CGAffineTransform(scaleX: 1 + 0.2 * (1 - spring), y: 1 - 0.2 * (1 - ease)))
            w.group.position = CGPoint(x: w.home.x, y: w.home.y - (1 - ease) * w.group.bounds.height * 0.4)
            w.box.opacity = Float(lit)
            w.dark.opacity = Float(lit)
            w.plain.opacity = Float(1 - lit)
        }
    }

    /// Where the words are, for the checks.
    var places: [CGRect] { words.map { $0.emoji == nil ? $0.group.frame : $0.group.frame.union($0.group.convert($0.emoji!.frame, to: stage)) } }
}
