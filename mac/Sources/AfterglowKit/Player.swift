import AppKit

/// What is playing now, from Spotify, Apple Music or the built-in demo. Used from the main thread.
public final class Player {
    public enum Lyrics { case searching, found, none, offline }

    public static let shared = Player()
    public static func now() -> Double { CACurrentMediaTime() }

    public private(set) var track: Track?
    public private(set) var art: CGImage?
    /// The colours of the album cover.
    public private(set) var colours = ColourPair.standard
    /// The colours that are shown: the album's or the person's own, gliding from one to the next.
    let shown = ColourFade(.standard)
    /// Cover or lyrics.
    let flow = CoverFlow(Player.now)
    /// Whether music plays. Pauses shorter than half a second, as between two songs, don't count.
    public private(set) var steady = false
    /// 0 to 100, or nil while no music app is there.
    public private(set) var volume: Double?
    public private(set) var timeline: LyricsTimeline?
    public private(set) var lyrics = Lyrics.none
    /// The demo song being shown.
    public private(set) var demo: Int?
    /// Seconds this song's lyrics are moved; positive shows them sooner.
    public private(set) var offset = 0.0
    /// A music app that is open but that Afterglow may not see.
    public private(set) var refused: String?
    /// macOS is showing its question about a music app right now.
    public private(set) var asking = false
    public let clock = PlaybackClock(now: Player.now)
    public var watchers: [() -> Void] = []
    /// A song that was chosen but has not begun yet waits at its beginning.
    public var lyricsTime: Double { (guessing ? 0 : clock.position) + offset + settings.choices.timing }

    /// The person has just changed the song here, so its lyrics are shown as soon as they are known, without the cover first.
    public var chose: Bool { flow.chose }

    /// The song that is shown was chosen here, and the music app has not confirmed it yet.
    var guessing: Bool { guess.song != nil }
    /// Spotify has been told to go on to the next song.
    var wentOn: () -> Void = {}
    private let guess = SongGuess(Player.now)
    private var space: SongSpace!
    private var held = false, raw: String?, made: (EmojiLevel, IconStyle)?, resting: Timer?, volumeSet = -Double.infinity
    private var settings: Settings { .shared }
    private var current: MusicApp?
    private var timer: Timer?
    private var asked = Set<String>(), allowed = Set<String>()
    private var lookup = 0, picture = 0
    private let finder: LyricsFinder
    private let emojis: EmojiBook?
    private let saved = UserDefaults.standard

    private init() {
        let caches = FileManager.default.urls(for: .cachesDirectory, in: .userDomainMask)[0]
        finder = LyricsFinder(folder: caches.appendingPathComponent("Afterglow/lyrics"))
        // The person's own list, if there is one
        let own = (try? Data(contentsOf: Self.ownEmojis)).flatMap { EmojiBook(json: $0) }
        emojis = own ?? Bundle.main.url(forResource: "emojis", withExtension: "json").flatMap { try? Data(contentsOf: $0) }.flatMap { EmojiBook(json: $0) }
        space = SongSpace(.shared) { [weak self] in self.map { SongSpace.Known(track: $0.track, art: $0.art, colours: $0.colours, lyrics: $0.timeline) } ?? .init() }
    }

