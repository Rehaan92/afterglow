import CryptoKit
import Foundation

public struct Track: Equatable {
    public var title: String, artist: String, album: String
    public init(title: String, artist: String, album: String) { self.title = title; self.artist = artist; self.album = album }
    /// Stable key for per-song settings; players disagree on album names, so it is left out.
    public var key: String { "\(artist)|\(title)".lowercased() }
}

/// Finds time-synced lyrics on LRCLIB (free, no account) and keeps them on this Mac.
public final class LyricsFinder {
    public struct Entry {
        public var title: String?, artist: String?, duration: Double?, synced: String?
        public init(title: String?, artist: String?, duration: Double?, synced: String?) { self.title = title; self.artist = artist; self.duration = duration; self.synced = synced }
    }
    private let folder: URL
    private let send: (URL) async throws -> (Data, Int)
    /// Seconds to wait for other versions when an exact match is there already.
    var patience = 3.0
    /// The service sometimes lets a question hang. After this many seconds it is asked once more, and the first answer counts.
    var hanging = 2.5
    /// Seconds that the exact match and the other versions wait for each other before one of them is shown alone.
    var glance = 0.7

    /// What was found since the app started, newest last, so that a song that comes next or again has its words at once.
    private var there: [(song: Track, duration: Double, lrc: String)] = []
    private let lock = NSLock()

    /// Words that are here already. The music app may write the artist or the album differently than Spotify's list did.
    func ready(_ t: Track, duration: Double) -> String? {
        let title = Self.simple(t.title), by = Self.names(t.artist)
        if title.isEmpty || duration <= 0 { return nil }
        lock.lock(); defer { lock.unlock() }
        return there.last { one in
            let names = Self.names(one.song.artist)
            return abs(one.duration - duration) < 1.5 && Self.simple(one.song.title) == title && (by.isEmpty && names.isEmpty || !by.isDisjoint(with: names))
        }?.lrc
    }
    private func keep(_ t: Track, _ duration: Double, _ lrc: String) {
        if lrc.isEmpty || duration <= 0 { return }
        lock.lock(); defer { lock.unlock() }
        there.removeAll { $0.song.key == t.key && abs($0.duration - duration) < 1.5 }
        there.append((t, duration, lrc))
        if there.count > 40 { there.removeFirst() }
    }
    private static func names(_ artist: String) -> Set<String> { Set((artist.components(separatedBy: CharacterSet(charactersIn: ",;&")) + [cleanArtist(artist)]).map(simple).filter { !$0.isEmpty }) }

    public convenience init(folder: URL) {
        let c = URLSessionConfiguration.ephemeral
        c.timeoutIntervalForRequest = 12
        c.httpAdditionalHeaders = ["User-Agent": "Afterglow-Mac/2.4"]
        let session = URLSession(configuration: c)
        self.init(folder: folder) { url in
            let (data, response) = try await session.data(from: url)
            return (data, (response as? HTTPURLResponse)?.statusCode ?? 0)
        }
    }

    /// The checks bring a pretend service.
    init(folder: URL, send: @escaping (URL) async throws -> (Data, Int)) { self.folder = folder; self.send = send }

    /// Compared with the other versions of the song, or not yet
    private func files(_ t: Track, _ duration: Double) -> (file: URL, first: URL) {
        let id = "\(t.key)|\(t.album.lowercased())|\(Int(duration.rounded()))"
        let name = SHA256.hash(data: Data(id.utf8)).map { String(format: "%02x", $0) }.joined().prefix(32)
        return (folder.appendingPathComponent("\(name).own.lrc"), folder.appendingPathComponent("\(name).lrc"))
    }

    /// Lyrics that are on this Mac already, or nil when they have to be looked up. Empty when the song has none.
    func saved(_ t: Track, duration: Double) -> String? { ready(t, duration: duration) ?? Self.kept(files(t, duration).file) }

    /// Nil when there are no timed lyrics. Throws when the service can't be reached, so the caller can try again.
    /// - early: gets words that are very likely right while the service is still busy with the other versions.
    public func find(_ t: Track, duration: Double, early: (@MainActor (String) -> Void)? = nil) async throws -> String? {
        let (file, first) = files(t, duration)
        if let text = saved(t, duration: duration) { keep(t, duration, text); return text.isEmpty ? nil : text }
        let hit = Self.kept(first)
        // Lyrics saved by an older version may be a spelled-out or translated version, so those are looked up once more.
        if let hit, hit.isEmpty || !SongLanguage.isLatin(SongLanguage.of(hit)) { return hit.isEmpty ? nil : hit }
        do {
            var (lrc, sure) = try await fetch(t, duration, early)
            lrc = lrc ?? hit
            if sure, let lrc { keep(t, duration, lrc) }
            try? FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
            try? (lrc ?? "").write(to: sure ? file : first, atomically: true, encoding: .utf8)
            if sure, hit != nil { try? FileManager.default.removeItem(at: first) }
            return lrc
        } catch {
            if let hit { return hit }
            throw error
        }
    }

