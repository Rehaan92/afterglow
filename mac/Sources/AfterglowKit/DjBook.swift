import AppKit
import CryptoKit

/// What a song is good for. A song can have several, so they are kept as a sum.
enum Vibe: Int, CaseIterable {
    case chill = 1, party = 2, hype = 4, sad = 8, lateNight = 16
    var name: String { switch self { case .chill: return "Chill"; case .party: return "Party"; case .hype: return "Hype"; case .sad: return "Sad"; case .lateNight: return "Late Night" } }
}

/// Small letters without accents, to compare names.
func plainText(_ s: String) -> String { s.folding(options: [.diacriticInsensitive, .caseInsensitive, .widthInsensitive], locale: nil).trimmingCharacters(in: .whitespacesAndNewlines) }

/// What the DJ knows about a song on Spotify. Everything but the link is learned while the song plays.
final class Card: Codable, Identifiable {
    /// The 22 letters and digits in its link. Nil for a song that only exists on this Mac.
    var link: String?
    var title = "", artist = "", duration = 0.0
    var keyStart = 0.0
    /// Where the beginning of the key part comes from: 0 nowhere, 1 a guess, 2 the lyrics, 3 the person.
    var keyFrom = 0
    /// 1 to 5 stars; 0 is not rated.
    var rating = 0
    var vibes = 0
    /// 1 to 5; 0 is not set.
    var energy = 0
    var plays = 0, skips = 0
    var last: Date?

    init(link: String?, title: String = "", artist: String = "") { self.link = link; self.title = title; self.artist = artist }

    var known: Bool { !title.isEmpty }
    var key: String { "\(artist)|\(title)".lowercased() }
    /// The person has said something about it.
    var told: Bool { rating > 0 || vibes != 0 || energy > 0 }
    var uri: String { "spotify:track:" + (link ?? "") }
    var file: String { link ?? "q" + SHA256.hash(data: Data(key.utf8)).map { String(format: "%02x", $0) }.joined().prefix(20) }

    private var names: Set<String> {
        let one = plainText(artist).replacingOccurrences(of: #"\s*(,|;|&|\bfeat\.?|\bft\.?|\bx\b)\s*"#, with: "\n", options: .regularExpression)
        return Set(one.components(separatedBy: "\n").filter { !$0.isEmpty })
    }
    func sameArtist(_ other: Card) -> Bool { !names.isDisjoint(with: other.names) }

    fileprivate func clamp() {
        rating = min(5, max(0, rating)); energy = min(5, max(0, energy)); plays = max(0, plays); skips = max(0, skips); vibes &= 31
        if !duration.isFinite || duration < 0 { duration = 0 }
        if !(0...3).contains(keyFrom) || !keyStart.isFinite || keyStart < 0 { keyStart = 0; keyFrom = 0 }
    }
}

struct SongSet: Codable, Equatable, Identifiable {
    /// Also what tells sets apart.
    var name: String
    /// The links of its songs, each once.
    var songs: [String]
    var id: String { name }
}

/// The songs and sets of the Spotify DJ. They are kept on this Mac and go nowhere else. Used from the main thread.
final class DjBook {
    private struct Kept: Codable { var songs: [Card], sets: [SongSet] }
    private static let most = 3000
    private let folder: URL?
    private let writing = DispatchQueue(label: "Afterglow.dj")
    private var covers: [String: CGImage] = [:], missing = Set<String>()
    private(set) var songs: [Card] = []
    private(set) var sets: [SongSet] = []

