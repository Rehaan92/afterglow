import AppKit
import CryptoKit
import Security

/// Finds songs on Spotify, reads what comes next and plays the song the person chooses. The login happens on Spotify's page in the
/// browser (Authorization Code with PKCE), so Afterglow never sees a password. Used from the main thread.
public final class Spotify {
    public struct Song: Equatable {
        public var title: String, artist: String, uri: String?, picture: CGImage?
        /// Known for songs that Spotify has told about. The length is in seconds.
        public var album = "", length = 0.0
        public init(title: String, artist: String, uri: String? = nil, picture: CGImage? = nil) { self.title = title; self.artist = artist; self.uri = uri; self.picture = picture }
        public static func == (a: Song, b: Song) -> Bool { a.title == b.title && a.artist == b.artist && a.uri == b.uri && a.picture === b.picture }
    }
    struct Keys: Codable { var client: String, access: String, refresh: String, scope: String, until: Date }
    /// What went wrong, in words for the person.
    struct Say: Error, Equatable { let text: String; init(_ t: String) { text = t } }
    typealias Send = (URLRequest) async throws -> (Data, HTTPURLResponse)

    /// What the person enters in Spotify's dashboard. With PKCE Spotify accepts any port of this Mac, so the real one is picked freely.
    public static let redirect = "http://127.0.0.1:8000/callback"
    static let mayPlay = "user-modify-playback-state", scope = "user-read-playback-state user-read-currently-playing " + mayPlay
    static let noPlayer = Say("Open Spotify on this Mac, then choose the song again."), again = Say("To choose songs here, connect Spotify once more."), offline = Say("Spotify could not be reached. Check your internet connection.")

    private let store: KeyStore, send: Send, browse: (URL) -> Void
    private var keys: Keys?
    private var waitUntil = Date.distantPast
    private var covers: [String: CGImage] = [:], found: [String: [Song]] = [:]
    private var renewing: Task<Void, Error>?
    private var door: LoginDoor?
    /// Time for Spotify to take in what it was told. The checks make it short.
    var pause = 0.25
    public private(set) var problem: String?
    public var changed: () -> Void = {}
    public var connected: Bool { keys != nil }
    public var waiting: Bool { door != nil }
    public var canPlay: Bool { keys?.scope.split(separator: " ").contains(Substring(Self.mayPlay)) == true }
    public var client: String? { keys?.client }

    init(store: KeyStore, send: Send? = nil, browse: ((URL) -> Void)? = nil) {
        self.store = store
        self.browse = browse ?? { _ = NSWorkspace.shared.open($0) }
        let c = URLSessionConfiguration.ephemeral
        c.timeoutIntervalForRequest = 15
        let session = URLSession(configuration: c)
        self.send = send ?? { r in
            let (d, a) = try await session.data(for: r)
            guard let h = a as? HTTPURLResponse else { throw URLError(.badServerResponse) }
            return (d, h)
        }
        keys = store.load().flatMap { try? JSONDecoder().decode(Keys.self, from: $0) }
    }

    /// A Client ID is 32 letters and digits. It is no secret.
    public static func isClient(_ s: String) -> Bool { s.count == 32 && s.allSatisfy { $0.isASCII && ($0.isLetter || $0.isNumber) } }

    // Login

