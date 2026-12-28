import Foundation

/// A song that was chosen here is shown at once, before the music app has changed to it. Until then the app still names the song before,
/// and this decides whether its report is old, confirms the guess, or is something else.
final class SongGuess {
    /// After this the music app is believed whatever it says.
    static let patience = 6.0
    enum Answer { case none, old, right, wrong }

    private let now: () -> Double
    private var left = Set<String>(), passing = Set<String>(), until = 0.0
    private(set) var song: Track?

    init(_ now: @escaping () -> Double) { self.now = now }

    /// - current: the song that is shown now, which may be a guess itself when songs are skipped quickly.
    /// - passing: titles that the music app goes through on its way there.
    func start(_ next: Track, current: Track?, passing titles: [String] = []) {
        if song == nil { left = []; passing = [] }
        for t in titles { passing.insert(Self.plain(t)) }
        if let current { left.insert(current.key) }
        left.remove(next.key)
        (song, until) = (next, now() + Self.patience)
    }

    func stop() { song = nil }

    func hear(_ reported: Track) -> Answer {
        guard let guess = song else { return .none }
        // Music apps name the artists differently, so the title is enough.
        let right = Self.plain(reported.title) == Self.plain(guess.title)
        if !right, now() < until, left.contains(reported.key) || passing.contains(Self.plain(reported.title)) { return .old }
        song = nil
        return right ? .right : .wrong
    }

    private static func plain(_ s: String) -> String { s.trimmingCharacters(in: .whitespaces).lowercased() }
}