    /// Without a folder nothing is kept.
    init(folder: URL?) {
        self.folder = folder
        guard let list, let data = try? Data(contentsOf: list) else { return }
        guard let kept = try? JSONDecoder().decode(Kept.self, from: data) else {
            // A file that can't be read is put aside instead of being written over.
            let aside = list.appendingPathExtension("unreadable")
            try? FileManager.default.removeItem(at: aside)
            try? FileManager.default.copyItem(at: list, to: aside)
            return
        }
        for c in kept.songs {
            c.clamp()
            if let l = c.link { if Self.isLink(l), of(l) == nil { songs.append(c) } } else if c.known, named(c.key) == nil { songs.append(c) }
        }
        for s in kept.sets where !s.name.isEmpty && !sets.contains(where: { $0.name == s.name }) {
            var had = Set<String>()
            sets.append(SongSet(name: s.name, songs: s.songs.filter { of($0) != nil && had.insert($0).inserted }))
        }
    }

    private var list: URL? { folder?.appendingPathComponent("spotify-sets.json") }
    private static func clean(_ name: String) -> String { String(name.trimmingCharacters(in: .whitespacesAndNewlines).prefix(40)).trimmingCharacters(in: .whitespaces) }
    static func isLink(_ s: String) -> Bool { s.count == 22 && s.allSatisfy { $0.isASCII && ($0.isLetter || $0.isNumber) } }

    // Links

