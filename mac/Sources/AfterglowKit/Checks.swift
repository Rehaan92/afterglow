import AppKit

/// Checks that need the inside of the app. Run by the program "Checks".
public enum SelfCheck {
    private static var failed = 0, passed = 0
    static func check(_ name: String, _ ok: Bool, _ more: String = "") {
        if ok { passed += 1 } else { failed += 1 }
        print("\(ok ? "  ok  " : " FAIL ") \(name)\(more.isEmpty ? "" : "  [\(more)]")")
    }

    public static func run(emojis: Data) async -> Bool {
        logic(emojis)
        await online()
        await MainActor.run { screen(emojis) }
        await songs()
        print("\(passed) passed, \(failed) failed")
        return failed == 0
    }

    private static func logic(_ json: Data) {
        var now = 0.0
        let c = PlaybackClock { now }
        c.duration = 200; c.report(10); c.setPlaying(true); now = 2
        check("the clock runs", abs(c.position - 12) < 1e-6)
        c.report(11.6)
        check("a small correction is not a jump", abs(c.position - 12) < 1e-6)
        var last = c.position, back = false
        for _ in 0..<300 { now += 0.0167; if c.position < last { back = true }; last = c.position }
        check("it never goes back, and arrives", !back && abs(c.position - (11.6 + now - 2)) < 0.01)
        c.setPlaying(false); let p = c.position; now += 50
        check("it pauses", abs(c.position - p) < 1e-6)
        c.setPlaying(true); now += 500
        check("it stops at the end", abs(c.position - 200) < 1e-6)

        let lines = LrcParser.parse("[ti:x]\n[00:10.50]one two three\n[00:12.00]\n[00:20.00][00:30.00]again now\r\n", duration: 40)
        check("reads lines", lines.map(\.start) == [10.5, 20, 30] && lines[0].end == 12 && lines[0].words.last!.end <= 12)
        check("does not stretch a short line", LrcParser.estimate("just a few", 0, 60).last!.end < 4)
        check("follows the offset", abs(LrcParser.parse("[offset:+500]\n[00:10.00]hi")[0].start - 9.5) < 1e-9)
        check("splits Chinese", LrcParser.estimate("\u{4F60}\u{597D}\u{4E16}\u{754C}\u{4F60}\u{597D}\u{4E16}", 0, 4).count == 3)
        let tagged = LrcParser.parse("[00:05.00]<00:05.00>slow <00:06.50>fast <00:07.00>end")[0].words
        check("uses word times", tagged.map(\.text) == ["slow", "fast", "end"] && abs(tagged[1].start - 6.5) < 1e-9)
        check("no lyrics without times", LyricsTimeline(lrc: "no tags here") == nil && LyricsTimeline(lrc: nil) == nil)

        let book = EmojiBook(json: json)!
        check("knows the shared emoji list", book.count > 700, "\(book.count) words")
        check("finds words in other forms", ["Hearts,", "running", "moon", "Dancing"].allSatisfy { book.pick($0) != nil } && book.pick("the") == nil && book.pick("xyzzy") == nil)
        let t = LyricsTimeline(lrc: Demo.lyrics, duration: 48, emojis: book)!
        check("shows a few words at a time", t.phrases.allSatisfy { (1...4).contains($0.words.count) } && zip(t.phrases, t.phrases.dropFirst()).allSatisfy { $0.end <= $1.start + 1e-9 })
        check("finds the phrase", t.find(0) == nil && t.find(3.01) == 0 && t.find(26) == nil)
        check("leaves no word alone", t.phrases.allSatisfy { $0.words.count > 1 }, t.phrases.map { $0.words.map(\.text).joined(separator: " ") }.joined(separator: " / "))
        check("adds emojis now and then", (2...9).contains(t.phrases.flatMap(\.words).filter { $0.emoji != nil }.count))

        let two = Palette.extract((0..<4096).map { $0 % 5 == 0 ? RGB(0.08, 0.24, 0.9) : RGB(0.88, 0.12, 0.12) })
        check("finds two colours", two.a.r > 0.8 && two.b.b > 0.8)
        let one = Palette.extract([RGB](repeating: RGB(0.12, 0.78, 0.24), count: 4096))
        check("makes a second colour", Palette.distance(one.a.hsv.h, one.b.hsv.h) > 30 && RGB(0, 0, 0.78).forText.luminance >= 0.3)
        let art = Palette.extract(Demo.art(0))
        check("reads a real picture", art.a != ColourPair.standard.a && Palette.distance(art.a.hsv.h, art.b.hsv.h) >= 30)

        func e(_ artist: String, _ d: Double, _ s: String) -> LyricsFinder.Entry { .init(title: "Third", artist: artist, duration: d, synced: s) }
        let list = [e("Band", 240, "long"), e("Band", 181, "right"), e("Nobody", 180, "wrong")]
        check("picks the right lyrics", LyricsFinder.best(list, title: "Third", artist: "Band", duration: 180) == "right" && LyricsFinder.best(list, title: "Fourth", artist: "Band", duration: 180) == nil)
        check("tidies names", LyricsFinder.cleanTitle("Song (feat. X) - Remastered 2011") == "Song" && LyricsFinder.cleanTitle("Song (Part 2)") == "Song (Part 2)" && LyricsFinder.cleanArtist("Some Band - Topic") == "Some Band" && LyricsFinder.cleanArtist("A, B") == "A")

        // What Spotify answers, made by hand
        let answer = NSAppleEventDescriptor.list()
        for (i, d) in [NSAppleEventDescriptor(string: "playing"), .init(string: "Tune"), .init(string: "Band"), .init(string: "Record"), .init(double: 201.5), .init(double: 12.25), .init(string: "https://example.com/a.jpg")].enumerated() { answer.insert(d, at: i + 1) }
        let s = MusicApp.parse(answer)
        check("understands a music app's answer", s?.playing == true && s?.track == Track(title: "Tune", artist: "Band", album: "Record") && s?.duration == 201.5 && s?.position == 12.25 && s?.artLink.hasSuffix("a.jpg") == true)
        let stopped = NSAppleEventDescriptor.list(); stopped.insert(.init(string: "stopped"), at: 1)
        check("understands a stopped app", MusicApp.parse(stopped) == nil)
        for app in MusicApp.all {
            if NSWorkspace.shared.urlForApplication(withBundleIdentifier: app.id) == nil { print("       (\(app.name) is not installed here, so its script was not tried)"); continue }
            let p = app.problem()
            check("macOS understands the script for \(app.name)", p == nil, p ?? "")
        }
    }

