import AppKit

/// A pretend Spotify, which answers like the real one but touches nobody's account.
final class PretendSpotify {
    struct Item { var title: String, artist: String, id: String; var uri: String { "spotify:track:" + id } }
    var catalogue: [Item] = [], playing: Item?, own: [Item] = [], rest: [Item] = []
    var lag = 0, asleep = false, status = 0, words = "", retry = "", life = 3600, scope = Spotify.scope, refuses = false
    var devices: [[String: Any]] = []
    var log: [String] = [], starts: [[String]] = [], tokens = 0
    private let lock = NSLock()

    var queue: [Item] { own + rest }
    func count(_ s: String) -> Int { log.filter { $0.hasPrefix(s) }.count }

    private func json(_ i: Item) -> [String: Any] { ["name": i.title, "uri": i.uri, "artists": [["name": i.artist]], "album": ["images": [["url": "https://i.scdn.co/image/\(i.id)", "width": 300]]]] }

    func send(_ r: URLRequest) async throws -> (Data, HTTPURLResponse) { lock.withLock { answer(r) } }

    private func answer(_ r: URLRequest) -> (Data, HTTPURLResponse) {
        let url = r.url!, method = r.httpMethod ?? "GET", path = url.path.replacingOccurrences(of: "/v1/", with: "")
        let query = Dictionary((URLComponents(url: url, resolvingAgainstBaseURL: false)?.queryItems ?? []).map { ($0.name, $0.value ?? "") }) { a, _ in a }
        func done(_ code: Int, _ o: Any? = nil, _ head: [String: String] = [:]) -> (Data, HTTPURLResponse) { (o.map { try! JSONSerialization.data(withJSONObject: $0) } ?? Data(), HTTPURLResponse(url: url, statusCode: code, httpVersion: nil, headerFields: head)!) }
        if url.host == "i.scdn.co" { return (NSBitmapImageRep(cgImage: Demo.art(url.path.count % 2)).representation(using: .png, properties: [:])!, done(200).1) }
        if url.host == "accounts.spotify.com" {
            tokens += 1
            log.append("TOKEN " + String(decoding: r.httpBody ?? Data(), as: UTF8.self))
            return refuses ? done(400) : done(200, ["access_token": "a\(tokens)", "refresh_token": "r\(tokens)", "expires_in": life, "scope": tokens == 1 ? scope : ""])
        }
        log.append("\(method) \(path) \(query["uri"] ?? query["q"] ?? query["device_id"] ?? "")")
        if status != 0 { return done(status, ["error": ["message": words]], retry.isEmpty ? [:] : ["Retry-After": retry]) }
        switch (method, path) {
        case ("GET", "me/player/queue"):
            if lag > 0 { lag -= 1; return done(200, ["currently_playing": playing.map(json) as Any? ?? NSNull(), "queue": rest.map(json)]) }
            return done(200, ["currently_playing": playing.map(json) as Any? ?? NSNull(), "queue": queue.map(json)])
        case ("GET", "search"):
            let q = query["q"]!.lowercased()
            return done(200, ["tracks": ["items": catalogue.filter { i in q.split(separator: " ").allSatisfy { "\(i.title) \(i.artist)".lowercased().contains($0) } }.map(json)]])
        case ("POST", "me/player/queue"):
            if asleep { return done(404) }
            if let i = catalogue.first(where: { $0.uri == query["uri"] }) { own.append(i); lag = 1 }
            return done(204)
        case ("POST", "me/player/next"):
            if asleep { return done(404) }
            playing = own.isEmpty ? (rest.isEmpty ? nil : rest.removeFirst()) : own.removeFirst()
            return done(204)
        case ("GET", "me/player/devices"): return done(200, ["devices": devices])
        case ("PUT", "me/player/play"):
            let uris = ((try? JSONSerialization.jsonObject(with: r.httpBody ?? Data())) as? [String: Any])?["uris"] as? [String] ?? []
            starts.append(uris)
            asleep = false
            let all = uris.compactMap { u in catalogue.first { $0.uri == u } }
            playing = all.first; rest = Array(all.dropFirst())
            return done(204)
        default: return done(500)
        }
    }