    @MainActor public func connect(_ typed: String) async {
        let client = typed.trimmingCharacters(in: .whitespacesAndNewlines)
        guard Self.isClient(client) else { say("That is not a Client ID. It has 32 letters and digits."); return }
        door?.close()
        guard let mine = LoginDoor() else { say("The login could not be started. Try again."); return }
        door = mine
        say(nil)
        let redirect = "http://127.0.0.1:\(mine.port)/callback", verifier = Self.random(64), state = Self.random(24)
        let challenge = Self.url64(Data(SHA256.hash(data: Data(verifier.utf8))))
        browse(URL(string: "https://accounts.spotify.com/authorize?" + Self.form([("client_id", client), ("response_type", "code"), ("redirect_uri", redirect), ("state", state), ("scope", Self.scope), ("code_challenge_method", "S256"), ("code_challenge", challenge)]))!)
        let answer = await mine.wait(for: state)
        // The person has started again, or disconnected.
        guard door === mine else { return }
        door = nil
        switch answer {
        case .closed: say(nil)
        case .tooLong: say("The login took too long. Try again.")
        case .refused: say("Spotify did not get your permission, so nothing is connected.")
        case .code(let code):
            do {
                keep(try await token(client, "", [("grant_type", "authorization_code"), ("code", code), ("redirect_uri", redirect), ("client_id", client), ("code_verifier", verifier)]))
                waitUntil = .distantPast
                say(nil)
            } catch let s as Say { say(s.text) } catch { say(Self.offline.text) }
        }
    }

    public func disconnect() {
        door?.close(); door = nil
        keys = nil; covers = [:]; found = [:]
        store.save(nil)
        say(nil)
    }

    private func say(_ text: String?) { problem = text; changed() }

    @MainActor private func token(_ client: String, _ refresh: String, _ fields: [(String, String)]) async throws -> Keys {
        var r = URLRequest(url: URL(string: "https://accounts.spotify.com/api/token")!)
        r.httpMethod = "POST"
        r.setValue("application/x-www-form-urlencoded", forHTTPHeaderField: "Content-Type")
        r.httpBody = Data(Self.form(fields).utf8)
        let (data, answer) = try await send(r)
        if (400..<500).contains(answer.statusCode), answer.statusCode != 429 { throw Say("Spotify refused the login. Check the Client ID and the redirect address.") }
        guard answer.statusCode == 200, let o = try? JSONSerialization.jsonObject(with: data) as? [String: Any], let access = o["access_token"] as? String else { throw URLError(.badServerResponse) }
        let life = (o["expires_in"] as? NSNumber)?.doubleValue ?? 3600
        return Keys(client: client, access: access, refresh: o["refresh_token"] as? String ?? refresh, scope: o["scope"] as? String ?? "", until: Date(timeIntervalSinceNow: life))
    }

    private func keep(_ k: Keys) { keys = k; store.save(try? JSONEncoder().encode(k)) }

    /// Only one at a time: Spotify accepts each refresh key once.
    @MainActor private func renew() async throws {
        if let r = renewing { return try await r.value }
        let t = Task { @MainActor in
            guard let old = self.keys else { throw Say("Spotify is not connected.") }
            do {
                var made = try await self.token(old.client, old.refresh, [("grant_type", "refresh_token"), ("refresh_token", old.refresh), ("client_id", old.client)])
                // Spotify does not always repeat what was allowed.
                if made.scope.isEmpty { made.scope = old.scope }
                if self.keys != nil { self.keep(made) }
            } catch is Say {
                // The permission was taken back, or it has expired.
                self.disconnect()
                self.say("Spotify asks you to connect again.")
                throw Say("Spotify asks you to connect again.")
            }
        }
        renewing = t
        defer { renewing = nil }
        try await t.value
    }

    // Asking