    /// "No lyrics" (an empty file) is only remembered for a few days: people add new ones all the time.
    private static func kept(_ file: URL) -> String? {
        guard let text = try? String(contentsOf: file, encoding: .utf8) else { return nil }
        let age = (try? file.resourceValues(forKeys: [.contentModificationDateKey]))?.contentModificationDate?.timeIntervalSinceNow ?? 0
        return text.isEmpty && -age >= 3 * 86400 ? nil : text
    }

    /// The lyrics, and whether the other versions could be compared.
    private func fetch(_ t: Track, _ duration: Double, _ early: (@MainActor (String) -> Void)?) async throws -> (lrc: String?, sure: Bool) {
        let title = Self.cleanTitle(t.title), artist = Self.cleanArtist(t.artist)
        var versions: [SongLanguage.Version] = [], sure = true

        // Both at once: the exact match on title, artist, album and duration, and all versions with this title.
        let search = Task { try await self.search(["track_name": title, "artist_name": artist]) }
        let match = Task { try await self.exact(t, duration) }
        // When the other versions are there first, they do not wait long for the exact one.
        let enough = Task { [glance] in
            let found = try await search.value
            if Self.fitting(found, title, t.artist, duration).isEmpty { return }
            try await Task.sleep(nanoseconds: UInt64(glance * 1e9))
            match.cancel()
        }
        do {
            if let lrc = try await match.value { versions.append(.init(lrc: lrc, away: 0, exact: true)) }
        } catch {
            guard !Task.isCancelled, let found = try? await search.value, !Self.fitting(found, title, t.artist, duration).isEmpty else { search.cancel(); enough.cancel(); throw error }
            sure = false
        }
        enough.cancel()
        if versions.isEmpty { versions = Self.fitting(try await search.value, title, t.artist, duration) }
        else {
            let exact = versions[0].lrc
            let show = Task { [glance] in
                try await Task.sleep(nanoseconds: UInt64(glance * 1e9))
                if let early, SongLanguage.of(exact) != SongLanguage.spelled { await early(exact) }
            }
            let bell = Task { [patience] in try await Task.sleep(nanoseconds: UInt64(patience * 1e9)); search.cancel() }
            do { versions += Self.fitting(try await search.value, title, t.artist, duration) } catch { sure = false }
            bell.cancel()
            show.cancel()
        }

        // Only spelled in Latin letters? A search gives twenty answers at most, so look closer for the song's own letters.
        func own() -> Bool { versions.contains { !SongLanguage.isLatin(SongLanguage.of($0.lrc)) } }
        if sure, !own(), versions.contains(where: { SongLanguage.of($0.lrc) == SongLanguage.spelled }) {
            for more in [Self.film(t.title) ?? Self.cleanAlbum(t.album), artist] where !more.isEmpty && more.caseInsensitiveCompare(title) != .orderedSame {
                do { versions += Self.fitting(try await self.search(["q": title + " " + more]), title, t.artist, duration) } catch { sure = false; break }
                if own() { break }
            }
        }
        if !versions.isEmpty { return (SongLanguage.pick(versions, title: t.title, artist: t.artist), sure) }

        // Some players put "Artist - Title" in the title.
        if let dash = title.range(of: " - ") {
            let a = title[..<dash.lowerBound].trimmingCharacters(in: .whitespaces), s = title[dash.upperBound...].trimmingCharacters(in: .whitespaces)
            versions = Self.fitting(try await self.search(["track_name": s, "artist_name": a]), s, a, duration)
        }
        return (SongLanguage.pick(versions, title: title, artist: artist), true)
    }

    private func exact(_ t: Track, _ duration: Double) async throws -> String? {
        guard duration > 0, !t.artist.isEmpty,
              let data = try await get("get", ["track_name": t.title, "artist_name": t.artist, "album_name": t.album, "duration": String(Int(duration.rounded()))]),
              let one = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else { return nil }
        return Self.entry(one).synced
    }

    private func search(_ query: [String: String]) async throws -> [Entry] {
        guard let data = try await get("search", query), let list = try? JSONSerialization.jsonObject(with: data) as? [[String: Any]] else { return [] }
        return list.map(Self.entry)
    }

    private static func entry(_ o: [String: Any]) -> Entry {
        func text(_ k: String) -> String? { (o[k] as? String).flatMap { $0.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty ? nil : $0 } }
        return Entry(title: text("trackName"), artist: text("artistName"), duration: o["duration"] as? Double, synced: text("syncedLyrics"))
    }

    /// Nil when the song is unknown.
    private func get(_ path: String, _ query: [String: String]) async throws -> Data? {
        // Encoded by hand, because URLComponents leaves "+" alone and servers read that as a space.
        let safe = CharacterSet.alphanumerics.union(CharacterSet(charactersIn: "-._~"))
        let q = query.sorted { $0.key < $1.key }.map { "\($0.key)=\($0.value.addingPercentEncoding(withAllowedCharacters: safe) ?? "")" }.joined(separator: "&")
        let (data, status) = try await ask(URL(string: "https://lrclib.net/api/\(path)?\(q)")!)
        switch status {
        case 200: return data
        case 400, 404: return nil
        default: throw URLError(.badServerResponse)
        }
    }