    static let ownEmojis = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0].appendingPathComponent("Afterglow/emojis.json")

    public func start() {
        for app in MusicApp.all {
            // The apps announce every change themselves; the pause lets an app that is quitting finish.
            DistributedNotificationCenter.default().addObserver(forName: app.changed, object: nil, queue: .main) { [weak self] n in
                let goes = ["Playing", "Paused"].contains(n.userInfo?["Player State"] as? String ?? "")
                DispatchQueue.main.asyncAfter(deadline: .now() + (goes ? 0.02 : 0.25)) { self?.check() }
            }
        }
        let t = Timer(timeInterval: 1.5, repeats: true) { [weak self] _ in self?.check() }        // corrects the song clock and notices new apps
        t.tolerance = 0.2
        RunLoop.main.add(t, forMode: .common)
        timer = t
        settings.watchers.append { [weak self] in self?.settingsChanged() }
        settingsChanged()
        check()
    }

    /// The person changes the song, which leads straight to its lyrics.
    public func choose() {
        flow.chosen()
        changed()
        DispatchQueue.main.asyncAfter(deadline: .now() + 6.1) { [weak self] in self?.changed() }
    }

    /// Spotify has been told to play something else.
    func checkSoon() {
        // Two apps at once would be a mess.
        if let current, current.id != MusicApp.all[0].id, clock.playing, demo == nil { current.tell("pause") }
        if demo != nil { endDemo() }
        look()
    }
    private func look() { for t in [0.3, 0.8, 1.5, 2.2, 3.2] { DispatchQueue.main.asyncAfter(deadline: .now() + t) { [weak self] in if t < 2 || self?.guessing == true { self?.check() } } } }

    /// Shows a song that was just asked for, without waiting for the music app.
    /// - cover: a small one will do; the app's own replaces it.
    /// - passing: titles that the app goes through on its way there.
    /// - album, length: when they are known, the lyrics are there at once too.
    func expect(_ song: Track, cover: CGImage?, passing: [String] = [], album: String = "", length: Double = 0) {
        // Without a music app there is nothing that could confirm it.
        guard let now = track, demo == nil, held || current != nil, song.key != now.key else { return }
        guess.start(song, current: now, passing: passing)
        guessAlbum = album
        show(song, length)
        if let cover { setArt(cover) }
        changed()
    }
    private var guessAlbum = ""

    /// Spotify is what is heard, so it can be told directly.
    var followsSpotify: Bool { demo == nil && !held && !guessing && current?.id == MusicApp.all[0].id }
    /// One song forward, without showing anything yet.
    func forward() { current?.tell("next track") }

    /// Looks up the lyrics of songs that come next, so that they are there when the song is.
    func prepare(_ songs: [(song: Track, length: Double)]) {
        if held || demo != nil { return }
        preparing?.cancel()
        preparing = Task { @MainActor in
            // The song that plays now goes first.
            try? await Task.sleep(nanoseconds: 500_000_000)
            for (song, length) in songs where length > 0 && finder.saved(song, duration: length) == nil {
                if Task.isCancelled { return }
                _ = try? await finder.find(song, duration: length)
            }
        }
    }
    private var preparing: Task<Void, Never>?

    /// It will not come after all.
    func unexpect() { if guessing { guess.stop(); check() } }

    /// For the checks: a song as if a music app played it.
    func pretend(_ song: Track?, lyrics lrc: String? = nil, playing: Bool = true) {
        held = true; demo = nil; guess.stop()
        show(song, song == nil ? 0 : 180)
        clock.setPlaying(playing)
        resting?.invalidate(); resting = nil
        steady = playing; flow.set(playing: playing)
        finish(lookup, lrc)
        lookup += 1
        changed()
    }

    /// For the checks: what a music app says after a song was guessed.
    func pretendReport(_ song: Track, _ length: Double, at: Double) { if hear(song, length, at) { changed() } }

    /// What the music app plays now. False when that is only the song before the one that was chosen.
    private func hear(_ song: Track, _ length: Double, _ at: Double) -> Bool {
        switch guess.hear(song) {
        case .old: return false
        case .right:
            // It has been shown for a moment, but it begins only now, and now its length is known too.
            if song.key != track?.key { offset = saved.double(forKey: "offset " + song.key) }
            let there = lyrics == .found && abs(clock.duration - length) <= 1.5
            track = song; lastSong = song
            clock.duration = length
            clock.reset(at)
            if !there { findLyrics(atOnce: true) }
        case .none, .wrong: show(song, length)
        }
        return true
    }

    private func check() {
        if held { return }
        if let demo {
            if clock.position >= Demo.length - 0.05 { playDemo((demo + 1) % Demo.tracks.count) }
            return
        }
        let open = MusicApp.all.filter(\.running)
        if refused != nil, !open.contains(where: { $0.name == refused }) { refused = nil; changed() }
        for app in open where !allowed.contains(app.id) && !asked.contains(app.id) { ask(app) }
        let states = open.filter { allowed.contains($0.id) }.compactMap { app in app.read().map { (app, $0) } }
        // Follows the app that is playing; when nothing is, stays with the last one.
        let pick = states.first { $0.0 === current && $0.1.playing } ?? states.first { $0.1.playing } ?? states.first { $0.0 === current } ?? states.first
        guard let (app, s) = pick else {
            current = nil
            if track != nil || clock.playing { clock.setPlaying(false); show(nil, 0); changed() }
            return
        }
        current = app
        let was = (track, clock.playing, guessing)
        clock.setPlaying(s.playing)
        if !hear(s.track, s.duration, s.current) { if was.1 != clock.playing { changed() }; return }
        clock.report(s.current)
        // Right after a song begins or goes on, music apps may still name an old position, so they are asked again soon.
        if s.playing, was.0 != track || !was.1 { look() }
        // What has just been set takes a moment to arrive.
        if Player.now() - volumeSet > 2 { volume = s.volume }
        if was.0 != track || was.2 { loadArt(app, s.artLink) }
        if was.0 != track || was.1 != clock.playing || was.2 { changed() }
    }

    private func ask(_ app: MusicApp) {
        asked.insert(app.id)
        DispatchQueue.global().async { [self] in
            var answer = app.access(ask: false)
            if answer == .notAsked {
                DispatchQueue.main.sync { asking = true; changed() }
                answer = app.access(ask: true)
            }
            DispatchQueue.main.async { [self] in
                asking = false
                switch answer {
                case .yes: allowed.insert(app.id); refused = nil; check()
                case .closed, .notAsked: asked.remove(app.id)
                case .no:
                    refused = app.name
                    // It can be switched on later in System Settings, so look again now and then.
                    DispatchQueue.main.asyncAfter(deadline: .now() + 15) { [self] in asked.remove(app.id) }
                }
                changed()
            }
        }
    }

    private func show(_ next: Track?, _ duration: Double) {
        let known = clock.duration
        clock.duration = duration
        if next == track {
            // Some songs get their right length a moment after the title; it decides which lyrics fit.
            if next != nil, duration > 0, abs(duration - known) > 1.5 { findLyrics() }
            return
        }
        track = next
        clock.reset()
        picture += 1
        art = nil
        colours = .standard
        pickColours()
        timeline = nil
        raw = nil
        lyrics = .none
        if next != nil {
            // The look can change with every song.
            if let first = lastSong, first != next { newLook() }
            lastSong = next
            missed = 0
            flow.newSong()
            space.newSong()
        }
        offset = next.map { saved.double(forKey: "offset " + $0.key) } ?? 0
        lookup += 1
        if next != nil { findLyrics() }
    }

    /// How often the lyrics service could not be reached for this song.
    private var missed = 0

    private func findLyrics(atOnce: Bool = false) {
        guard var song = track else { return }
        if guessing { song.album = guessAlbum }
        lookup += 1
        let id = lookup, length = clock.duration
        if let demo { finish(id, demo == 0 ? Demo.lyrics : nil); return }
        lyrics = .searching
        // Which lyrics fit is only known with the length of the song, and that comes with the song.
        if held || guessing && length <= 0 { return }
        if let there = finder.saved(song, duration: length) {
            DispatchQueue.main.async { [self] in finish(id, there.isEmpty ? nil : there) }
            return
        }
        let wait: UInt64 = atOnce ? 0 : guessing || chose ? 120_000_000 : 400_000_000, wanted = song
        Task { @MainActor in
            do {
                // People skip through songs; only look up the one they stay on.
                if wait > 0 { try await Task.sleep(nanoseconds: wait) }
                guard id == lookup else { return }
                finish(id, try await finder.find(wanted, duration: length) { [weak self] lrc in
                    if let self, id == self.lookup, self.lyrics == .searching { self.finish(id, lrc) }
                })
            } catch {
                guard id == lookup else { return }
                lyrics = .offline
                changed()
                missed += 1
                try? await Task.sleep(nanoseconds: missed <= 3 ? 4_000_000_000 : 20_000_000_000)
                if id == lookup { findLyrics() }
            }
        }
    }

    private func finish(_ id: Int, _ lrc: String?) {
        if id != lookup { return }
        // They are on the screen already.
        if lyrics == .found, lrc != nil, lrc == raw { return }
        raw = lrc
        make()
        lyrics = timeline == nil ? .none : .found
        space.lyricsCame()
        changed()
    }

    private func make() {
        made = (settings.look.emojis, settings.look.icons)
        timeline = LyricsTimeline(lrc: raw, duration: clock.duration, emojis: emojis, level: settings.look.emojis, icons: settings.look.icons)
    }

    private func settingsChanged() {
        flow.coverSeconds = settings.choices.coverSeconds
        pickColours()
        if raw != nil, let made, made != (settings.look.emojis, settings.look.icons) { make() }
        changed()
    }

    private func pickColours() { shown.go(settings.look.ownColours ? settings.look.ownPair : colours) }

    private var lastSong: Track?
    private func newLook() {
        var l = settings.look
        if settings.choices.shuffle { l.style = l.style.another() }
        settings.change(quietly: l)
        if l.spaceShuffle == .everySong { nextPlanet() }
    }

    /// Another planet, or another of the person's photos.
    func nextPlanet() {
        var l = settings.look
        if l.background == .space, l.match { return }
        if l.background == .space { l.space = Heavens.another(l.space); l.focus = nil }
        else if l.background == .photo, let other = settings.choices.photos.filter({ $0 != l.photo }).randomElement() { l.photo = other }
        settings.change(quietly: l)
    }

    private func loadArt(_ app: MusicApp, _ link: String) {
        picture += 1
        let id = picture
        if let data = app.art() { setArt(Self.image(data)); return }
        guard let url = URL(string: link), url.scheme == "https" else { return }
        Task { @MainActor in
            guard let (data, _) = try? await URLSession.shared.data(from: url), id == picture else { return }
            setArt(Self.image(data))
            changed()
        }
    }

    private static func image(_ data: Data) -> CGImage? { NSBitmapImageRep(data: data)?.cgImage }

    private func setArt(_ image: CGImage?) {
        art = image
        colours = image.map { Palette.extract($0) } ?? .standard
        pickColours()
        if image != nil { space.coverCame() }
    }

    // Controls

    public func toggle() {
        if demo != nil { clock.setPlaying(!clock.playing); changed() } else { act("playpause") }
    }

    public func skip(_ by: Int) {
        choose()
        if let demo { playDemo((demo + by + Demo.tracks.count) % Demo.tracks.count) } else {
            // Going back can lead to the song before, which would look like old news.
            if by < 0 { guess.stop() }
            act(by > 0 ? "next track" : "previous track")
            if by > 0, current?.id == MusicApp.all[0].id { wentOn() }
            look()
        }
    }

    /// Forward or back inside the song.
    public func seek(_ by: Double) {
        let to = min(max(0, clock.position + by), max(0, clock.duration - 1))
        if demo == nil { act("set player position to \(String(format: "%.2f", to))") }
        clock.reset(to)
        changed()
    }

    /// The volume of the music app itself, 0 to 100.
    public func setVolume(_ to: Double) {
        volume = to; volumeSet = Player.now()
        if demo == nil { current?.tell("set sound volume to \(Int(to.rounded()))") }
    }

    private func act(_ command: String) {
        current?.tell(command)
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.08) { [weak self] in self?.check() }
    }

    public func shiftLyrics(_ by: Double) {
        guard let track else { return }
        offset = ((offset + by) * 10).rounded() / 10
        if demo == nil { if offset == 0 { saved.removeObject(forKey: "offset " + track.key) } else { saved.set(offset, forKey: "offset " + track.key) } }
        changed()
    }

    // Demo

    public func playDemo(_ index: Int = 0) {
        demo = index
        show(nil, 0)
        show(Demo.tracks[index], Demo.length)
        setArt(Demo.art(index))
        clock.setPlaying(true)
        changed()
    }

    public func seekDemo(_ to: Double) { if demo != nil { clock.reset(to); changed() } }

    public func endDemo() {
        demo = nil
        clock.setPlaying(false)
        show(nil, 0)
        check()
        changed()
    }

    private func changed() {
        flow.lyrics = lyrics
        if clock.playing {
            resting?.invalidate(); resting = nil
            steady = true; flow.set(playing: true)
        } else if steady, resting == nil {
            resting = Timer.scheduledTimer(withTimeInterval: 0.5, repeats: false) { [weak self] _ in
                guard let self else { return }
                self.resting = nil
                self.steady = false; self.flow.set(playing: false)
                self.changed()
            }
        }
        watchers.forEach { $0() }
    }
}