    @MainActor private func ask(_ method: String, _ path: String, _ query: [(String, String)] = [], body: [String: Any]? = nil) async throws -> [String: Any] {
        guard keys != nil else { throw Say("Spotify is not connected.") }
        if Date() < waitUntil { throw waitWords }
        if keys!.until < Date(timeIntervalSinceNow: 60) { try await renew() }
        @MainActor func once() async throws -> (Data, HTTPURLResponse) {
            var r = URLRequest(url: URL(string: "https://api.spotify.com/v1/" + path + (query.isEmpty ? "" : "?" + Self.form(query)))!)
            r.httpMethod = method
            r.setValue("Bearer " + (keys?.access ?? ""), forHTTPHeaderField: "Authorization")
            if method != "GET" {
                r.setValue("application/json", forHTTPHeaderField: "Content-Type")
                r.httpBody = try body.map { try JSONSerialization.data(withJSONObject: $0) } ?? Data()
            }
            return try await send(r)
        }
        var (data, answer) = try await once()
        if answer.statusCode == 401 { try await renew(); (data, answer) = try await once() }
        let words = String(decoding: data.prefix(4000), as: UTF8.self).lowercased()
        switch answer.statusCode {
        case 200..<300: return (try? JSONSerialization.jsonObject(with: data) as? [String: Any]) ?? [:]
        case 401: throw Self.again
        case 403 where words.contains("premium"): throw Say("Spotify only lets Premium accounts choose songs from another app.")
        case 403 where words.contains("scope"): throw Self.again
        case 403: throw Say("Spotify does not allow that right now. Try again in a moment.")
        case 404: throw Self.noPlayer
        case 429:
            let left = Double(answer.value(forHTTPHeaderField: "Retry-After") ?? "") ?? 120
            waitUntil = Date(timeIntervalSinceNow: min(3600, max(5, left)))
            throw waitWords
        default: throw Say("Spotify has a problem. Try again in a moment.")
        }
    }

    private var waitWords: Say {
        let m = Int((waitUntil.timeIntervalSinceNow / 60).rounded(.up))
        return Say("Spotify asks Afterglow to wait. Try again in \(m <= 1 ? "a minute" : "\(m) minutes").")
    }

    private static func words(_ e: Error) -> String { (e as? Say)?.text ?? offline.text }

    /// What plays and what comes next, or nil when that is not known.
    @MainActor func queue(_ most: Int = 20) async -> (playing: Song?, next: [Song])? {
        guard let o = try? await ask("GET", "me/player/queue") else { return nil }
        let playing = await songs([o["currently_playing"] as Any], 1, covers: false).first
        return (playing, await songs(o["queue"], most, covers: true))
    }

    /// Songs that fit the words, best first, or what went wrong.
    @MainActor func search(_ typed: String) async -> (songs: [Song], problem: String?) {
        let words = String(typed.split(whereSeparator: \.isWhitespace).joined(separator: " ").prefix(200)), key = words.lowercased()
        if words.isEmpty { return ([], nil) }
        // Spotify counts every search, so the same one is not sent twice.
        if let there = found[key] { return (there, nil) }
        do {
            // Ten is the most that Spotify gives at once.
            let o = try await ask("GET", "search", [("q", words), ("type", "track"), ("limit", "10")])
            let list = await songs((o["tracks"] as? [String: Any])?["items"], 10, covers: true)
            if found.count > 40 { found = [:] }
            found[key] = list
            return (list, nil)
        } catch { return ([], Self.words(error)) }
    }

    /// Plays a song now, and lets what was going to come next follow it. Returns what went wrong, or nil.
    /// `ahead`: it was chosen from the songs to come, so Spotify goes forward to it.
    /// `known`: the songs to come, when they have just been asked for. That saves a question.
    @MainActor func play(_ wanted: Song, ahead: Bool, known: [Song]? = nil) async -> String? {
        guard canPlay else { return Self.again.text }
        do {
            var song = wanted, ahead = ahead
            if song.uri == nil {
                // A song from the list on this Mac, which only knows its name.
                let (list, problem) = await search("\(song.title) \(song.artist)")
                if let problem { return problem }
                guard let match = list.first(where: { Self.alike($0, wanted) }) else { return "Spotify has no song \u{201C}\(song.title)\u{201D} by \(song.artist.isEmpty ? "this artist" : song.artist)." }
                (song, ahead) = (match, false)
            }
            let before: [Song]
            if let known { before = known } else { before = await coming() }
            let at = Self.place(before, song)
            if let at, ahead || at == 0 { try await forward(at + 1); return nil }
            guard let uri = song.uri, Self.canAsk(uri) else { return "That song is not in the queue any more." }

            // Behind the current song and then one forward: that way the playlist that is playing goes on afterwards.
            do { _ = try await ask("POST", "me/player/queue", [("uri", uri)]) }
            catch let s as Say where s == Self.noPlayer { try await start(uri); return nil }
            var now = before, place: Int?
            for i in 0..<5 where place == nil {
                try? await Task.sleep(nanoseconds: UInt64((i == 0 ? pause / 2 : pause) * 1e9))
                now = await coming()
                place = Self.place(now, song)
                // Spotify may not have noticed yet.
                if let at, let p = place, p >= at { place = nil }
                if let known, let p = place, p > 0, p >= known.count { place = nil }
            }
            if place == 0 { try await forward(1); return nil }
            // Songs that the person has queued come first. They stay queued, and the chosen song is started directly.
            let rest = now.dropFirst((place ?? -1) + 1).compactMap(\.uri).filter { Self.canAsk($0) && $0 != uri }
            _ = try await ask("PUT", "me/player/play", body: ["uris": [uri] + rest])
            return nil
        } catch { return Self.words(error) }
    }