    private static let links = try! NSRegularExpression(pattern: #"(?:open\.spotify\.com/(?:intl-[A-Za-z-]+/)?|spotify:)(track|playlist|album|artist)[/:]([A-Za-z0-9]{22})(?![A-Za-z0-9])"#, options: .caseInsensitive)

    /// Finds the song links in any text, such as what Spotify copies. `lists` are links to a playlist or an album, which don't say which songs are in it.
    static func read(_ text: String) -> (songs: [String], repeated: Int, lists: Int) {
        let t = text as NSString
        var songs: [String] = [], had = Set<String>(), repeated = 0, lists = 0
        for m in links.matches(in: text, range: NSRange(location: 0, length: t.length)) {
            let link = t.substring(with: m.range(at: 2))
            if t.substring(with: m.range(at: 1)).lowercased() != "track" { lists += 1 } else if had.insert(link).inserted { songs.append(link) } else { repeated += 1 }
        }
        return (songs, repeated, lists)
    }

    // Songs and sets

    func of(_ link: String) -> Card? { songs.first { $0.link == link } }
    private func named(_ key: String) -> Card? { songs.first { $0.link != nil && $0.known && $0.key == key } ?? songs.first { $0.known && $0.key == key } }
    func set(_ name: String?) -> SongSet? { name.flatMap { n in sets.first { $0.name.caseInsensitiveCompare(n) == .orderedSame } } }
    func cards(_ name: String?) -> [Card] { set(name)?.songs.compactMap(of) ?? [] }

    /// Makes the set if it isn't there yet, and returns its name.
    @discardableResult func make(_ name: String) -> String {
        let n = Self.clean(name).isEmpty ? "My set" : Self.clean(name)
        if let there = set(n) { return there.name }
        sets.append(SongSet(name: n, songs: []))
        save()
        return n
    }

    /// Returns how many songs are new in the set.
    @discardableResult func add(_ links: [String], to name: String) -> Int {
        guard let i = sets.firstIndex(where: { $0.name == name }) else { return 0 }
        let new = links.filter { Self.isLink($0) && !sets[i].songs.contains($0) }
        for l in new where of(l) == nil { songs.append(Card(link: l)) }
        sets[i].songs += new
        if !new.isEmpty { save() }
        return new.count
    }

    func remove(_ card: Card, from name: String) { if let i = sets.firstIndex(where: { $0.name == name }) { sets[i].songs.removeAll { $0 == card.link }; save() } }
    func delete(_ name: String) { sets.removeAll { $0.name == name }; save() }
    func rename(_ name: String, _ to: String) -> Bool {
        let n = Self.clean(to)
        guard !n.isEmpty, let i = sets.firstIndex(where: { $0.name == name }), set(n) == nil || set(n)?.name == name else { return false }
        sets[i].name = n
        save()
        return true
    }

    /// The card for what plays: one that is there already, or a new one.
    func meet(link: String?, title: String, artist: String) -> Card {
        let key = "\(artist)|\(title)".lowercased()
        if let there = link.flatMap(of) ?? named(key) { return there }
        let made = Card(link: link, title: title, artist: artist)
        keep(made)
        return made
    }

    /// A song that the random mix has found is only kept once it plays.
    func keep(_ card: Card) {
        if songs.contains(where: { $0 === card }) { return }
        songs.append(card)
        // Only songs that nobody has said anything about, and that are in no set, are ever forgotten.
        if songs.count > Self.most {
            let used = Set(sets.flatMap(\.songs))
            let old = songs.filter { c in !c.told && c !== card && !(c.link.map(used.contains) ?? false) }.sorted { ($0.last ?? .distantPast) < ($1.last ?? .distantPast) }.prefix(songs.count - Self.most)
            for c in old { songs.removeAll { $0 === c }; covers[c.file] = nil; if let f = coverFile(c) { writing.async { try? FileManager.default.removeItem(at: f) } } }
        }
        save()
    }

    /// The song plays, so now its name and length are known.
    func learn(_ card: Card, title: String, artist: String, duration: Double) {
        let named = card.title != title || card.artist != artist
        // Another recording than last time has its key part somewhere else.
        if card.known, card.duration > 0, duration > 0, abs(card.duration - duration) > 3 { card.keyFrom = 0; card.keyStart = 0 }
        if !named, abs(card.duration - duration) < 0.5 { return }
        card.title = title; card.artist = artist
        if duration > 0 { card.duration = duration }
        save()
    }

    // Covers

    private func coverFile(_ c: Card) -> URL? { folder?.appendingPathComponent("covers/\(c.file).jpg") }

    func cover(_ card: Card) -> CGImage? {
        let name = card.file
        if let there = covers[name] { return there }
        if missing.contains(name) { return nil }
        if let f = coverFile(card), let d = try? Data(contentsOf: f), let image = NSBitmapImageRep(data: d)?.cgImage { covers[name] = image; return image }
        missing.insert(name)
        return nil
    }

    /// A picture that is only needed while the app runs.
    func hold(_ card: Card, _ image: CGImage?) {
        guard let image, covers[card.file] == nil else { return }
        if covers.count > 150 { covers = [:] }
        covers[card.file] = image; missing.remove(card.file)
    }

    func paint(_ card: Card, _ art: CGImage) {
        let n = 320
        guard let c = CGContext(data: nil, width: n, height: n, bitsPerComponent: 8, bytesPerRow: 0, space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue) else { return }
        c.interpolationQuality = .high
        c.draw(art, in: CGRect(x: 0, y: 0, width: n, height: n))
        guard let small = c.makeImage() else { return }
        covers[card.file] = small; missing.remove(card.file)
        guard let f = coverFile(card) else { return }
        writing.async {
            guard let d = NSBitmapImageRep(cgImage: small).representation(using: .jpeg, properties: [.compressionFactor: 0.88]) else { return }
            try? FileManager.default.createDirectory(at: f.deletingLastPathComponent(), withIntermediateDirectories: true)
            try? d.write(to: f, options: .atomic)
        }
    }

    /// One after the other, so that an older list never replaces a newer one.
    func save() {
        guard let folder, let list, let d = try? JSONEncoder().encode(Kept(songs: songs, sets: sets)) else { return }
        writing.async {
            try? FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
            try? d.write(to: list, options: .atomic)
        }
    }
    /// Before the app quits.
    func finish() { save(); writing.sync {} }
}

/// Finds the part of a song that people wait for. It only reads the times and the lines of the lyrics: a chorus is what comes back. The
/// sound itself is never looked at.
enum KeyPart {
    private static let window = 28.0, usual = 0.3, breath = 1.2

    private static func plain(_ l: LyricLine) -> String { plainText(l.words.map(\.text).joined()).filter { $0.isLetter || $0.isNumber } }

