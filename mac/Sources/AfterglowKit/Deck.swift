import AppKit

/// How the pictures get from one song to the next. The sound only ever pauses in between.
enum HopKind: String, Codable, CaseIterable {
    case auto, starJump, ripples, curtain, turntable, mosaic, glide
    var name: String { switch self { case .auto: return "DJ's choice"; case .starJump: return "Star jump"; case .ripples: return "Ripples"; case .curtain: return "Light curtain"; case .turntable: return "Turntable"; case .mosaic: return "Mosaic"; case .glide: return "Glide" } }

    /// Lively ones for lively songs, quiet ones for quiet songs, and never the same twice in a row.
    static func fitting(_ next: Card?, after before: HopKind) -> HopKind {
        let energy = next?.energy ?? 0, vibes = next?.vibes ?? 0
        let lively = energy >= 4 || energy == 0 && vibes & (Vibe.party.rawValue | Vibe.hype.rawValue) != 0
        let calm = !lively && (energy == 1 || energy == 2 || vibes & (Vibe.chill.rawValue | Vibe.sad.rawValue | Vibe.lateNight.rawValue) != 0)
        let fit: [HopKind] = lively ? [.starJump, .curtain, .mosaic] : calm ? [.ripples, .turntable, .glide] : [.starJump, .ripples, .curtain, .turntable, .mosaic, .glide]
        return fit.filter { $0 != before }.randomElement() ?? .glide
    }
}

