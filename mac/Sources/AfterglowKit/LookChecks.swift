import AppKit

/// Checks of everything that can be seen: the styles, the pictures behind them, the light, and the panels.
extension SelfCheck {
    @MainActor private static func until(_ seconds: Double = 8, _ done: () -> Bool) async { let end = Player.now() + seconds; while !done(), Player.now() < end { try? await Task.sleep(nanoseconds: 20_000_000) } }

    @MainActor static func looks(_ json: Data) async {
        flow(); sound(); settings()
        let book = EmojiBook(json: json)!
        for style in LyricsStyle.allCases { fits(style, book) }
        await pictures()
        light()
        await panel(book)
    }

    // ---- the page that shows ----

    private static func flow() {
        var now = 0.0
        let f = CoverFlow { now }
        f.set(playing: true); f.newSong()
        check("a new song shows its cover", f.page == .cover)
        f.lyrics = .found; now = 1.9
        let early = f.page
        now = 2.1
        check("then its lyrics, after two seconds", early == .cover && f.page == .lyrics)
        f.askCover(); now = 60
        check("the cover stays when it was asked for", f.page == .cover && f.pinned)
        f.askLyrics()
        check("until the lyrics are asked for", f.page == .lyrics)
        f.set(playing: false)
        check("a pause brings the cover back", f.page == .cover)
        f.askLyrics()
        check("lyrics can be opened during a pause", f.page == .lyrics)
        now = 100; f.chosen(); f.lyrics = .searching; now = 101; f.newSong(); f.set(playing: true)
        check("a chosen song leads straight to its lyrics", f.page == .lyrics)
        f.lyrics = .none
        check("a song without lyrics has only its cover", f.page == .cover)
    }

    // ---- the sound ----

    private static func sound() {
        let rate = 48000.0
        func tone(_ hz: Double, _ n: Int, _ from: Int = 0) -> [Double] { (0..<n).map { 0.4 * sin(2 * .pi * hz * Double($0 + from) / rate) } }
        func meter(_ hz: Double) -> Double {
            // Short notes, as from a drum
            let m = BassMeter()
            var best = 0.0
            for beat in 0..<8 { for part in 0..<50 { let v = m.process(part < 10 ? tone(hz, 480, part * 480).map(Float.init) : [Float](repeating: 0, count: 480), rate); if beat > 3 { best = max(best, v) } } }
            return best
        }
        check("the bass is heard", meter(55) > 0.8, String(format: "%.2f", meter(55)))
        let s = Spectrum(.shared), n = 60
        func top(_ hz: Double) -> Int { let b = s.bands(tone(hz, 2048), rate, n); return b.firstIndex(of: b.max()!)! }
        let a = top(80), b = top(800), c = top(8000)
        check("deep and high notes move different bars", a < 12 && abs(b - 30) < 5 && c > 48, "\(a), \(b), \(c)")

        let f = BeatFlash()
        var times: [Double] = [], last = 0.0, up = false, jump = 0.0
        for i in 0..<1200 {
            // 180 beats a minute, twice as many as may flash
            let t = Double(i) / 60, v = f.next(t.truncatingRemainder(dividingBy: 1 / 3.0) < 0.06 ? 1 : 0.1, 1 / 60)
            if v > last, !up { times.append(t); up = true } else if v < last { up = false }
            jump = max(jump, abs(v - last)); last = v
        }
        let gaps = zip(times.dropFirst(), times).map { $0 - $1 }
        check("Beat Flash never flashes more than twice a second", times.count > 20 && gaps.min()! >= 0.49, "\(times.count) flashes, \(String(format: "%.2f", gaps.min() ?? 0)) s apart")
        check("and it never jumps", jump < 0.4, String(format: "%.2f", jump))
    }

    /// Follows the real sound of this Mac for a few seconds.
    @MainActor public static func hear() async {
        let s = Sound.shared, l = Sound.Listener(s)
        s.allowed = true
        l.start()
        var best = 0.0, heard = false
        for _ in 0..<150 { try? await Task.sleep(nanoseconds: 33_000_000); if s.hearing { heard = true; best = max(best, l.next(0.033)) } }
        print("       the sound of this Mac: \(heard ? String(format: "heard, the bass reached %.2f", best) : "not heard (\(s.state))")")
        l.stop()
    }