    /// Where it begins, and whether the lyrics told that (2) or it is a guess (1).
    static func find(_ lines: [LyricLine], _ duration: Double) -> (start: Double, from: Int) {
        let latest = duration > 0 ? max(0, duration - window - 4) : 0, guess = min(usual * duration, latest)
        if lines.count < 6 { return (guess, 1) }
        let words = lines.map(plain)
        var often: [String: Int] = [:]
        for w in words where w.count > 3 { often[w, default: 0] += 1 }
        let worth: [Double] = words.map { w in let n = often[w] ?? 0; return n < 2 ? 0.1 : n == 2 ? 0.85 : 1 }
        func score(_ from: Int) -> Double {
            var sum = 0.0, i = from
            let end = lines[from].start + window
            while i < lines.count, lines[i].start < end { sum += worth[i] * min(6, min(end, lines[i].end) - lines[i].start); i += 1 }
            return sum / window
        }
        let able = lines.indices.filter { duration <= 0 || lines[$0].start - breath <= latest }.map { (line: $0, score: score($0)) }
        guard let best = able.map { $0.score }.max(), let last = able.last else { return (guess, 1) }
        // Nothing comes back: the first line after the usual place, so that at least no word is cut in two.
        let at: Int
        if best < 0.4 { at = able.first { lines[$0.line].start >= guess }?.line ?? last.line } else { at = able.first { $0.score >= best * 0.93 && worth[$0.line] > 0.5 }?.line ?? last.line }
        let sung = at > 0 ? lines[at - 1].words.last?.end ?? lines[at - 1].end : 0
        let gap = at > 0 ? min(breath, max(0.25, lines[at].start - sung)) : breath
        return (max(0, lines[at].start - gap), 2)
    }

    /// Where to stop: after about this long, between two lines.
    static func end(_ lines: [LyricLine], _ start: Double, _ length: Double, _ duration: Double) -> Double {
        let want = start + length, last = duration > 0 ? duration - 1.2 : Double.infinity
        var end = want
        for i in lines.indices.dropLast() {
            let sung = lines[i].words.last?.end ?? lines[i].end, next = lines[i + 1].start
            if next < want - 2 { continue }
            if next <= want + 10 { end = max(want - 2, next - min(0.3, max(0, next - sung))) }
            break
        }
        return max(start + 1, min(end, last))
    }
}

/// A song that the DJ has chosen, and why, in a few words for the person.
struct Pick: Identifiable {
    let id = UUID()
    let card: Card, why: String
    /// The person wants it at this place.
    var asked = false
}

/// Chooses the next song from what the person has said and done. Plain sums on this Mac; nothing is sent anywhere.
enum Brain {
    /// Lower is stricter, higher is more surprising.
    private static let surprise = 0.55

    /// What suits the time of day.
    static func time(_ now: Date) -> (name: String, fits: Int, energy: Double) {
        switch Calendar.current.component(.hour, from: now) {
        case 5..<11: return ("fits the morning", Vibe.chill.rawValue, 2.5)
        case 11..<17: return ("fits the afternoon", Vibe.hype.rawValue | Vibe.chill.rawValue, 3)
        case 17..<22: return ("fits the evening", Vibe.party.rawValue | Vibe.hype.rawValue, 4)
        default: return ("fits the night", Vibe.lateNight.rawValue | Vibe.chill.rawValue, 2)
        }
    }

    private static func energy(_ v: Vibe) -> Double { switch v { case .party: return 4; case .hype: return 4.7; case .chill, .sad: return 2; case .lateNight: return 2.2 } }

    /// With too little to go on, every song gets the same chance.
    static func knows(_ songs: [Card]) -> Bool { songs.filter { $0.told || $0.skips > 0 || $0.plays > 1 }.count >= min(4, max(2, songs.count / 3)) }