    /// Ten made-up songs; the first plays, five more follow.
    init() {
        catalogue = ["Paper Lanterns", "Glass Tide", "Slow Comet", "Copper Rain", "Night Ferry", "Hollow Bells", "Salt and Neon", "Window Seat", "Low Orbit", "Second Morning"].enumerated().map { Item(title: $1, artist: $0 % 2 == 0 ? "The Demo Lights" : "Northbound Demo", id: "song\($0)") }
        playing = catalogue[0]; rest = Array(catalogue[1...5])
    }
}

extension SelfCheck {
    @MainActor private static func wait(_ seconds: Double) async { try? await Task.sleep(nanoseconds: UInt64(seconds * 1e9)) }
    @MainActor private static func until(_ most: Double = 4, _ done: () -> Bool) async { let end = Date(timeIntervalSinceNow: most); while !done(), Date() < end { await wait(0.02) } }

    /// Logs in the way a person would, with a pretend browser.
    @MainActor static func connected(_ world: PretendSpotify, _ store: KeyStore = KeyStore()) async -> Spotify {
        let s = Spotify(store: store, send: world.send) { page in
            let q = Dictionary((URLComponents(url: page, resolvingAgainstBaseURL: false)?.queryItems ?? []).map { ($0.name, $0.value ?? "") }) { a, _ in a }
            Task {
                // Something else that knocks first is sent away.
                let stranger = try? await URLSession.shared.data(from: URL(string: q["redirect_uri"]! + "?code=bad&state=wrong")!)
                world.log.append("STRANGER \((stranger?.1 as? HTTPURLResponse)?.statusCode ?? 0)")
                let back = try? await URLSession.shared.data(from: URL(string: q["redirect_uri"]! + "?code=good&state=" + q["state"]!)!)
                world.log.append("BACK \(back.map { String(decoding: $0.0, as: UTF8.self).contains("is connected") } ?? false)")
            }
        }
        s.pause = 0.01
        await s.connect(" 0123456789abcdef0123456789abcdef ")
        await until { world.count("BACK") > 0 }
        return s
    }