    /// Reads the real Music app, pauses it and reads it again. A song has to be playing.
    public static func music() -> Bool {
        let app = MusicApp.all[1]
        guard app.running else { print("       (Music is not open)"); return true }
        let first = app.read()
        check("reads the song from Music", first?.playing == true && (first?.duration ?? 0) > 1, "\(first.map { "\($0.track.title), \($0.duration) s, at \($0.position)" } ?? "no answer")")
        Thread.sleep(forTimeInterval: 1.5)
        let second = app.read()
        check("its clock moves", (second?.position ?? 0) > (first?.position ?? 0) + 0.8, "\(second?.position ?? 0)")
        app.tell("playpause")
        Thread.sleep(forTimeInterval: 0.6)
        check("pauses it", app.read()?.playing == false)
        print("       cover: \(app.art()?.count ?? 0) bytes")
        return failed == 0
    }

    private static func online() async {
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent("afterglow-check-\(UUID().uuidString)")
        defer { try? FileManager.default.removeItem(at: folder) }
        do {
            let lrc = try await LyricsFinder(folder: folder).find(Track(title: "Never Gonna Give You Up", artist: "Rick Astley", album: ""), duration: 213)
            check("finds lyrics online", LyricsTimeline(lrc: lrc) != nil, "\(LyricsTimeline(lrc: lrc)?.phrases.count ?? 0) phrases")
        } catch { check("finds lyrics online", false, "\(error)") }
    }

