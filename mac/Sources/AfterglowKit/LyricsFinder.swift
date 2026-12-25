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
    private let session: URLSession

    public init(folder: URL) {
        self.folder = folder
        let c = URLSessionConfiguration.ephemeral
        c.timeoutIntervalForRequest = 12
        c.httpAdditionalHeaders = ["User-Agent": "Afterglow-Mac/1.0"]
        session = URLSession(configuration: c)
    }

    /// Nil when there are no timed lyrics. Throws when the service can't be reached, so the caller can try again.
    public func find(_ t: Track, duration: Double) async throws -> String? {
        let id = "\(t.key)|\(t.album.lowercased())|\(Int(duration.rounded()))"
        let name = SHA256.hash(data: Data(id.utf8)).map { String(format: "%02x", $0) }.joined().prefix(32)
        let file = folder.appendingPathComponent("\(name).lrc")
        // "No lyrics" (an empty file) is only remembered for a few days: people add new ones all the time.
        if let text = try? String(contentsOf: file, encoding: .utf8) {
            let age = (try? file.resourceValues(forKeys: [.contentModificationDateKey]))?.contentModificationDate?.timeIntervalSinceNow ?? 0
            if !text.isEmpty || -age < 3 * 86400 { return text.isEmpty ? nil : text }
        }
        let lrc = try await fetch(t, duration)
        try? FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        try? (lrc ?? "").write(to: file, atomically: true, encoding: .utf8)
        return lrc
    }

    private func fetch(_ t: Track, _ duration: Double) async throws -> String? {
        // 1. Exact match on title, artist, album and duration.
        if duration > 0, !t.artist.isEmpty,
           let data = try await get("get", ["track_name": t.title, "artist_name": t.artist, "album_name": t.album, "duration": String(Int(duration.rounded()))]),
           let one = try? JSONSerialization.jsonObject(with: data) as? [String: Any], let lrc = Self.entry(one).synced { return lrc }
        // 2. Search with a tidied title, then accept the closest version of the same song.
        let title = Self.cleanTitle(t.title), artist = Self.cleanArtist(t.artist)
        guard let data = try await get("search", ["track_name": title, "artist_name": artist]), let list = try? JSONSerialization.jsonObject(with: data) as? [[String: Any]] else { return nil }
        return Self.best(list.map(Self.entry), title: title, artist: artist, duration: duration)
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
        let (data, response) = try await session.data(from: URL(string: "https://lrclib.net/api/\(path)?\(q)")!)
        switch (response as? HTTPURLResponse)?.statusCode ?? 0 {
        case 200: return data
        case 400, 404: return nil
        default: throw URLError(.badServerResponse)
        }
    }

    private static func strip(_ s: String, _ pattern: String) -> String { s.replacingOccurrences(of: pattern, with: "", options: [.regularExpression, .caseInsensitive]) }

    public static func cleanTitle(_ s: String) -> String {
        var t = strip(s, #"\s*[(\[][^)\]]*\b(feat|ft|with|official|video|audio|lyrics?|visuali[sz]er|remaster(ed)?|explicit|clean|hd|hq|4k|mv)\b[^)\]]*[)\]]"#)
        t = strip(t, #"\s+-\s+((\d{4}\s+)?remaster(ed)?(\s+\d{4})?|single version|album version|radio edit|mono|stereo|bonus track).*$"#)
        return strip(t, #"\s+(feat\.?|ft\.?)\s+.*$"#).trimmingCharacters(in: .whitespaces)
    }

    public static func cleanArtist(_ s: String) -> String {
        let t = strip(strip(s, #"\s+(feat\.?|ft\.?)\s+.*$"#), #"\s+-\s+Topic$"#)
        return (t.components(separatedBy: CharacterSet(charactersIn: ",;")).first ?? t).trimmingCharacters(in: .whitespaces)
    }

    private static func simple(_ s: String) -> String { String(s.decomposedStringWithCanonicalMapping.unicodeScalars.filter { CharacterSet.alphanumerics.contains($0) && !CharacterSet.nonBaseCharacters.contains($0) }.map(Character.init)).lowercased() }

    public static func best(_ entries: [Entry], title: String, artist: String, duration: Double) -> String? {
        let t = simple(title), a = simple(artist)
        func gap(_ e: Entry) -> Double { duration > 0 ? e.duration.map { abs($0 - duration) } ?? 0 : 0 }
        return entries.filter { e in
            let et = simple(cleanTitle(e.title ?? "")), ea = simple(e.artist ?? "")
            return e.synced != nil && !t.isEmpty && !et.isEmpty && (et.contains(t) || t.contains(et)) && (a.isEmpty || ea.contains(a) || (!ea.isEmpty && a.contains(ea)))
                && gap(e) <= 4                          // a different length usually means a different edit, whose timing would be wrong
        }.min { gap($0) < gap($1) }?.synced
    }
}