    @MainActor static func songs() async {
        _ = NSApplication.shared
        // The login
        var world = PretendSpotify()
        let store = KeyStore()
        let new = Spotify(store: store, send: world.send) { _ in }
        await new.connect("not an id")
        check("a wrong Client ID is explained", new.problem?.contains("32") == true && !new.waiting && world.log.isEmpty)
        var s = await connected(world, store)
        check("logs in through the browser", s.connected && s.canPlay && s.problem == nil && world.log.contains("STRANGER 404") && world.log.contains("BACK true") && world.log.contains { $0.contains("code=good") && $0.contains("code_verifier=") }, world.log.joined(separator: " | "))
        check("stays connected after a restart", Spotify(store: store, send: world.send).canPlay)

        // The real keychain, but only on GitHub's Mac, where nobody has a key in it
        if ProcessInfo.processInfo.environment["GITHUB_ACTIONS"] != nil {
            let chain = Keychain()
            chain.save(Data("one".utf8)); chain.save(Data("two".utf8))
            let kept = Keychain().load()
            chain.save(nil)
            check("the keychain keeps the key, and forgets it", kept == Data("two".utf8) && chain.load() == nil)
        }

        // Queue and search
        let q = await s.queue()
        check("reads what comes next", q?.playing?.title == "Paper Lanterns" && q?.next.map(\.title) == ["Glass Tide", "Slow Comet", "Copper Rain", "Night Ferry", "Hollow Bells"] && q?.next[0].picture != nil)
        var f = await s.search("  low   orbit ")
        check("finds a song", f.songs.map(\.title) == ["Low Orbit"] && f.problem == nil && f.songs[0].artist == "The Demo Lights")
        let before = world.count("GET search")
        _ = await s.search("Low Orbit")
        check("does not ask the same twice", world.count("GET search") == before)

        // Playing
        var p = await s.play(q!.next[2], ahead: true)
        check("goes forward to a song in the queue", p == nil && world.count("POST me/player/next") == 3 && world.playing?.title == "Copper Rain" && world.rest.map(\.title) == ["Night Ferry", "Hollow Bells"])
        world.log = []
        p = await s.play(f.songs[0], ahead: false)
        check("plays a found song, and the playlist goes on", p == nil && world.playing?.title == "Low Orbit" && world.rest.map(\.title) == ["Night Ferry", "Hollow Bells"] && world.count("POST me/player/next") == 1 && world.starts.isEmpty, world.log.joined(separator: " | "))
        p = await s.play(.init(title: "Window Seat", artist: "Northbound Demo"), ahead: false)
        check("plays a song from the list on this Mac", p == nil && world.playing?.title == "Window Seat")
        p = await s.play(.init(title: "Nobody Knows", artist: "Nobody"), ahead: false)
        check("says when Spotify does not have it", p?.contains("Nobody Knows") == true && world.playing?.title == "Window Seat")
        world.own = [world.catalogue[9]]
        p = await s.play(f.songs[0], ahead: false)
        check("songs that were queued by hand do not get in the way", p == nil && world.playing?.title == "Low Orbit" && world.starts.last?.first == world.catalogue[8].uri && world.starts.last?.contains(world.catalogue[4].uri) == true)
        world.asleep = true; world.devices = [["id": "tv", "type": "TV", "name": "Living room"]]
        p = await s.play(f.songs[0], ahead: false)
        check("never starts on another device", p == Spotify.noPlayer.text)
        world.devices.append(["id": "mac", "type": "Computer", "name": "Desk"])
        p = await s.play(f.songs[0], ahead: false)
        check("starts Spotify on this Mac", p == nil && world.log.contains("PUT me/player/play mac"))

        // Trouble
        for (code, words, expected) in [(403, "Premium required", "Premium"), (403, "Insufficient client scope", "once more"), (403, "Restriction violated", "right now"), (500, "", "problem")] {
            world.status = code; world.words = words
            f = await s.search("trouble \(code) \(words)")
            check("explains \(code) \(words)", f.problem?.contains(expected) == true, f.problem ?? "")
        }
        world.status = 429; world.retry = "150"
        f = await s.search("busy")
        let asked = world.log.count
        world.status = 0
        let again = await s.search("busy again")
        check("waits when Spotify asks for it", f.problem?.contains("3 minutes") == true && again.problem == f.problem && world.log.count == asked)
        world = PretendSpotify(); world.life = 30
        s = await connected(world)
        let renewed = s
        async let one = renewed.search("glass"), two = renewed.search("comet")
        let both = await (one, two)
        check("renews its key once, and keeps what was allowed", both.0.songs.count == 1 && both.1.songs.count == 1 && s.canPlay && world.count("TOKEN grant_type=refresh") <= 2 && world.log.contains { $0.contains("refresh_token=r1") } && world.log.filter { $0.contains("refresh_token=r1") }.count == 1)
        world.refuses = true
        f = await s.search("night")
        check("asks to connect again when the permission is gone", !s.connected && f.problem?.contains("connect again") == true && s.problem == f.problem)

        await wheel()
    }