    @MainActor private func forward(_ steps: Int) async throws {
        for i in 0..<steps {
            if i > 0 { try? await Task.sleep(nanoseconds: UInt64(pause * 1e9)) }
            _ = try await ask("POST", "me/player/next")
        }
    }

    /// Spotify is open but has not played for a while: starts it on this Mac, never on a speaker or a phone somewhere else.
    @MainActor private func start(_ uri: String) async throws {
        let o = try await ask("GET", "me/player/devices")
        let here = (o["devices"] as? [[String: Any]] ?? []).filter { ($0["id"] as? String)?.isEmpty == false && $0["type"] as? String == "Computer" && $0["is_restricted"] as? Bool != true }
        let name = Self.macName
        guard let id = (here.first { ($0["name"] as? String)?.caseInsensitiveCompare(name) == .orderedSame } ?? here.first)?["id"] as? String else { throw Self.noPlayer }
        _ = try await ask("PUT", "me/player/play", [("device_id", id)], body: ["uris": [uri]])
    }
    static let macName = Host.current().localizedName ?? ""

    /// The songs to come, as many as Spotify tells.
    @MainActor private func coming() async -> [Song] {
        guard let o = try? await ask("GET", "me/player/queue") else { return [] }
        return await songs(o["queue"], 50, covers: false)
    }

    static func canAsk(_ uri: String) -> Bool {
        let p = uri.split(separator: ":", omittingEmptySubsequences: false)
        return p.count == 3 && p[0] == "spotify" && (p[1] == "track" || p[1] == "episode") && !p[2].isEmpty && p[2].allSatisfy { $0.isASCII && ($0.isLetter || $0.isNumber) }
    }
    static func same(_ a: String, _ b: String) -> Bool { a.trimmingCharacters(in: .whitespaces).caseInsensitiveCompare(b.trimmingCharacters(in: .whitespaces)) == .orderedSame }
    /// The same recording can have another name in another country, so title and artist count too.
    private static func place(_ list: [Song], _ s: Song) -> Int? { list.firstIndex { $0.uri != nil && $0.uri == s.uri } ?? list.firstIndex { same($0.title, s.title) && same($0.artist, s.artist) } }
    /// Spotify's app often names only the first artist, its catalogue all of them.
    private static func alike(_ found: Song, _ wanted: Song) -> Bool {
        let a = wanted.artist.trimmingCharacters(in: .whitespaces)
        return same(found.title, wanted.title) && (a.isEmpty || found.artist.localizedCaseInsensitiveContains(a) || found.artist.components(separatedBy: ", ").contains { !$0.isEmpty && a.localizedCaseInsensitiveContains($0) })
    }

