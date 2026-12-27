import Foundation

enum Page { case cover, lyrics }

/// Decides whether the full-screen view shows the cover or the lyrics. Knows nothing about windows, so it can be tested with a pretend clock.
final class CoverFlow {
    /// A song that the person chose needs a moment to start.
    private static let starting = 6.0
    private let now: () -> Double
    private var since = -Double.infinity, choice = -Double.infinity, playing = false, asked = false

    /// How long the cover stays before its lyrics.
    var coverSeconds = 2.0
    var lyrics = Player.Lyrics.none
    /// The cover was opened on purpose during a song, so it stays until lyrics are asked for.
    private(set) var pinned = false

    init(_ now: @escaping () -> Double) { self.now = now }

    /// Leave out pauses shorter than half a second.
    func set(playing on: Bool) {
        if on == playing { return }
        playing = on
        // The gap before a chosen song starts is no pause.
        if on { since = now() } else { asked = asked && chose && (since < choice || now() - since < 1.5) }
    }

    var chose: Bool { now() - choice < Self.starting }
    func newSong() { since = now(); asked = chose }
    /// The person changes the song, which leads straight to its lyrics.
    func chosen() { choice = now(); askLyrics() }
    func askLyrics() { asked = true; pinned = false }
    func askCover() { asked = false; pinned = playing; choice = -Double.infinity }
    /// The view was opened by itself, for example when the app starts.
    func opened() { since = now(); asked = false; pinned = false }

    var page: Page {
        if lyrics == .none || lyrics == .offline { return .cover }
        if asked { return .lyrics }
        return playing && !pinned && lyrics == .found && now() - since >= coverSeconds ? .lyrics : .cover
    }
    /// The page will change by itself.
    var waiting: Bool { !asked && playing && !pinned && lyrics == .found && now() - since < coverSeconds }
}
