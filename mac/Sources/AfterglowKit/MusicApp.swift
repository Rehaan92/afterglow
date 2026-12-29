import AppKit

/// Spotify or Apple Music, asked through AppleScript: the way both offer to other apps. macOS asks the person first.
final class MusicApp {
    struct State {
        var playing: Bool, track: Track, duration: Double, position: Double, artLink: String, volume: Double? = nil
        /// When the position was true.
        var at = Player.now()
        /// The position by now. Other questions may have been asked since.
        var current: Double { playing ? position + max(0, Player.now() - at) : position }
    }

    let name: String, id: String, changed: Notification.Name
    private let readSource: String, artSource: String?
    private var reader: NSAppleScript?, artReader: NSAppleScript?

    static let all = [
        MusicApp(name: "Spotify", id: "com.spotify.client", changed: "com.spotify.client.PlaybackStateChanged", length: "(duration of t) / 1000", link: "artwork url of t", art: nil),
        MusicApp(name: "Music", id: "com.apple.Music", changed: "com.apple.Music.playerInfo", length: "duration of t", link: "\"\"", art: "raw data of artwork 1 of current track"),
    ]

    private init(name: String, id: String, changed: String, length: String, link: String, art: String?) {
        self.name = name; self.id = id; self.changed = Notification.Name(changed)
        // The position is asked last, so that it is not old already when the answer arrives.
        readSource = """
        with timeout of 2 seconds
            tell application id "\(id)"
                if player state is stopped then return {"stopped"}
                set t to current track
                set theState to player state as text
                set theName to name of t
                set theArtist to artist of t
                set theAlbum to album of t
                set theLength to \(length)
                set theLink to \(link)
                set theVolume to sound volume
                set thePlace to player position
                return {theState, theName, theArtist, theAlbum, theLength, thePlace, theLink, theVolume}
            end tell
        end timeout
        """
        artSource = art.map { "with timeout of 3 seconds\ntell application id \"\(id)\" to return \($0)\nend timeout" }
    }

    /// Asked right before every script, because a script would open an app that is closed.
    var running: Bool { NSRunningApplication.runningApplications(withBundleIdentifier: id).contains { !$0.isTerminated } }

    enum Access { case yes, no, notAsked, closed }

    /// Waits for the person's answer when `ask` is true, so call it away from the main thread.
    func access(ask: Bool) -> Access {
        let target = NSAppleEventDescriptor(bundleIdentifier: id)
        switch AEDeterminePermissionToAutomateTarget(target.aeDesc, AEEventClass(typeWildCard), AEEventID(typeWildCard), ask) {
        case noErr: return .yes
        case OSStatus(procNotFound): return .closed
        case OSStatus(-1744): return .notAsked
        default: return .no
        }
    }

    func read() -> State? {
        guard running else { return nil }
        if reader == nil { reader = NSAppleScript(source: readSource) }
        var error: NSDictionary?
        guard let list = reader?.executeAndReturnError(&error), error == nil else { return nil }
        return Self.parse(list)
    }

    static func parse(_ list: NSAppleEventDescriptor) -> State? {
        guard list.numberOfItems >= 7 else { return nil }
        func text(_ i: Int) -> String { list.atIndex(i)?.stringValue?.trimmingCharacters(in: .whitespacesAndNewlines) ?? "" }
        let title = text(2)
        if title.isEmpty { return nil }
        return State(playing: text(1) == "playing", track: Track(title: title, artist: text(3), album: text(4)), duration: max(0, list.atIndex(5)?.doubleValue ?? 0), position: max(0, list.atIndex(6)?.doubleValue ?? 0), artLink: text(7), volume: list.numberOfItems > 7 ? list.atIndex(8)?.doubleValue : nil)
    }

    /// The cover that Music hands over itself. Spotify gives a link instead.
    func art() -> Data? {
        guard let artSource, running else { return nil }
        if artReader == nil { artReader = NSAppleScript(source: artSource) }
        var error: NSDictionary?
        let result = artReader?.executeAndReturnError(&error)
        return error == nil ? result?.data : nil
    }

    func tell(_ command: String) {
        guard running else { return }
        var error: NSDictionary?
        NSAppleScript(source: "with timeout of 2 seconds\ntell application id \"\(id)\" to \(command)\nend timeout")?.executeAndReturnError(&error)
    }

    /// For the checks: nil when macOS understands the script. The app has to be installed.
    func problem() -> String? {
        for source in [readSource, artSource].compactMap({ $0 }) {
            var error: NSDictionary?
            if NSAppleScript(source: source)?.compileAndReturnError(&error) != true { return "\(error ?? [:])" }
        }
        return nil
    }
}