    @MainActor private static func wheel() async {
        let world = PretendSpotify(), s = await connected(world), player = Player.shared
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent("afterglow-check-\(UUID().uuidString)"), file = folder.appendingPathComponent("songs.json")
        defer { try? FileManager.default.removeItem(at: folder) }
        let list = SongList(player: player, spotify: s, file: file)
        func song(_ i: Int) -> Track { Track(title: world.catalogue[i].title, artist: world.catalogue[i].artist, album: "") }
        list.viewers = 1
        player.pretend(song(7)); player.pretend(song(6)); player.pretend(song(0), lyrics: Demo.lyrics)
        await until { !list.next.isEmpty }
        check("the list has what played, what plays and what comes", list.items.map(\.title) == ["Window Seat", "Salt and Neon", "Paper Lanterns", "Glass Tide", "Slow Comet", "Copper Rain", "Night Ferry", "Hollow Bells"] && list.place == 2, list.items.map(\.title).joined(separator: ", "))
        check("it is kept on this Mac", SongList(player: player, spotify: s, file: file).played.map(\.title) == ["Paper Lanterns", "Salt and Neon", "Window Seat"])

        let size = NSScreen.main?.frame.size ?? CGSize(width: 1440, height: 900)
        let w = MoonWheel(screen: size)
        w.set(list.items, list.place)
        check("the moon shows songs around the current one", w.chosen?.title == "Paper Lanterns" && w.shown.contains { $0.title == "Salt and Neon" && $0.angle > 44 } && w.shown.contains { $0.title == "Glass Tide" && $0.angle < 44 } && w.shown.first { $0.title == "Paper Lanterns" }?.seen == 1)
        var clicked: [String] = []
        w.clicked = { clicked.append("\($0.title) \($1)") }
        w.turn(1); w.turn(1)
        check("the wheel goes on", w.browsed && w.chosen?.title == "Slow Comet" && clicked.isEmpty)
        for _ in 0..<4 { w.turn(-0.25) }
        check("small parts of a step add up", w.chosen?.title == "Glass Tide")
        w.choose()
        w.turn(-3); w.choose()
        check("choosing says which way the song is", clicked == ["Glass Tide true", "Window Seat false"], clicked.joined(separator: ", "))
        w.turn(99)
        check("the wheel ends at the last song", w.chosen?.title == "Hollow Bells")
        w.patience = 0.2; w.turn(-1)
        await until { !w.browsed }
        check("it turns back by itself", w.chosen?.title == "Paper Lanterns" && !w.browsed)

        // The songs can be hit where they are drawn.
        let u = Double(w.radius) / Double(MoonWheel.reach), at = w.shown.first { $0.title == "Glass Tide" }!.angle * .pi / 180
        func spot(_ far: Double, _ a: Double) -> CGPoint { CGPoint(x: 14 * u + cos(a) * far * u, y: 14 * u + sin(a) * far * u) }
        await wait(1.2); w.update()
        check("a click finds the song", w.target(spot(250, at)) == 3 && w.target(spot(250, 44 * .pi / 180)) == nil && w.target(spot(60, 0.8)) == nil && w.target(spot(700, at)) == nil)
        w.turn(2)
        check("the moon itself plays the song the wheel is at", w.target(spot(60, 0.8)) == 4)

        if let globe = MoonBall(size: 200) {
            let a = globe.image(0)!.dataProvider!.data! as Data, b = globe.image(90)!.dataProvider!.data! as Data
            check("the moon has a day and a night side, and turns", a[60 * 200 + 120] > 60 && a[170 * 200 + 60] < 70 && a != b, "\(a[60 * 200 + 120]), \(a[170 * 200 + 60])")
            let big = MoonBall(size: 512)!, start = Date()
            for i in 0..<60 { _ = big.image(Double(i)) }
            print(String(format: "       drawing the moon: %.1f ms", Date().timeIntervalSince(start) / 60 * 1000))
        } else { check("the picture of the moon is there", false) }

        // The full-screen window
        guard let screen = NSScreen.main else { print("       (no screen here)"); return }
        let window = LyricsWindow(screen: screen, list: list)
        window.contentView?.layoutSubtreeIfNeeded()
        check("fills the screen exactly", window.frame == screen.frame && window.words.frame.size == screen.frame.size, "\(window.frame) on \(screen.frame)")
        check("the buttons keep clear of the songs", window.barFrame.minX >= window.words.aside && window.barFrame.maxX <= screen.frame.width, "\(window.barFrame)")
        player.flow.coverSeconds = 0
        window.words.refresh()
        check("shows the lyrics", window.words.page == .lyrics && window.words.aside > 0)
        func scroll(_ by: Int32) { if let c = CGEvent(scrollWheelEvent2Source: nil, units: .line, wheelCount: 1, wheel1: by, wheel2: 0, wheel3: 0), let e = NSEvent(cgEvent: c) { window.scrollWheel(with: e) } }
        scroll(-1); scroll(-1)
        check("scrolling down goes to the songs to come", window.wheel.chosen?.title == "Slow Comet", window.wheel.chosen?.title ?? "")
        scroll(1)
        check("scrolling up goes back", window.wheel.chosen?.title == "Glass Tide")
        var chosen = 0
        list.picked = { chosen += 1 }
        world.log = []; world.lag = 3
        window.wheel.choose()
        await until { player.track?.title == "Glass Tide" }
        check("a chosen song is shown at once, with its cover", player.guessing && world.playing?.title == "Paper Lanterns" && player.art != nil && window.wheel.chosen?.title == "Glass Tide", "\(player.guessing) \(world.playing?.title ?? "")")
        player.pretendReport(song(0), 180, at: 60)
        check("the song before does not come back meanwhile", player.track?.title == "Glass Tide" && player.guessing)
        await until { chosen == 1 }
        player.pretendReport(Track(title: "Glass Tide", artist: world.catalogue[1].artist, album: "Low Water"), 200, at: 0.4)
        check("and stays when it begins", !player.guessing && player.track?.album == "Low Water" && player.clock.duration == 200 && player.clock.position < 3 && list.next.first?.title == "Slow Comet" && list.played.prefix(2).map(\.title) == ["Glass Tide", "Paper Lanterns"], "\(list.next.first?.title ?? "") \(list.played.map(\.title))")
        check("a chosen song plays", chosen == 1 && world.playing?.title == "Glass Tide" && player.chose)
        player.pretend(song(1), lyrics: Demo.lyrics, playing: false)
        window.words.refresh()
        check("it leads straight to the lyrics, even while the song is still starting", window.words.page == .lyrics && window.wheel.chosen?.title == "Glass Tide" && !window.wheel.browsed)
        player.pretend(song(1), lyrics: nil)
        window.words.refresh()
        check("a song without lyrics shows its cover", window.words.page == .cover)
        let kept = list.played.map(\.title)
        _ = await list.play(.init(title: "Nobody Knows", artist: "Nobody"), ahead: false)
        player.pretend(song(1))
        check("a song that never came is not kept in the list", list.played.map(\.title) == kept, list.played.map(\.title).joined(separator: ", "))
        s.disconnect()
        window.wheel.turn(-1)
        var problem: String?
        window.wantsSongs = { problem = $0 }
        window.wheel.choose()
        await until { problem != nil }
        check("without Spotify it says what to do", problem == Spotify.again.text)
        window.close()

        await picker(folder)
        player.pretend(nil)
    }