    /// Without a mood it goes by the time of day.
    static func rate(_ s: Card, after before: Card?, _ mood: Vibe?, _ now: Date) -> (score: Double, why: String) {
        let t = time(now), fits = mood?.rawValue ?? t.fits, wanted = mood.map(energy) ?? t.energy
        var sum = 0.0, best = (weight: 0.0, text: "for a change")
        func say(_ weight: Double, _ text: String) { sum += weight; if weight > best.weight { best = (weight, text) } }
        if s.rating > 0 { say(Double(s.rating - 3) * 0.95, "you gave it \(s.rating) stars") }
        if s.vibes != 0 { say(s.vibes & fits != 0 ? (mood == nil ? 1.2 : 2.6) : mood == nil ? -0.3 : -1.6, mood?.name ?? t.name) }
        if s.energy > 0 {
            say(0.8 - 0.55 * abs(Double(s.energy) - wanted), "energy \(s.energy)")
            // From one song to the next no big jumps
            if let before, before.energy > 0 { sum -= 0.35 * Double(max(0, abs(s.energy - before.energy) - 1)) }
        }
        if s.skips > 0 { sum -= 2.4 * Double(s.skips) / Double(s.skips + s.plays + 1) }
        if let last = s.last {
            let hours = max(0, now.timeIntervalSince(last) / 3600)
            sum -= 2.2 * exp(-hours / 10)
            if hours > 72 { say(0.4, "not heard for a while") }
        } else if s.plays == 0 { say(0.3, "new to the DJ") }
        return (sum, best.text)
    }

    /// The next songs, one after the other. `played` is of this evening, the newest last; `keep` is chosen already, and the rest comes after it.
    static func plan(_ songs: [Card], played: [Card], keep: [Pick], mood: Vibe?, count: Int, now: Date = Date()) -> [Pick] {
        var made = keep
        let sure = knows(songs)
        // Every song once before one comes again
        var round = had(songs, played)
        keep.forEach { round.insert(ObjectIdentifier($0.card)) }
        while made.count < min(count, max(1, songs.count - 1)) {
            let before = made.last?.card ?? played.last
            var free = songs.filter { !round.contains(ObjectIdentifier($0)) && $0.rating != 1 }
            if free.isEmpty { free = songs.filter { !round.contains(ObjectIdentifier($0)) } }
            if free.isEmpty {
                // A new round, but not with the songs that have only just been
                round = latest(played + made.map(\.card), min(songs.count / 2, 12))
                free = songs.filter { !round.contains(ObjectIdentifier($0)) }
                if free.isEmpty { break }
            }
            if let before { let others = free.filter { !$0.sameArtist(before) }; if !others.isEmpty { free = others } }
            let rated = free.map { (card: $0, of: rate($0, after: before, mood, now)) }, top = rated.map { $0.of.score }.max() ?? 0
            let weights = rated.map { sure || $0.card.told ? exp(($0.of.score - top) / surprise) : 1 }
            var at = Double.random(in: 0..<1) * weights.reduce(0, +), n = 0
            while n < rated.count - 1 { at -= weights[n]; if at <= 0 { break }; n += 1 }
            made.append(Pick(card: rated[n].card, why: sure || rated[n].card.rating > 3 ? rated[n].of.why : "smart shuffle"))
            round.insert(ObjectIdentifier(rated[n].card))
        }
        return made
    }

    private static func latest(_ played: [Card], _ most: Int) -> Set<ObjectIdentifier> {
        var out = Set<ObjectIdentifier>()
        for p in played.reversed() where out.count < most { out.insert(ObjectIdentifier(p)) }
        return out
    }

    /// The songs that have had their turn since every song was played last.
    private static func had(_ songs: [Card], _ played: [Card]) -> Set<ObjectIdentifier> {
        let mine = Set(songs.map { ObjectIdentifier($0) }), needed = Set(songs.filter { $0.rating != 1 }.map { ObjectIdentifier($0) })
        var out = Set<ObjectIdentifier>()
        for p in played where mine.contains(ObjectIdentifier(p)) {
            out.insert(ObjectIdentifier(p))
            // Songs with one star don't hold up a new round.
            if needed.isSubset(of: out) { out = latest(played.filter { mine.contains(ObjectIdentifier($0)) }, min(songs.count / 2, 12)) }
        }
        return out
    }
}