    // ---- settings ----

    private static func settings() {
        let s = Settings(nil), plain = Look()
        s.look.style = .poster
        s.look.space = .mars
        check("changes in quick succession are one step", s.canUndo)
        s.undo()
        check("undo", s.look == plain && s.canRedo)
        s.redo()
        check("redo", s.look.style == .poster && s.look.space == .mars)
        s.saveLook(" Evening ")
        s.reset()
        check("reset keeps the saved looks", s.look == plain && s.choices.looks.map(\.name) == ["Evening"])
        s.use(s.choices.looks[0])
        check("a saved look comes back", s.look.style == .poster)
        s.undo()
        check("and that can be undone", s.look == plain)
        // Files from another version, or damaged ones
        let odd = Data(#"{"style":"fisheye","mode":"disco","textSize":99,"glow":"maybe","space":"saturn"}"#.utf8)
        var l = Kept.read(odd, Look()); l.clamp()
        check("wrong values fall back one by one", l.style == .fisheye && l.space == .saturn && l.mode == .liquid && l.textSize == 1.4 && l.glow)
        var c = Choices()
        c.desktopSize = 1.8
        let screen = CGRect(x: 0, y: 0, width: 1440, height: 900)
        check("the lyrics over the desktop stay on the screen", LyricsStyle.allCases.allSatisfy { style in [0.0, 0.5, 1].allSatisfy { x in [0.0, 1].allSatisfy { y in c.desktopAcross = x; c.desktopDown = y; return screen.contains(DesktopLyrics.area(screen, c, style)) } } })
    }

    // ---- the styles ----

    /// Awkward words on screens of several shapes: nothing may leave the screen or lie over the songs, and no words over each other.
    @MainActor private static func fits(_ style: LyricsStyle, _ book: EmojiBook) {
        let lrc = "[00:01.00]Supercalifragilisticexpialidocious heart\n[00:04.00]I a we go\n[00:06.00]Donaudampfschifffahrtsgesellschaft\n[00:09.00]\u{4F60}\u{597D}\u{4E16}\u{754C}\u{4F60}\u{597D}\n[00:12.00]extraordinary circumstances everywhere tonight\n[00:16.00]"
        let t = LyricsTimeline(lrc: lrc, duration: 20, emojis: book, level: .maximum, icons: .mixed)!, player = Player.shared
        player.pretend(Track(title: "Awkward", artist: "The Long Words", album: ""), lyrics: lrc)
        let s = Settings(nil)
        s.look.style = style; s.look.background = .black
        for size in [CGSize(width: 1440, height: 900), CGSize(width: 2560, height: 1080), CGSize(width: 1080, height: 1920)] {
            var bad = Set<String>(), seen = 0
            for aside in [0, MoonWheel(screen: size).reachForChecks] {
                let v = LyricsView(frame: CGRect(origin: .zero, size: size), role: .stage, settings: s)
                v.aside = aside
                v.layout()
                v.stage.set(t)
                for at in stride(from: 1.4, to: 15.8, by: 0.9) {
                    v.stage.update(at, player.track, style, player.shown, open: true, drawing: false)
                    let words = v.places.filter { $0.opacity > 0.5 }
                    seen = max(seen, words.count)
                    // The wheel of Fisheye bends its words, and Chat scrolls away at the top.
                    for w in words {
                        let r = w.place
                        if r.minX < -1 || r.maxX > size.width + 1 || r.maxY > size.height + 1 || r.minY < -1 && style != .chat { bad.insert("off screen at \(at): \(w.index) \(r.integral)") }
                        if aside > 0, style != .constellation, hypot(max(0, r.minX), max(0, size.height - r.maxY)) < aside * 0.9 { bad.insert("over the songs at \(at): \(w.index) \(r.integral)") }
                        if style == .focus { for o in words where o.index > w.index && o.place.insetBy(dx: 1, dy: 1).intersects(r.insetBy(dx: 1, dy: 1)) { bad.insert("overlap at \(at): \(w.index), \(o.index)") } }
                    }
                }
                v.stop()
            }
            check("\(title(style)) fits on \(Int(size.width)) x \(Int(size.height))", bad.isEmpty && seen > 0, bad.isEmpty ? "\(seen) at once" : bad.sorted().prefix(4).joined(separator: "; "))
        }
        player.pretend(nil)
    }

    // ---- the pictures ----

    struct Shot { let name: String, frame: Backdrop.Frame, seconds: Double }

    /// The colours of a picture in a few places, 0 to 1.
    static func sample(_ i: CGImage) -> (at: (Double, Double) -> RGB, average: Double) {
        let w = 160, h = 90, c = Canvas.make(w, h)!
        Canvas.put(i, CGRect(x: 0, y: 0, width: w, height: h), c)
        let p = c.data!.assumingMemoryBound(to: UInt8.self), px = (0..<w * h).map { RGB(Double(p[$0 * 4]) / 255, Double(p[$0 * 4 + 1]) / 255, Double(p[$0 * 4 + 2]) / 255) }
        return ({ x, y in px[min(h - 1, Int(y * Double(h))) * w + min(w - 1, Int(x * Double(w)))] }, px.map { ($0.r + $0.g + $0.b) / 3 }.reduce(0, +) / Double(px.count))
    }

    @MainActor static func shots() -> [Shot] {
        let size = CGSize(width: 1440, height: 900), words = CGRect(x: 360, y: 360, width: 720, height: 220), pair = ColourPair.standard
        func shot(_ name: String, _ back: Background = .space, seconds: Double = 0, _ change: (inout Look) -> Void) -> Shot {
            var l = Look()
            l.background = back; l.specks = .off
            change(&l)
            var f = Backdrop.Frame(look: l, background: back, colours: pair, art: Demo.art(0), words: words)
            if l.ring { f.ring = 1; f.levels = (0..<l.ringBars / 2).map { 0.25 + 0.6 * abs(sin(Double($0) * 0.31)) }; f.bass = 0.6 }
            _ = size
            return Shot(name: name, frame: f, seconds: seconds)
        }
        var all = Heavens.order.map { b in shot("horizon \(b.rawValue)") { $0.space = b; $0.angle = .horizon } }
        for a in [SpaceAngle.fullPlanet, .closeUp, .nightSide] { for b in [SpaceBody.earth, .saturn] { all.append(shot("\(a.rawValue) \(b.rawValue)") { $0.space = b; $0.angle = a }) } }
        all += [
            shot("solar") { $0.space = .solarSystem }, shot("solar earth") { $0.space = .solarSystem; $0.focus = .earth }, shot("solar jupiter") { $0.space = .solarSystem; $0.focus = .jupiter }, shot("solar saturn") { $0.space = .solarSystem; $0.focus = .saturn }, shot("solar sun") { $0.space = .solarSystem; $0.focus = .sun },
            shot("stars") { $0.space = .stars }, shot("shooting stars") { $0.space = .shootingStars }, shot("milky way") { $0.space = .milkyWay }, shot("nebula") { $0.space = .nebula },
        ]
        for f in SpaceFilter.allCases where f != .natural { all.append(shot("filter \(f.rawValue)") { $0.space = .earth; $0.filter = f }) }
        all += [
            shot("blur") { $0.space = .earth; $0.angle = .fullPlanet; $0.blur = 0.6 }, shot("dim") { $0.space = .earth; $0.brightness = 0.5 },
            shot("album art", .albumArt) { _ in }, shot("blurred art", .blurredArt) { _ in }, shot("particles", .albumArt, seconds: 3) { $0.specks = .heavy },
            shot("ring moon", .black) { $0.ring = true }, shot("ring cover", .black) { $0.ring = true; $0.ringDisc = nil; $0.ringColour = .white }, shot("ring sun", .space) { $0.space = .stars; $0.ring = true; $0.ringDisc = .sun; $0.ringX = 0.2; $0.ringY = 0.3; $0.ringSize = 0.7 },
        ]
        return all
    }

    /// Draws one of them as it would be on the screen.
    @MainActor static func render(_ s: Shot, _ size: CGSize = CGSize(width: 1440, height: 900), width: Int = 640) async -> CGImage? {
        guard let b = Backdrop() else { return nil }
        b.resize(size, 1)
        var f = s.frame
        f.dt = 0
        b.prepare(f)
        await until(20) { b.loaded }
        for _ in 0..<Int(s.seconds * 30) { f.dt = 1 / 30; b.move(f) }
        f.dt = 0.02; f.bass = max(f.bass, 0.3)
        b.move(f)                       // the visualizer asks for its picture now
        try? await Task.sleep(nanoseconds: f.ring > 0 ? 500_000_000 : 1_000_000)
        b.prepare(f)
        return b.image(f, width: width)
    }

    @MainActor private static func pictures() async {
        guard Gpu.shared != nil else { check("the graphics chip runs the drawing programs", false); return }
        check("the graphics chip runs the drawing programs", true)
        check("all pictures of space are there", Heavens.order.allSatisfy { Heavens.picture($0.rawValue, 64) != nil } && SpaceChoice.all.flatMap(\.choices).allSatisfy { Heavens.thumb($0.thumb) != nil } && !Heavens.credits.isEmpty)
        var made: [String: CGImage] = [:]
        for s in shots() { made[s.name] = await render(s, width: 320) }
        let empty = shots().filter { s in made[s.name].map { sample($0).average < 0.004 } ?? true }.map(\.name)
        check("every background shows something", empty.isEmpty, empty.joined(separator: ", "))
        func look(_ n: String) -> (at: (Double, Double) -> RGB, average: Double) { made[n].map(sample) ?? ({ _, _ in RGB(0, 0, 0) }, 0) }
        let day = look("fullPlanet earth"), night = look("nightSide earth")
        check("a planet has a day and a night side", day.average > night.average * 1.3, String(format: "%.3f, %.3f", day.average, night.average))
        let grey = look("filter blackAndWhite"), warm = look("filter warm"), cold = look("filter cold"), g = grey.at(0.5, 0.6)
        check("the filters change the colours", abs(g.r - g.b) < 0.03 && warm.at(0.5, 0.62).r - warm.at(0.5, 0.62).b > cold.at(0.5, 0.62).r - cold.at(0.5, 0.62).b)
        check("it can be made darker", look("dim").average < look("horizon earth").average * 0.7)
        // White words must be easy to read on every one of them.
        let bright = shots().filter { !$0.name.contains("ring") }.compactMap { s -> String? in
            guard let i = made[s.name] else { return s.name }
            let p = sample(i).at, most = (0..<9).flatMap { x in (0..<5).map { y in p(0.32 + 0.045 * Double(x), 0.44 + 0.045 * Double(y)).luminance } }.max()!
            return most > 0.28 ? "\(s.name) \(String(format: "%.2f", most))" : nil
        }
        check("words stay readable on all of them", bright.isEmpty, bright.joined(separator: ", "))

        // The solar system: a click finds a planet, and the camera flies there
        let size = CGSize(width: 1440, height: 900)
        if let b = Backdrop() {
            b.resize(size, 1)
            var f = shots().first { $0.name == "solar" }!.frame
            b.prepare(f)
            await until(20) { b.loaded }
            b.prepare(f); _ = b.image(f, width: 320)
            let sun = b.planet(at: CGPoint(x: 0.5, y: 0.5)), jupiter = (b.scene as? SolarScene).map { b.planet(at: $0.place(of: .jupiter)) }
            check("a click finds the planets of the solar system", sun == .sun && jupiter == .jupiter && b.planet(at: CGPoint(x: 0.02, y: 0.02)) == nil, "\(sun.map(\.rawValue) ?? "-"), \((jupiter ?? nil).map(\.rawValue) ?? "-")")
            f.look.space = .mars
            b.prepare(f)
            await until(20) { b.loaded }
            check("another picture takes its place", b.scene is PlanetScene)
        }
    }

    // ---- the light at the edges ----

    @MainActor private static func light() {
        let size = CGSize(width: 1440, height: 900)
        for m in GlowMode.allCases {
            var l = Look()
            l.mode = m
            guard let i = GlowWindow.image(size, l, .standard, bass: 0.5, beat: 1) else { check("the light \(title(m))", false); continue }
            let s = sample(i)
            let edge = stride(from: 0.02, to: 1, by: 0.04).map { max(s.at($0, 0.004).luminance, s.at($0, 0.996).luminance) }.max()!
            check("the light \(title(m)) is strong at the edge and gone in the middle", edge > 0.08 && s.at(0.5, 0.5).luminance == 0, String(format: "%.2f", edge))
        }
    }

    // ---- the Edit panel ----

    @MainActor private static func panel(_ book: EmojiBook) async {
        guard let screen = NSScreen.main else { return }
        let player = Player.shared, s = Settings.shared, list = SongList(player: player, spotify: Spotify(store: KeyStore()), file: nil)
        s.look = Look()
        player.flow.coverSeconds = 0
        player.pretend(Track(title: "Paper Lanterns", artist: "The Demo Lights", album: ""), lyrics: Demo.lyrics)
        player.clock.reset(5)
        let w = LyricsWindow(screen: screen, list: list)
        w.contentView?.layoutSubtreeIfNeeded()
        w.refresh()
        w.edit(true)
        w.contentView?.layoutSubtreeIfNeeded()
        check("the panel opens, and the buttons make room for it", w.editing && w.barFrame.maxX <= screen.frame.width - LyricsWindow.panelWidth + 1, "\(w.barFrame)")
        check("the top of the page is at the top of the screen", w.words.upright)
        let v = PreviewView(w.modelForChecks)
        v.frame = CGRect(x: 0, y: 0, width: 360, height: 225)
        v.layout()
        let at = v.copy?.lyricsPlace ?? .zero, main = w.words.lyricsPlace
        check("the preview is laid out like the screen", abs(at.midX - main.midX) < 0.01 && abs(at.midY - main.midY) < 0.01, "\(at), \(main)")
        v.press(CGPoint(x: at.midX, y: at.midY)); v.drag(CGPoint(x: at.midX - 0.2, y: at.midY + 0.1)); v.release(CGPoint(x: at.midX - 0.2, y: at.midY + 0.1))
        check("the lyrics can be dragged", s.look.lyricsX != nil && abs(s.look.lyricsX! - Double(at.midX - 0.2)) < 0.02, "\(s.look.lyricsX ?? 0), \(s.look.lyricsY ?? 0)")
        s.undo()
        check("and put back", s.look.lyricsX == nil)
        s.choices.photos = []
        v.stop()
        w.edit(false)
        check("the panel closes", !w.editing)
        w.close()
        s.look = Look()
        player.pretend(nil)
        player.flow.coverSeconds = 2
    }

    /// Pictures of all backgrounds, and of the light, to look at: several on each sheet.
    @MainActor static func sheets(_ folder: String) async {
        var all: [(String, CGImage)] = []
        for s in shots() { if let i = await render(s, width: 480) { all.append((s.name, i)) } }
        for m in GlowMode.allCases { var l = Look(); l.mode = m; if let i = GlowWindow.image(CGSize(width: 1440, height: 900), l, .standard, bass: 0.5, beat: 1) { all.append(("light \(m.rawValue)", i)) } }
        let across = 4, down = 4, w = 480, h = 300
        for (n, from) in stride(from: 0, to: all.count, by: across * down).enumerated() {
            guard let c = Canvas.make(across * w, down * h) else { continue }
            c.setFillColor(.black); c.fill(CGRect(x: 0, y: 0, width: across * w, height: down * h))
            for (i, (name, image)) in all[from..<min(all.count, from + across * down)].enumerated() {
                let x = Double(i % across * w), y = Double(i / across * h)
                Canvas.put(image, CGRect(x: x, y: y, width: Double(w), height: Double(h)), c)
                if let label = LyricsView.drawing(name, .systemFont(ofSize: 15), .white, CGSize(width: 220, height: 22), 1) { Canvas.put(label, CGRect(x: x, y: y + 2, width: 220, height: 22), c) }
            }
            if let i = c.makeImage(), let d = NSBitmapImageRep(cgImage: i).representation(using: .png, properties: [:]) { try? d.write(to: URL(fileURLWithPath: "\(folder)/sheet-\(n + 1).png")) }
        }
    }
}