    @MainActor private static func picker(_ folder: URL) async {
        let player = Player.shared, off = SongsWindow(SongList(player: player, spotify: Spotify(store: KeyStore()), file: nil))
        check("without Spotify the window explains how to connect it", off.missing?.contains(Spotify.redirect) == true && !off.box.isEnabled && off.rows.isEmpty)
        off.close()
        let world = PretendSpotify(), s = await connected(world), list = SongList(player: player, spotify: s, file: folder.appendingPathComponent("more.json"))
        player.pretend(Track(title: "Second Morning", artist: "Northbound Demo", album: "")); player.pretend(Track(title: "Paper Lanterns", artist: "The Demo Lights", album: ""))
        let w = SongsWindow(list)
        func titles() -> [String] { w.rows.map { switch $0 { case .head(let t): return "[\(t)]"; case .song(let l): return l.song.title } } }
        await until { !list.next.isEmpty }
        check("shows the songs to come and the earlier ones", titles() == ["[Up next on Spotify]", "Glass Tide", "Slow Comet", "Copper Rain", "Night Ferry", "Hollow Bells", "[Played before]", "Second Morning"] && w.missing == nil, titles().joined(separator: ", "))
        // Long enough that a busy Mac still types faster
        w.patience = 1
        for t in ["low", "low o", "low orb"] { w.box.stringValue = t; w.typed(); await wait(0.03) }
        await until { w.ready }
        w.patience = 0.15
        check("searches once the typing pauses", titles() == ["[Found on Spotify]", "Low Orbit"] && world.count("GET search") == 1, titles().joined(separator: ", "))
        w.box.stringValue = "zzz"; w.typed()
        await until { w.ready }
        check("says when nothing is found", w.says.contains("found nothing") && w.rows.isEmpty)
        w.box.stringValue = "orbit"; w.typed()
        await until { w.ready }
        var picked = false
        list.picked = { picked = true; w.close() }
        w.choose(0); w.choose(1); w.choose(1)
        await until { picked }
        check("a click plays the song once and closes the window", picked && world.playing?.title == "Low Orbit" && world.count("POST me/player/next") == 1 && list.viewers == 0)
    }

