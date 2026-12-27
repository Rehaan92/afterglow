import AppKit

/// The songs that have played on this Mac, the one that plays and, with Spotify, the ones to come. Used from the main thread.
public final class SongList {
    public static let shared = SongList(player: .shared, spotify: Spotify(store: CommandLine.arguments.contains("--demo") ? KeyStore() : Keychain()), file: CommandLine.arguments.contains("--demo") ? nil : SongList.standardFile)
    private static var standardFile: URL { FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0].appendingPathComponent("Afterglow/songs.json") }

    struct Played: Codable, Equatable { var title: String, artist: String, cover: Data? }
    static let most = 40

    let player: Player, spotify: Spotify
    private let file: URL?
    /// Newest first; the first one is the song that plays now.
    private(set) var played: [Played] = []
    private(set) var next: [Spotify.Song] = []
    /// In the order they play: earlier songs, the current one, songs to come.
    private(set) var items: [Spotify.Song] = []
    /// Where the current song is among them, or nil when nothing plays.
    private(set) var place: Int?
    var watchers: [() -> Void] = []
    /// A song the person chose has been started.
    var picked: () -> Void = {}
    /// How many windows want to know what comes next.
    var viewers = 0 { didSet { if viewers > 0, oldValue == 0 { look() } } }

    private var last: Track?, pictured = false, asking = false, starting = false
    private var chosen = Date.distantPast
    private var pictures: [String: CGImage] = [:]
    private var timer: Timer?

    init(player: Player, spotify: Spotify, file: URL?) {
        self.player = player; self.spotify = spotify; self.file = file
        if let file, let d = try? Data(contentsOf: file) { played = (try? JSONDecoder().decode([Played].self, from: d)) ?? [] }
        spotify.changed = { [weak self] in
            guard let self else { return }
            if !self.spotify.connected { self.next = [] }
            self.build()
            self.look()
        }
        player.watchers.append { [weak self] in self?.playerChanged() }
        let t = Timer(timeInterval: 40, repeats: true) { [weak self] _ in if self?.player.clock.playing == true { self?.look() } }
        t.tolerance = 5
        RunLoop.main.add(t, forMode: .common)
        timer = t
        build()
    }

    private static func key(_ title: String, _ artist: String) -> String { "\(artist)|\(title)".lowercased() }

    private func playerChanged() {
        if player.track != last {
            last = player.track
            pictured = false
            if let t = last {
                // The song that was next is the current one now; the rest moves up without waiting for Spotify. A song that was chosen here
                // goes in front of the queue, so what comes next stays as it was.
                if let at = next.firstIndex(where: { Spotify.same($0.title, t.title) }) { next.removeFirst(at + 1) }
                else if !starting, chosen.timeIntervalSinceNow < -4 { next = [] }
                if player.demo == nil { remember(t) }
            }
            build()
            DispatchQueue.main.asyncAfter(deadline: .now() + 1.2) { [weak self] in self?.look() }
        }
        if !pictured, player.demo == nil, let t = last, let art = player.art, !played.isEmpty, Self.key(played[0].title, played[0].artist) == t.key {
            pictured = true
            played[0].cover = Self.small(art)
            pictures[t.key] = nil
            save()
            build()
        }
    }

    private func remember(_ t: Track) {
        guard !t.title.isEmpty else { return }
        let old = played.first { Self.key($0.title, $0.artist) == t.key }
        played.removeAll { Self.key($0.title, $0.artist) == t.key }
        played.insert(old ?? Played(title: t.title, artist: t.artist, cover: nil), at: 0)
        if played.count > Self.most { played.removeLast(played.count - Self.most) }
        save()
    }

    /// Forgets all but the song that plays now.
    func clear() {
        played = player.track == nil ? [] : Array(played.prefix(1))
        pictures = [:]
        save(); build()
    }

    private func save() {
        guard let file, let d = try? JSONEncoder().encode(played) else { return }
        try? FileManager.default.createDirectory(at: file.deletingLastPathComponent(), withIntermediateDirectories: true)
        try? d.write(to: file, options: .atomic)
    }

    private static func small(_ image: CGImage) -> Data? {
        let n = 112
        guard let c = CGContext(data: nil, width: n, height: n, bitsPerComponent: 8, bytesPerRow: 0, space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue) else { return nil }
        c.interpolationQuality = .high
        c.draw(image, in: CGRect(x: 0, y: 0, width: n, height: n))
        return c.makeImage().flatMap { NSBitmapImageRep(cgImage: $0).representation(using: .jpeg, properties: [.compressionFactor: 0.85]) }
    }

    private func picture(_ p: Played) -> CGImage? {
        let k = Self.key(p.title, p.artist)
        if let there = pictures[k] { return there }
        let image = p.cover.flatMap { NSBitmapImageRep(data: $0)?.cgImage }
        pictures[k] = image
        return image
    }

    private func build() {
        if let demo = player.demo {
            // The demo has two songs of its own, and shows nobody's list.
            items = Demo.tracks.indices.map { Spotify.Song(title: Demo.tracks[$0].title, artist: Demo.tracks[$0].artist, uri: "demo:\($0)", picture: Self.demoArt[$0]) }
            place = demo
        } else {
            let old = played.map { Spotify.Song(title: $0.title, artist: $0.artist, picture: picture($0)) }
            if player.track != nil, let now = old.first { items = Array(old.dropFirst().reversed()) + [now] + next; place = old.count - 1 }
            else { items = Array(old.reversed()) + next; place = nil }
        }
        watchers.forEach { $0() }
    }
    private static let demoArt = Demo.tracks.indices.map(Demo.art)

    /// Asks Spotify what comes next.
    private func look() {
        guard viewers > 0, !asking, spotify.connected, player.demo == nil else { return }
        asking = true
        Task { @MainActor in
            let answer = await spotify.queue()
            asking = false
            guard let answer else { return }
            // Another app may be the one that is heard; then Spotify's queue says nothing about what comes next.
            let ours = player.track.map { t -> Bool in answer.playing.map { Spotify.same($0.title, t.title) } ?? false } ?? false
            let list = ours ? answer.next : []
            if list != next { next = list; build() }
        }
    }

    /// Plays one of the songs. Returns what went wrong in words for the person, or nil.
    @MainActor func play(_ song: Spotify.Song, ahead: Bool) async -> String? {
        if let u = song.uri, u.hasPrefix("demo:"), let n = Int(u.dropFirst(5)) { player.choose(); player.playDemo(n); picked(); return nil }
        // A second click while Spotify is still busy would skip too far.
        if starting { return nil }
        starting = true; chosen = Date()
        defer { starting = false }
        if spotify.canPlay { player.choose() }
        let problem = await spotify.play(song, ahead: ahead)
        if problem == nil { player.checkSoon(); picked() }
        return problem
    }
}