/// The DJ for Spotify. It chooses a song, lets Spotify play its key part and goes on to the next one: from a set of links, from a random
/// mix, or along the person's own queue. It only does what a hand could do: play, next, jump, and start a song. The sound stays Spotify's
/// own, and two songs never play at once. Used from the main thread.
final class Deck: ObservableObject {
    static let shared = Deck(player: .shared, list: .shared, settings: .shared, folder: CommandLine.arguments.contains("--demo") || ProcessInfo.processInfo.processName == "Checks" ? nil : FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0].appendingPathComponent("Afterglow/dj"))

    enum Mode { case off, queue, set, mix }
    /// A change of songs, for the pictures.
    enum Scene { case begin(HopKind, title: String?, artist: String, art: CGImage?, old: CGImage?), land(title: String, artist: String, art: CGImage?), cancel }

    private static let ahead = 6, lead = 0.6
    let book: DjBook
    private let player: Player, list: SongList, settings: Settings, finder: MixFinder
    private var played: [Card] = [], dead = Set<ObjectIdentifier>()
    private var timer: Timer?, kind = HopKind.auto
    private var run = 0, jumps = 0, poor = 0, at = 0.0, strange = 0.0, jumpAt = 0.0, worded = false, painted: CGImage?
    /// What Spotify calls the song that plays. It can differ from the link that was opened.
    private var playing: String?
    private var gathering = false, notBefore = 0.0, choices = 0, length = 0, languages: [String] = [], mix = MixKind.both, mood = 0

    private(set) var mode = Mode.off
    /// On its way from one song to the next.
    private(set) var changing = false
    /// The name of the set that plays.
    private(set) var party: String?
    private(set) var current: Pick?
    /// What comes, as far as it is known. Empty along the person's own queue, whose order only Spotify knows.
    private(set) var next: [Pick] = []
    private(set) var starts = 0.0, ends = 0.0
    /// What the person should know.
    private(set) var note: String?
    var scenes: [(Scene) -> Void] = []
    var on: Bool { mode != .off }
    var position: Double { player.clock.position }

    private init(player: Player, list: SongList, settings: Settings, folder: URL?) {
        self.player = player; self.list = list; self.settings = settings
        book = DjBook(folder: folder)
        finder = MixFinder(list.spotify)
        player.deck = { [weak self] by in
            guard let self, self.on else { return false }
            if by > 0 { self.skip() } else { self.back() }
            return true
        }
        list.dj = { [weak self] in
            guard let self, self.mode == .set || self.mode == .mix else { return nil }
            return self.next.filter { $0.card.known }.map { Spotify.Song(title: $0.card.title, artist: $0.card.artist, uri: $0.card.uri, picture: self.book.cover($0.card)) }
        }
        list.djTakes = { [weak self] uri in
            guard let self, let p = self.next.first(where: { $0.card.uri == uri }) else { return false }
            self.playNow(p.card)
            return true
        }
        remember()
        settings.watchers.append { [weak self] in self?.settingsChanged() }
    }

    private var c: Choices { settings.choices }
    private var full: Bool { c.djSeconds <= 0 }
    private var moodNow: Vibe? { Vibe(rawValue: c.djMood) }

    // ---- starting and stopping ----

    func start(set name: String) {
        if book.cards(name).isEmpty { say("This set is empty. Copy songs in Spotify, then press Paste songs."); return }
        begin(.set, name)
        plan()
        let mine = run
        Task { @MainActor in if await self.ready(mine) { await self.change(nil) } }
    }

    func startMix() {
        if !list.spotify.connected { say("The random mix searches Spotify, so connect Spotify first: choose Songs, then Connect. My queue and My sets work without it."); return }
        begin(.mix, nil)
        let mine = run
        Task { @MainActor in if await self.ready(mine) { await self.change(nil) } }
    }

    /// The song that plays goes on where it is, and the queue behind it stays as the person made it.
    func startQueue() {
        begin(.queue, nil)
        let mine = run
        Task { @MainActor in
            guard await self.ready(mine) else { return }
            if self.player.spotifyState()?.playing != true {
                self.say("Pressing Play in Spotify\u{2026}")
                self.player.tellSpotify("play")
                guard await self.until(10, mine, { self.player.spotifyState()?.playing == true }) else {
                    if mine == self.run { self.leave("Nothing is playing in Spotify yet. Put on a playlist there, then press Start again.") }
                    return
                }
            }
            self.note = nil
            await self.settle(nil, mine, stay: true)
        }
    }

    private func begin(_ m: Mode, _ name: String?) {
        leave()
        (mode, party, note, poor, strange) = (m, name, nil, 0, 0)
        played = []; dead = []; next = []; kind = .auto; notBefore = 0
        changing = true
        remember()
        player.makeWay()
        let t = Timer(timeInterval: 0.12, repeats: true) { [weak self] _ in self?.tick() }
        RunLoop.main.add(t, forMode: .common)
        timer = t
        tell()
    }

    /// Spotify is open, and the person lets Afterglow control it.
    @MainActor private func ready(_ mine: Int) async -> Bool {
        if !player.spotifyRuns {
            say("Opening Spotify\u{2026}")
            guard let u = URL(string: "spotify:"), NSWorkspace.shared.open(u) else { leave("The Spotify app is not on this Mac. Install it from spotify.com and sign in, then try again."); return false }
            guard await until(25, mine, { self.player.spotifyRuns }) else { if mine == run { leave("Spotify did not open. Open it yourself, then press Start again.") }; return false }
            await wait(3)
        }
        if mine != run { return false }
        player.refreshNow()
        if !player.spotifyAllowed {
            say("Your Mac may ask whether Afterglow may control Spotify. Choose Allow.")
            guard await until(90, mine, { self.player.spotifyAllowed || self.player.refused == "Spotify" }), player.spotifyAllowed else {
                if mine == run { leave("Afterglow may not control Spotify yet. Open System Settings > Privacy & Security > Automation, switch on Spotify under Afterglow, then press Start again.") }
                return false
            }
        }
        if mine != run { return false }
        note = nil
        return true
    }

    /// The DJ steps aside and the music goes on.
    func leave(_ why: String? = nil) {
        run += 1
        if mode == .off { if let why { say(why) }; return }
        timer?.invalidate(); timer = nil
        (mode, changing, current, next, note, party) = (.off, false, nil, [], why, nil)
        scenes.forEach { $0(.cancel) }
        tell()
    }

    /// The DJ steps aside and Spotify is paused.
    func stop() { if on { leave(); player.tellSpotify("pause"); player.refreshNow() } }

    private func say(_ text: String?) { note = text; tell() }
    private func tell() { objectWillChange.send(); list.djChanged() }

    @MainActor private func wait(_ seconds: Double) async { try? await Task.sleep(nanoseconds: UInt64(max(0, seconds) * 1e9)) }
    /// False when it took too long or something else was asked for meanwhile.
    @MainActor private func until(_ seconds: Double, _ mine: Int, _ done: () -> Bool) async -> Bool {
        let end = Player.now() + seconds
        while true {
            if mine != run { return false }
            if done() { return true }
            if Player.now() > end { return false }
            await wait(0.08)
        }
    }

    // ---- what comes next ----

    private var songs: [Card] { book.cards(party).filter { !dead.contains(ObjectIdentifier($0)) } }

    /// `keep`: how many of the next songs stay as they are.
    private func plan(keep: Int = 0) {
        guard mode == .set else { return }
        let all = songs, there = Set(all.map { ObjectIdentifier($0) })
        let stay = next.enumerated().filter { ($0.offset < keep || $0.element.asked) && there.contains(ObjectIdentifier($0.element.card)) }.map { $0.element }
        next = Brain.plan(all, played: played, keep: stay, mood: moodNow, count: Self.ahead)
    }

    /// The person has rated or tagged something, or changed the set.
    func rethink() { book.save(); if mode == .set { plan() }; tell() }

    /// Another song instead of the first one.
    func changeNext() { if let first = next.first { drop(first) } }

    /// Not this one, this time.
    func drop(_ pick: Pick) {
        next.removeAll { $0.id == pick.id }
        if mode == .set {
            let rest = songs.filter { $0 !== pick.card }
            if !rest.isEmpty { next = Brain.plan(rest, played: played, keep: next, mood: moodNow, count: min(Self.ahead, max(1, rest.count - 1))) }
        } else { fill() }
        tell()
    }

    func playNext(_ card: Card) {
        guard mode == .set else { return }
        next.removeAll { $0.card === card }
        next.insert(Pick(card: card, why: "you chose it", asked: true), at: 0)
        plan()
        tell()
    }

    func playNow(_ card: Card) {
        guard mode == .set || mode == .mix, !changing else { return }
        next.removeAll { $0.card === card }
        Task { @MainActor in await self.change(Pick(card: card, why: "you chose it", asked: true)) }
    }

    // The random mix

    private func fits(_ f: Pick) -> Bool {
        if f.asked { return true }
        let mashup = f.why.hasSuffix(" mashup"), language = mashup ? String(f.why.dropLast(7)) : f.why
        return MixFinder.chosen(c).contains { $0.name == language } && (c.djMix == .both || (c.djMix == .mashups) == mashup)
    }

    /// Keeps enough songs ready.
    private func fill() { if mode == .mix, next.count < 6, Player.now() > notBefore { Task { @MainActor in _ = await self.gather() } } }

    /// Returns what went wrong, or nil.
    @MainActor private func gather() async -> String? {
        let mine = run
        if gathering { _ = await until(20, mine) { !self.gathering }; return nil }
        gathering = true
        defer { gathering = false }
        let asked = choices, (found, problem) = await finder.gather(next.isEmpty ? 24 : 12, c)
        if mode != .mix || asked != choices { return nil }
        for f in found {
            guard let uri = f.song.uri, let link = uri.components(separatedBy: ":").last, uri.hasPrefix("spotify:track:"), DjBook.isLink(link) else { continue }
            let card = book.of(link) ?? Card(link: link, title: f.song.title, artist: f.song.artist)
            if card.rating == 1 || next.contains(where: { $0.card === card }) { continue }
            book.hold(card, f.song.picture)
            next.append(Pick(card: card, why: f.why))
        }
        // Tried again later, but not at once.
        if problem != nil { notBefore = Player.now() + 60 }
        tell()
        return problem
    }

    private func remember() { (length, languages, mix, mood) = (c.djSeconds, c.djLanguages, c.djMix, c.djMood) }

    private func settingsChanged() {
        if length == c.djSeconds, languages == c.djLanguages, mix == c.djMix, mood == c.djMood { return }
        let newLength = length != c.djSeconds, newMix = languages != c.djLanguages || mix != c.djMix, newMood = mood != c.djMood
        remember()
        if newLength, let now = current, !changing { if full { ends = whole } else { setEnd(now.card) } }
        if newMood { plan() }
        if newMix {
            finder.newChoice()
            choices += 1
            if mode == .mix {
                next.removeAll { !fits($0) }
                let mine = choices
                // Once the person is done choosing
                DispatchQueue.main.asyncAfter(deadline: .now() + 1.2) { [weak self] in
                    guard let self, mine == self.choices, self.mode == .mix else { return }
                    self.notBefore = 0
                    if !self.changing, let now = self.current, !self.fits(now) { Task { @MainActor in await self.change(nil) } } else { self.fill() }
                }
            }
        }
        // The settings are just being changed, so the view hears of it a moment later.
        DispatchQueue.main.async { [weak self] in self?.tell() }
    }

    // ---- the person's buttons ----

    func skip() {
        if !on || changing { return }
        // Cut short, so it was not the right song.
        if let now = current, (position - starts) / max(1, ends - starts) < 0.6 { now.card.skips += 1; book.save() }
        plan(keep: 1)
        Task { @MainActor in await self.change(nil) }
    }

    /// To the beginning of the key part, or to the song before when it has only just begun.
    func back() {
        guard on, !changing, current != nil else { return }
        if mode != .queue, played.count > 1, position < starts + 6 {
            played.removeLast()
            let before = played.removeLast()
            Task { @MainActor in await self.change(Pick(card: before, why: "once more", asked: true)) }
        } else { jump(starts) }
    }

    /// The key part of this song begins where it plays right now.
    func keyHere() {
        guard let now = current, !changing else { return }
        starts = max(0, position - 0.3)
        now.card.keyStart = starts; now.card.keyFrom = 3
        if !full { setEnd(now.card) }
        book.save()
        tell()
    }

    // ---- from song to song ----

    /// Nil takes the next one.
    @MainActor private func change(_ wanted: Pick?) async {
        run += 1
        let mine = run, first = current == nil
        var to = wanted, wrong = 0
        changing = true
        while true {
            if mode != .queue, to == nil {
                if next.isEmpty {
                    if mode == .set { plan() } else {
                        say("Looking for songs\u{2026}")
                        let problem = await gather()
                        if mine != run { return }
                        if next.isEmpty { leave(problem ?? "Spotify found no songs for this. Choose another language."); return }
                        note = nil
                    }
                }
                if next.isEmpty { leave("None of these songs would start. Open Spotify, play any song once, then start the DJ again."); return }
                to = next.removeFirst()
            }
            let card = to?.card
            kind = c.djHop == .auto ? HopKind.fitting(card, after: kind) : c.djHop
            let scene = Scene.begin(kind, title: card.flatMap { $0.known ? $0.title : nil }, artist: card?.artist ?? "", art: card.flatMap(book.cover), old: player.art)
            scenes.forEach { $0(scene) }
            tell()
            if !first, wrong == 0 { await wait(Self.lead) }
            if mine != run { return }
            let came: Bool
            if let card { came = await open(card, mine) } else { came = await forward(mine) }
            if mine != run { return }
            if came { await settle(to, mine); return }
            guard let card else { leave("Spotify has no next song. Put more songs in its queue, then start again."); return }
            dead.insert(ObjectIdentifier(card))
            wrong += 1
            if wrong >= 3 { leave("Spotify did not start the songs. Open Spotify, play any song once, then start the DJ again."); return }
            to = nil
            plan()
        }
    }

    @MainActor private func open(_ card: Card, _ mine: Int) async -> Bool {
        guard card.link != nil else { return false }
        let before = player.spotifyState()?.id
        for _ in 0..<2 {
            player.tellSpotify("play track \"\(card.uri)\"")
            var since = Player.now(), came = false
            // Spotify may play the same recording under another number, so after a moment any new song counts.
            _ = await until(180, mine, {
                let s = self.player.spotifyState()
                // An advertisement comes first, so the song has not failed yet.
                if let s, s.id.hasPrefix("spotify:ad:") { since = Player.now(); return false }
                if let s, s.playing { came = s.id == card.uri || s.id != before && Player.now() - since > 1 }
                return came || Player.now() - since > 6
            })
            if came { return mine == run }
            if mine != run { return false }
        }
        return false
    }

    @MainActor private func forward(_ mine: Int) async -> Bool {
        let before = player.spotifyState()?.id
        player.tellSpotify("next track")
        guard await until(6, mine, { self.player.spotifyState().map { $0.id != before } ?? false }) else { return false }
        if await until(1.2, mine, { self.player.spotifyState()?.playing == true }) { return true }
        if mine != run { return false }
        player.tellSpotify("play")
        return await until(2, mine) { self.player.spotifyState()?.playing == true }
    }

    /// The song plays. Now to its key part. `stay`: it was there before the DJ, so it is not moved.
    @MainActor private func settle(_ pick: Pick?, _ mine: Int, stay: Bool = false) async {
        changing = true
        // An advertisement is no song. The one after it is.
        _ = await until(180, mine) { self.player.spotifyState()?.id.hasPrefix("spotify:ad:") != true }
        // The length can come a moment after the name.
        _ = await until(0.6, mine) { (self.player.spotifyState()?.duration ?? 0) > 0 }
        if mine != run { return }
        guard let s = player.spotifyState() else { leave("Spotify has been closed, so the DJ has stopped."); return }
        let link = s.id.hasPrefix("spotify:track:") ? s.id.components(separatedBy: ":").last.flatMap { DjBook.isLink($0) ? $0 : nil } : nil
        let card = pick?.card ?? book.meet(link: link, title: s.track.title, artist: s.track.artist)
        book.keep(card)
        book.learn(card, title: s.track.title, artist: s.track.artist, duration: s.duration)
        playing = s.id
        // The person has said that this one is not for them.
        if mode == .queue, !stay, card.rating == 1, poor < 5 { poor += 1; current = nil; await change(nil); return }
        poor = 0
        if !stay, !player.flow.pinned { player.choose() }
        player.refreshNow()
        worded = false
        if !full, card.keyFrom < 2 {
            _ = await until(2.2, mine) { self.player.lyrics != .searching }
            if mine != run { return }
        }
        words(card)
        starts = full ? 0 : max(0, card.keyStart)
        if full { ends = whole } else { setEnd(card) }
        jumps = 0; jumpAt = 0
        // Past its key part already: a part of the usual length from here on.
        if stay, !full, position > ends - 8 { starts = position; setEnd(card) }
        if !stay, !full, starts > 1 { jump(starts) }
        card.last = Date()
        played.append(card)
        if played.count > 400 { played.removeFirst(200) }
        current = pick ?? Pick(card: card, why: card.rating > 0 ? "you gave it \(card.rating) stars" : "from your queue")
        (changing, at, strange, note) = (false, position, 0, nil)
        paint()
        book.save()
        let scene = Scene.land(title: card.title, artist: card.artist, art: player.art ?? book.cover(card))
        scenes.forEach { $0(scene) }
        // A song may turn out to be by the same artist as the one that was to follow.
        if let n = next.first, !n.asked, n.card.known, n.card.sameArtist(card) { plan() } else { plan(keep: next.count) }
        fill()
        tell()
    }

    private func jump(_ to: Double) { jumpAt = Player.now(); player.jump(to) }

    private var whole: Double { player.clock.duration > 0 ? player.clock.duration - 1.2 : .infinity }
    private var lines: [LyricLine] { player.lyrics == .found ? player.timeline?.lines ?? [] : [] }
    private func setEnd(_ card: Card) { ends = KeyPart.end(lines, starts, Double(c.djSeconds), player.clock.duration) }

    /// The key part from the lyrics if they are there. A guess is replaced as soon as they are.
    private func words(_ card: Card) {
        worded = player.lyrics == .found
        if card.keyFrom >= 2 { return }
        let (start, from) = KeyPart.find(lines, card.duration)
        if from > card.keyFrom { card.keyStart = start; card.keyFrom = from }
    }

    // ---- while a song plays ----

    private func tick() {
        guard on, !changing, let now = current else { return }
        if !player.fromSpotify {
            if strange == 0 { strange = Player.now() } else if Player.now() - strange > 4 { leave(player.spotifyRuns ? "Another player has started, so the DJ has stopped." : "Spotify has been closed, so the DJ has stopped.") }
            return
        }
        strange = 0
        // Without Premium an advertisement can come between two songs. It plays, and then the song does.
        if player.songId?.hasPrefix("spotify:ad:") == true { return }
        if let id = player.songId, id != playing { foreign(now.card); return }
        paint()
        if !player.clock.playing { jumpAt = 0; return }
        // Right after a jump Spotify can still say where it was before.
        if jumpAt > 0, Player.now() - jumpAt > 1.2 {
            let past = Player.now() - jumpAt
            jumpAt = 0
            if let s = player.spotifyState(), abs(s.position - (starts + past)) > 3 {
                if jumps < 2 { jumps += 1; jump(starts) } else {
                    starts = 0; ends = whole
                    say("Spotify did not let the DJ jump in this song, so it plays in full.")
                }
            }
        }
        // Lyrics that came late still say where to stop, and where to begin next time.
        if !worded, player.lyrics == .found { words(now.card); if !full { setEnd(now.card) }; book.save(); tell() }
        if full, ends != whole { ends = whole }
        at = position
        if jumpAt == 0, at >= ends - Self.lead { finish(now.card) }
    }

    private func finish(_ card: Card) {
        card.plays += 1
        book.save()
        plan(keep: 1)
        Task { @MainActor in await self.change(nil) }
    }

    /// A song that the DJ has not asked for.
    private func foreign(_ card: Card) {
        let ran = card.duration > 0 && at > card.duration - 6
        if mode == .queue {
            if !ran, (at - starts) / max(1, ends - starts) < 0.6 { card.skips += 1 } else { card.plays += 1 }
            run += 1
            changing = true
            let mine = run
            Task { @MainActor in await self.settle(nil, mine) }
        }
        // Spotify went on by itself at the very end.
        else if ran { finish(card) }
        else { leave("You chose a song in Spotify, so the DJ stepped aside. Press Start to go on. To skip a song, use Skip here or Control-Option-N.") }
    }

    /// Keeps the cover of the song.
    private func paint() {
        guard let now = current, let art = player.art, art !== painted, player.songId == playing else { return }
        painted = art
        book.paint(now.card, art)
        tell()
    }
}