    /// Every style over some background, the Edit panel, the lyrics over the desktop and the other windows.
    @MainActor private static func looksOnScreen(_ screen: NSScreen, _ list: SongList, _ shot: (String) async -> Void) async {
        let player = Player.shared, s = Settings.shared, song = Track(title: "Paper Lanterns", artist: "The Demo Lights", album: "")
        player.pretend(song, lyrics: Demo.lyrics)
        player.flow.coverSeconds = 0
        let w = LyricsWindow(screen: screen, list: list)
        w.onTop = true
        w.makeKeyAndOrderFront(nil)
        for (style, body) in zip(LyricsStyle.allCases, [SpaceBody.earth, .stars, .nebula, .saturn, .solarSystem]) {
            var l = Look()
            l.style = style; l.background = .space; l.space = body; l.ring = style == .poster
            s.look = l
            player.clock.reset(11); w.songsChanged(); w.refresh()
            await wait(3.2)
            await shot("style-\(style.rawValue)")
        }
        s.look.style = .focus; s.look.ring = true
        w.edit(true)
        player.clock.reset(11); w.refresh()
        await wait(3)
        await shot("edit")
        w.close()
        s.look = Look()
        let d = DesktopLyrics()
        player.clock.reset(12); d.wake()
        await wait(1.2)
        await shot("desktop")
        d.close()
        let panes: [(String, PaneWindow)] = [("space", PaneWindow("Choose a space background", SpacePicker {})), ("settings", PaneWindow("Afterglow settings", SettingsPane())), ("player", PaneWindow("Afterglow", SmallPlayer(lyrics: {}, songs: {}, settings: {}), resizable: true))]
        for (name, p) in panes { p.makeKeyAndOrderFront(nil); await wait(0.8); await shot(name); p.close() }
        // Two screens: what each of them shows
        s.choices.twoScreens = true; s.look.background = .space
        for (name, role) in [("two-controls", ViewRole.controls), ("two-lyrics", .stage)] {
            let w = LyricsWindow(screen: screen, list: list, role: role)
            w.onTop = true
            player.clock.reset(11); w.makeKeyAndOrderFront(nil); w.refresh()
            await wait(2)
            w.wake()
            await wait(0.6)
            await shot(name)
            w.close()
        }
        s.choices.twoScreens = false; s.look = Look()
        let wall = LyricsWindow(screen: screen, list: list, role: .wallpaper, behind: true)
        player.clock.reset(12); wall.orderFrontRegardless(); wall.refresh()
        await wait(2)
        await shot("wallpaper")
        wall.close()
    }

    /// Real windows with a pretend Spotify, for looking at.
    @MainActor public static func pictures(_ folder: String) async {
        let world = PretendSpotify(), s = await connected(world), player = Player.shared, list = SongList(player: player, spotify: s, file: nil)
        NSApplication.shared.setActivationPolicy(.accessory)
        for i in [9, 8, 7, 6, 0] { player.pretend(Track(title: world.catalogue[i].title, artist: world.catalogue[i].artist, album: ""), lyrics: Demo.lyrics) }
        guard let screen = NSScreen.main else { return }
        func shot(_ name: String) async {
            let p = Process()
            p.executableURL = URL(fileURLWithPath: "/usr/sbin/screencapture")
            p.arguments = ["-x", "\(folder)/\(name).png"]
            try? p.run()
            await until(8) { !p.isRunning }
        }
        let w = LyricsWindow(screen: screen, list: list)
        w.onTop = true
        w.makeKeyAndOrderFront(nil)
        w.refresh(); w.wake()
        player.clock.reset(12.4)
        await until { !list.next.isEmpty }
        await wait(1.6)
        await shot("moon")
        w.wheel.turn(3)
        await wait(0.6)
        await shot("moon-turned")
        player.clock.setPlaying(false); w.refresh()
        await wait(1)
        await shot("moon-cover")
        let songs = SongsWindow(list)
        songs.level = NSWindow.Level(rawValue: NSWindow.Level.mainMenu.rawValue + 2)
        songs.makeKeyAndOrderFront(nil)
        await wait(1)
        await shot("songs")
        songs.box.stringValue = "demo"; songs.typed()
        await wait(1.5)
        await shot("songs-found")
        songs.close(); w.close()
        await looksOnScreen(screen, list, shot)
        await sheets(folder)
    }
}