    /// Awkward words on screens of several shapes: nothing may leave the screen or overlap.
    @MainActor private static func screen(_ json: Data) {
        let lrc = "[00:01.00]Supercalifragilisticexpialidocious heart\n[00:04.00]I a we go\n[00:06.00]Donaudampfschifffahrtsgesellschaft\n[00:09.00]\u{4F60}\u{597D}\u{4E16}\u{754C}\u{4F60}\u{597D}\n[00:12.00]extraordinary circumstances everywhere tonight\n[00:16.00]"
        let t = LyricsTimeline(lrc: lrc, duration: 20, emojis: EmojiBook(json: json))!
        for size in [CGSize(width: 1440, height: 900), CGSize(width: 2560, height: 1080), CGSize(width: 1080, height: 1920)] {
            var bad: [String] = [], tries = 0
            for p in t.phrases + t.phrases {
                // Once more with the songs around the moon in the corner
                tries += 1
                let aside = tries > t.phrases.count ? MoonWheel(screen: size).reachForChecks : 0
                let places = LyricsView.trial(p, size, aside)
                if places.contains(where: { hypot(max(0, $0.minX), max(0, $0.minY)) < aside - 1 }) { bad.append("over the songs: \(p.words.map(\.text).joined(separator: " "))") }
                for (i, a) in places.enumerated() {
                    if !CGRect(origin: .zero, size: size).contains(a) { bad.append("off screen: \(p.words[i].text)") }
                    for b in places[(i + 1)...] where a.insetBy(dx: 1, dy: 1).intersects(b.insetBy(dx: 1, dy: 1)) { bad.append("overlap: \(p.words[i].text)") }
                }
                if places.count != p.words.count { bad.append("missing words") }
            }
            check("words fit on \(Int(size.width)) x \(Int(size.height))", bad.isEmpty, bad.joined(separator: ", "))
        }
        let light = GlowWindow.falloff(CGSize(width: 1440, height: 900))
        let data = light.dataProvider!.data! as Data
        func at(_ x: Int, _ y: Int) -> UInt8 { data[(y * light.width + x) * 4 + 3] }
        check("the light is strong at the edge and gone in the middle", at(180, 0) > 200 && at(0, 110) > 200 && at(180, 112) == 0, "\(at(180, 0)), \(at(0, 110)), \(at(180, 112))")
    }

    /// The icon: a ring of light around three bars, like the Android app's.
    public static func icon(_ n: Int) -> Data {
        let s = CGFloat(n), space = CGColorSpace(name: CGColorSpace.sRGB)!
        let c = CGContext(data: nil, width: n, height: n, bitsPerComponent: 8, bytesPerRow: 0, space: space, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
        let tile = CGRect(x: s * 0.098, y: s * 0.098, width: s * 0.804, height: s * 0.804)
        c.addPath(CGPath(roundedRect: tile, cornerWidth: tile.width * 0.2237, cornerHeight: tile.width * 0.2237, transform: nil))
        c.setFillColor(RGB(13 / 255, 12 / 255, 18 / 255).cg); c.fillPath()
        let ring = tile.insetBy(dx: tile.width * 0.2, dy: tile.width * 0.2)
        c.saveGState()
        c.addPath(CGPath(roundedRect: ring, cornerWidth: ring.width * 0.32, cornerHeight: ring.width * 0.32, transform: nil))
        c.setLineWidth(ring.width * 0.136); c.replacePathWithStrokedPath(); c.clip()
        c.drawLinearGradient(CGGradient(colorsSpace: space, colors: [ColourPair.standard.a.cg, ColourPair.standard.b.cg] as CFArray, locations: nil)!, start: CGPoint(x: ring.minX, y: ring.maxY), end: CGPoint(x: ring.maxX, y: ring.minY), options: [.drawsBeforeStartLocation, .drawsAfterEndLocation])
        c.restoreGState()
        c.setFillColor(.white)
        for (x, h) in [(-0.182, 0.227), (0.0, 0.5), (0.182, 0.318)] {
            let w = ring.width * 0.091, r = CGRect(x: ring.midX + ring.width * x - w / 2, y: ring.midY - ring.width * h / 2, width: w, height: ring.width * h)
            c.addPath(CGPath(roundedRect: r, cornerWidth: w / 2, cornerHeight: w / 2, transform: nil)); c.fillPath()
        }
        return NSBitmapImageRep(cgImage: c.makeImage()!).representation(using: .png, properties: [:])!
    }
}

extension LyricsView {
    /// Lays out one phrase on a screen of the given size and says where each word went.
    @MainActor static func trial(_ p: Phrase, _ size: CGSize, _ aside: CGFloat) -> [CGRect] {
        let v = LyricsView(frame: CGRect(origin: .zero, size: size))
        v.setFrameSize(size)
        v.aside = aside
        v.build(p, RGB(1, 0.4, 0.6))
        return v.places
    }
}