    @MainActor private func songs(_ list: Any?, _ most: Int, covers wanted: Bool) async -> [Song] {
        let all = (list as? [Any] ?? []).prefix(most).compactMap { $0 as? [String: Any] }
        // All covers at once, then in order
        let jobs = all.map { o in Task { @MainActor () -> CGImage? in if wanted { return await self.cover(o) }; return nil } }
        var out: [Song] = []
        for (o, job) in zip(all, jobs) {
            let picture = await job.value
            guard let title = o["name"] as? String, !title.isEmpty else { continue }
            let artists = (o["artists"] as? [[String: Any]])?.compactMap { $0["name"] as? String }.joined(separator: ", ")
            var song = Song(title: title, artist: artists ?? (o["show"] as? [String: Any])?["name"] as? String ?? "", uri: o["uri"] as? String, picture: picture)
            song.album = (o["album"] as? [String: Any])?["name"] as? String ?? ""
            song.length = ((o["duration_ms"] as? NSNumber)?.doubleValue ?? 0) / 1000
            out.append(song)
        }
        return out
    }

    @MainActor private func cover(_ song: [String: Any]) async -> CGImage? {
        let images = ((song["album"] as? [String: Any]) ?? song)["images"] as? [[String: Any]] ?? []
        func wide(_ i: [String: Any]) -> Double { (i["width"] as? NSNumber)?.doubleValue ?? 300 }
        // The smallest picture that is still sharp enough
        guard let link = images.min(by: { (wide($0) < 100 ? 9999 : wide($0)) < (wide($1) < 100 ? 9999 : wide($1)) })?["url"] as? String else { return nil }
        if let there = covers[link] { return there }
        // Pictures only ever come from Spotify's own servers.
        guard let url = URL(string: link), url.scheme == "https", let host = url.host, host.hasSuffix(".scdn.co") || host.hasSuffix(".spotifycdn.com") else { return nil }
        guard let (data, answer) = try? await send(URLRequest(url: url)), answer.statusCode == 200, data.count < 2_000_000, let image = NSBitmapImageRep(data: data)?.cgImage else { return nil }
        if covers.count > 150 { covers = [:] }
        covers[link] = image
        return image
    }

    private static func random(_ n: Int) -> String { url64(Data((0..<n).map { _ in UInt8.random(in: 0...255) })) }
    private static func url64(_ d: Data) -> String { d.base64EncodedString().replacingOccurrences(of: "+", with: "-").replacingOccurrences(of: "/", with: "_").replacingOccurrences(of: "=", with: "") }
    private static let safe = CharacterSet(charactersIn: "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-._~")
    static func form(_ f: [(String, String)]) -> String { f.map { "\($0.0)=\($0.1.addingPercentEncoding(withAllowedCharacters: safe) ?? "")" }.joined(separator: "&") }
}

/// Where the key that Spotify gives is kept.
class KeyStore {
    private var data: Data?
    /// The plain one forgets everything when the app quits.
    func load() -> Data? { data }
    func save(_ d: Data?) { data = d }
}

/// The Mac's keychain, which encrypts it.
final class Keychain: KeyStore {
    private let item: [String: Any] = [kSecClass as String: kSecClassGenericPassword, kSecAttrService as String: "Afterglow", kSecAttrAccount as String: "Spotify"]

    override func load() -> Data? {
        // After an update macOS would ask for the Mac's password before it hands the key over. Connecting again is easier to understand.
        SecKeychainSetUserInteractionAllowed(false)
        defer { SecKeychainSetUserInteractionAllowed(true) }
        var q = item, out: CFTypeRef?
        q[kSecReturnData as String] = true
        return SecItemCopyMatching(q as CFDictionary, &out) == errSecSuccess ? out as? Data : nil
    }

    override func save(_ d: Data?) {
        SecItemDelete(item as CFDictionary)
        guard let d else { return }
        var q = item
        q[kSecValueData as String] = d
        SecItemAdd(q as CFDictionary, nil)
    }
}