    /// Asks a second time when the first answer does not come, and takes whichever is there first.
    private func ask(_ url: URL) async throws -> (Data, Int) {
        let send = self.send, hanging = self.hanging, begun = Date()
        return try await withThrowingTaskGroup(of: (Data, Int).self) { group in
            group.addTask { try await send(url) }
            group.addTask { try await Task.sleep(nanoseconds: UInt64(hanging * 1e9)); return try await send(url) }
            defer { group.cancelAll() }
            var failed: Error?
            while let answer = try await group.nextResult() {
                switch answer {
                case .success(let good): return good
                case .failure(let error):
                    // One that failed says nothing as long as the other can still answer.
                    if failed != nil || Date().timeIntervalSince(begun) < hanging { throw error }
                    failed = error
                }
            }
            throw failed ?? URLError(.timedOut)
        }
    }

    private static func strip(_ s: String, _ pattern: String) -> String { s.replacingOccurrences(of: pattern, with: "", options: [.regularExpression, .caseInsensitive]) }

    private static let from = #"\s*[\(\[]\s*from\s+["'\u201C\u2018]([^"\u201D\u2019]+?)["'\u201D\u2019]?\s*[\)\]]"#
    /// The film in: Song (From "Film")
    static func film(_ s: String) -> String? {
        let t = s as NSString
        return (try? NSRegularExpression(pattern: from, options: .caseInsensitive))?.firstMatch(in: s, range: NSRange(location: 0, length: t.length)).map { t.substring(with: $0.range(at: 1)) }
    }
    /// "Film (Original Motion Picture Soundtrack)" is just "Film".
    static func cleanAlbum(_ s: String) -> String { strip(s, #"\s*[\(\[].*$|\s+-\s+(single|ep)$"#).trimmingCharacters(in: .whitespaces) }

    public static func cleanTitle(_ s: String) -> String {
        var t = strip(strip(s, from), #"\s*[(\[][^)\]]*\b(feat|ft|with|official|video|audio|lyrics?|visuali[sz]er|remaster(ed)?|explicit|clean|hd|hq|4k|mv)\b[^)\]]*[)\]]"#)
        t = strip(t, #"\s+-\s+((\d{4}\s+)?remaster(ed)?(\s+\d{4})?|single version|album version|radio edit|mono|stereo|bonus track).*$"#)
        return strip(t, #"\s+(feat\.?|ft\.?)\s+.*$"#).trimmingCharacters(in: .whitespaces)
    }

    public static func cleanArtist(_ s: String) -> String {
        let t = strip(strip(s, #"\s+(feat\.?|ft\.?)\s+.*$"#), #"\s+-\s+Topic$"#)
        return (t.components(separatedBy: CharacterSet(charactersIn: ",;")).first ?? t).trimmingCharacters(in: .whitespaces)
    }

    private static func simple(_ s: String) -> String { String(s.decomposedStringWithCanonicalMapping.unicodeScalars.filter { CharacterSet.alphanumerics.contains($0) && !CharacterSet.nonBaseCharacters.contains($0) }.map(Character.init)).lowercased() }

    public static func best(_ entries: [Entry], title: String, artist: String, duration: Double) -> String? { SongLanguage.pick(fitting(entries, title, artist, duration), title: title, artist: artist) }

    /// The versions that are really of this song.
    static func fitting(_ entries: [Entry], _ title: String, _ artist: String, _ duration: Double) -> [SongLanguage.Version] {
        let t = simple(title)
        // One of several artists is enough: a film song may be listed under its composer or its singer.
        let names = Set((artist.components(separatedBy: CharacterSet(charactersIn: ",;&")) + [cleanArtist(artist)]).map(simple).filter { !$0.isEmpty })
        func gap(_ e: Entry) -> Double { duration > 0 ? e.duration.map { abs($0 - duration) } ?? 0 : 0 }
        let fit = entries.filter { e in
            let et = simple(cleanTitle(e.title ?? "")), ea = simple(e.artist ?? "")
            return e.synced != nil && !t.isEmpty && !et.isEmpty && (et.contains(t) || t.contains(et)) && (names.isEmpty || names.contains { ea.contains($0) || (!ea.isEmpty && $0.contains(ea)) })
                && gap(e) <= 4                          // a different length usually means a different edit, whose timing would be wrong
        }
        // Some say themselves that they are not the original.
        let plain = fit.filter { ($0.title ?? "").range(of: #"\b(romani[sz]ed|romaji|transliterat\w*|translat\w*)\b"#, options: [.regularExpression, .caseInsensitive]) == nil }
        return (plain.isEmpty ? fit : plain).map { .init(lrc: $0.synced!, away: gap($0)) }
    }
}