/// Waits for the browser to come back from Spotify's page. Only this Mac can reach it, and it is open only during the login.
final class LoginDoor {
    enum Answer: Equatable { case code(String), refused, tooLong, closed }
    let port: UInt16
    private let socket: Int32
    private let lock = NSLock()
    private var stop = false

    init?() {
        let s = Darwin.socket(AF_INET, SOCK_STREAM, 0)
        guard s >= 0 else { return nil }
        var a = sockaddr_in(), n = socklen_t(MemoryLayout<sockaddr_in>.size)
        a.sin_len = UInt8(n); a.sin_family = sa_family_t(AF_INET); a.sin_port = 0; a.sin_addr.s_addr = inet_addr("127.0.0.1")
        let ok = withUnsafeMutablePointer(to: &a) { p in
            p.withMemoryRebound(to: sockaddr.self, capacity: 1) { Darwin.bind(s, $0, n) == 0 && Darwin.listen(s, 8) == 0 && getsockname(s, $0, &n) == 0 }
        }
        guard ok else { Darwin.close(s); return nil }
        socket = s
        port = UInt16(bigEndian: a.sin_port)
    }

    func close() { lock.lock(); stop = true; lock.unlock() }
    private var stopped: Bool { lock.lock(); defer { lock.unlock() }; return stop }

    /// Anything that does not carry our state is ignored.
    func wait(for state: String, seconds: Double = 300) async -> Answer {
        await withCheckedContinuation { done in
            DispatchQueue.global().async { [self] in
                defer { Darwin.close(socket) }
                let end = Date(timeIntervalSinceNow: seconds)
                while !stopped {
                    if Date() > end { done.resume(returning: .tooLong); return }
                    var p = pollfd(fd: socket, events: Int16(POLLIN), revents: 0)
                    if poll(&p, 1, 200) <= 0 { continue }
                    let visitor = accept(socket, nil, nil)
                    if visitor < 0 { continue }
                    let answer = Self.serve(visitor, state)
                    Darwin.close(visitor)
                    if let answer { done.resume(returning: answer); return }
                }
                done.resume(returning: .closed)
            }
        }
    }

    private static func serve(_ s: Int32, _ state: String) -> Answer? {
        var on: Int32 = 1, limit = timeval(tv_sec: 5, tv_usec: 0)
        setsockopt(s, SOL_SOCKET, SO_NOSIGPIPE, &on, socklen_t(MemoryLayout<Int32>.size))
        setsockopt(s, SOL_SOCKET, SO_RCVTIMEO, &limit, socklen_t(MemoryLayout<timeval>.size))
        var got = Data(), part = [UInt8](repeating: 0, count: 4096)
        while got.count < 16_384, got.range(of: Data("\r\n\r\n".utf8)) == nil {
            let n = recv(s, &part, part.count, 0)
            if n <= 0 { break }
            got.append(contentsOf: part[0..<n])
        }
        let first = (String(decoding: got, as: UTF8.self).components(separatedBy: "\r\n").first ?? "").components(separatedBy: " ")
        var answer: Answer?
        if first.count >= 2, first[0] == "GET", first[1].hasPrefix("/callback?"), let q = URLComponents(string: "http://127.0.0.1" + first[1])?.queryItems, q.first(where: { $0.name == "state" })?.value == state {
            answer = q.first { $0.name == "code" }?.value.map { .code($0) } ?? .refused
        }
        let text = answer == nil ? "Not found" : answer == .refused ? "Afterglow was not connected. You can close this page." : "Afterglow is connected to Spotify. You can close this page."
        let html = "<!doctype html><meta charset=utf-8><title>Afterglow</title><body style=\"background:#0c0b11;color:#fff;font:20px -apple-system,sans-serif;display:grid;place-items:center;height:90vh\"><p>\(text)</p>"
        let out = [UInt8]("HTTP/1.1 \(answer == nil ? "404 Not Found" : "200 OK")\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: \(html.utf8.count)\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n\(html)".utf8)
        _ = Darwin.send(s, out, out.count, 0)
        return answer
    }
}
