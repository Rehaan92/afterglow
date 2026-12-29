import AppKit
import Combine

public enum GlowMode: String, Codable, CaseIterable { case still, pulse, chase, split, liquid, flash }
/// Where the time is shown over the lyrics: large at the top, or small in a corner.
public enum ClockPlace: String, Codable, CaseIterable { case large, topLeft, topRight, bottomLeft, bottomRight, off }
public enum LyricsStyle: String, Codable, CaseIterable {
    case focus, constellation, chat, fisheye, poster
    /// Any style but this one.
    func another() -> LyricsStyle { Self.allCases.filter { $0 != self }.randomElement()! }
}
public enum SpeckLevel: String, Codable, CaseIterable { case off, light, heavy }
public enum RingColour: String, Codable, CaseIterable { case album, white, mine }
public enum Background: String, Codable, CaseIterable { case black, albumArt, blurredArt, space, photo }
public enum EmojiLevel: String, Codable, CaseIterable { case off, some, maximum }
/// Colour emojis, icons in the colour of the lyrics, or an icon where one exists and an emoji otherwise.
public enum IconStyle: String, Codable, CaseIterable { case emoji, matching, mixed }
public enum SpaceBody: String, Codable, CaseIterable {
    case sun, mercury, venus, earth, moon, mars, jupiter, saturn, uranus, neptune, pluto, solarSystem, milkyWay, nebula, stars, shootingStars
    var isPlanet: Bool { Heavens.all[self] != nil }
}
public enum SpaceAngle: String, Codable, CaseIterable { case horizon, fullPlanet, closeUp, nightSide }
public enum SpaceMotion: String, Codable, CaseIterable { case still, slowSpin, slowDrift, beatPulse }
public enum SpaceFilter: String, Codable, CaseIterable { case natural, blackAndWhite, albumColours, neon, warm, cold, vintage }
public enum SpaceShuffle: String, Codable, CaseIterable { case off, everySong, everyFewMinutes }

/// The name people read for a choice: "slowSpin" becomes "Slow spin".
func title<T: RawRepresentable>(_ value: T) -> String where T.RawValue == String {
    switch value.rawValue {
    case "solarSystem": return "Solar System"
    case "milkyWay": return "Milky Way"
    case "stars": return "Starry sky"
    case "closeUp": return "Close-up"
    case "albumArt": return "Album art"
    case "mine": return "My colour"
    case "photo": return "My photo"
    case "flash": return "Beat Flash"
    default: break
    }
    let raw = value.rawValue
    return raw.prefix(1).uppercased() + raw.dropFirst().map { $0.isUppercase ? " " + $0.lowercased() : String($0) }.joined()
}

/// Everything that decides how the lyrics screen and the light look. Looks can be saved, and every change can be undone.
public struct Look: Codable, Equatable {
    // The light at the edges
    public var glow = true
    public var thickness = 3.0           // 1...10
    public var spread = 90.0             // 20...220
    public var intensity = 1.0           // 0.2...1.5
    public var mode = GlowMode.liquid
    public var twoColours = true
    /// Share of the first colour.
    public var balance = 0.6             // 0.1...0.9
    public var ownColours = false
    public var colour1 = "#8B7BFF"
    public var colour2 = "#38D6E8"
    public var flashOn = true
    public var flashStrength = 0.6
    // The words
    public var style = LyricsStyle.focus
    public var font = "Rounded"
    public var textSize = 1.0            // 0.6...1.4
    /// Middle of the lyrics as a share of the screen, or nil for where the style puts them.
    public var lyricsX: Double?          // 0.1...0.9
    public var lyricsY: Double?
    public var emojis = EmojiLevel.maximum
    public var icons = IconStyle.mixed
    public var clock = ClockPlace.large
    // The picture behind them
    public var background = Background.albumArt
    public var space = SpaceBody.earth
    public var angle = SpaceAngle.horizon
    public var motion = SpaceMotion.slowSpin
    public var filter = SpaceFilter.natural
    public var filterStrength = 1.0      // 0...1
    public var brightness = 1.0          // 0.4...1.6
    public var blur = 0.0                // 0...1
    public var spaceShuffle = SpaceShuffle.off
    /// The space background is chosen for each song by SpaceMatch.
    public var match = false
    /// The planet that the camera has flown to in the solar system.
    public var focus: SpaceBody?
    /// File name of the photo that is shown.
    public var photo: String?
    public var specks = SpeckLevel.light
    // The round visualizer
    public var ring = false
    /// A planet, or the album cover when nil.
    public var ringDisc: SpaceBody? = .moon
    public var ringSize = 1.0            // 0.5...2
    public var ringX: Double?
    public var ringY: Double?
    public var ringBars = 120            // 40...240, even
    public var ringLength = 1.0          // 0.3...2
    public var ringGlow = 0.8            // 0...1.5
    public var ringSpin = true
    public var ringColour = RingColour.album
    public var ringOwn = "#8CB4FF"
    /// The songs around a small moon in the corner.
    public var moon = true

    public init() {}

    /// Brings values from a file back into range.
    mutating func clamp() {
        func into(_ v: inout Double, _ r: ClosedRange<Double>) { v = v.isFinite ? min(r.upperBound, max(r.lowerBound, v)) : r.lowerBound }
        into(&thickness, 1...10); into(&spread, 20...220); into(&intensity, 0.2...1.5); into(&balance, 0.1...0.9)
        into(&flashStrength, 0...1); into(&textSize, 0.6...1.4); into(&filterStrength, 0...1); into(&brightness, 0.4...1.6); into(&blur, 0...1)
        into(&ringSize, 0.5...2); into(&ringLength, 0.3...2); into(&ringGlow, 0...1.5)
        ringBars = min(240, max(40, ringBars)) / 2 * 2
        func place(_ v: Double?) -> Double? { v.map { min(0.9, max(0.1, $0)) } }
        lyricsX = place(lyricsX); lyricsY = place(lyricsY); ringX = place(ringX); ringY = place(ringY)
        if let d = ringDisc, !d.isPlanet { ringDisc = .moon }
        let plain = Look()
        if RGB(hex: colour1) == nil { colour1 = plain.colour1 }
        if RGB(hex: colour2) == nil { colour2 = plain.colour2 }
        if RGB(hex: ringOwn) == nil { ringOwn = plain.ringOwn }
    }

    var ownPair: ColourPair { ColourPair(RGB(hex: colour1) ?? ColourPair.standard.a, RGB(hex: colour2) ?? ColourPair.standard.b) }
}

public struct SavedLook: Codable, Equatable, Identifiable {
    public var name: String, look: Look
    public var id: String { name }
}

/// What a display shows.
public enum ScreenRole: String, Codable, CaseIterable { case lyrics, albumArt, cover, edge, off
    var name: String { switch self { case .lyrics: return "Lyrics"; case .albumArt: return "Album art"; case .cover: return "Cover page"; case .edge: return "Edge light only"; case .off: return "Off" } }
}

/// Choices that are not part of a look.
public struct Choices: Codable, Equatable {
    /// Seconds the cover shows before the lyrics.
    public var coverSeconds = 2.0        // 0...10
    /// Picks a different style for each song.
    public var shuffle = false
    public var photos: [String] = []
    public var looks: [SavedLook] = []
    /// Lyrics over the normal desktop.
    public var desktop = false
    public var desktopOpacity = 1.0      // 0.2...1
    public var desktopSize = 1.0         // 0.5...1.8
    public var desktopAcross = 0.5
    public var desktopDown = 0.88
    /// The name of the display they are on, or nil for the one with the menu bar.
    public var desktopScreen: String?
    /// The lyrics screen as a wallpaper behind the desktop icons, on the main display or on all.
    public var wallpaper = false
    public var wallpaperEverywhere = false
    public var keepAwake = false
    /// The controls on one display, the lyrics on the other.
    public var twoScreens = false
    public var swapped = false
    /// What the other displays show while the lyrics are open, by the name of the display.
    public var screens: [String: ScreenRole] = [:]
    /// The light and the visualizer follow the sound of the Mac.
    public var listen = false
    /// The Spotify DJ: how many seconds of each song, 0 for all of it.
    var djSeconds = 45
    /// One of the vibes, or 0 for what suits the time of day.
    var djMood = 0
    var djHop = HopKind.auto
    /// The languages of the random mix; none means all.
    var djLanguages: [String] = []
    var djMix = MixKind.both

    public init() {}
}

/// Reads what was saved, and keeps the usual value for anything that is missing or makes no sense.
enum Kept {
    static func read<T: Codable>(_ data: Data?, _ plain: T) -> T {
        let coder = JSONDecoder()
        guard let data else { return plain }
        if let whole = try? coder.decode(T.self, from: data) { return whole }
        guard let saved = try? JSONSerialization.jsonObject(with: data) as? [String: Any], let base = try? JSONEncoder().encode(plain),
              var best = try? JSONSerialization.jsonObject(with: base) as? [String: Any] else { return plain }
        var result = plain
        for (key, value) in saved {
            var trial = best
            trial[key] = value
            if let d = try? JSONSerialization.data(withJSONObject: trial), let r = try? coder.decode(T.self, from: d) { best = trial; result = r }
        }
        return result
    }
}

/// All settings. Used from the main thread.
public final class Settings: ObservableObject {
    /// The demo and the checks keep nothing.
    public static let shared = Settings(CommandLine.arguments.contains("--demo") || ProcessInfo.processInfo.processName == "Checks" ? nil : UserDefaults.standard)

    @Published public var look: Look { didSet { if look != oldValue { remember(oldValue); changed() } } }
    @Published public var choices: Choices { didSet { if choices != oldValue { changed() } } }
    /// Which background was chosen for the song, and why.
    @Published var matched: String?
    public var watchers: [() -> Void] = []
    private let store: UserDefaults?
    private var saving: Timer?

    /// Without a store nothing is kept, for the checks.
    init(_ store: UserDefaults?) {
        self.store = store
        look = Kept.read(store?.data(forKey: "look"), Look())
        choices = Kept.read(store?.data(forKey: "choices"), Choices())
        // From version 1.1, which had only these two
        if let store, store.data(forKey: "look") == nil {
            if let old = store.object(forKey: "glow") as? Bool { look.glow = old }
            if let old = store.object(forKey: "moon") as? Bool { look.moon = old }
        }
        look.clamp()
    }

    private func changed() {
        watchers.forEach { $0() }
        guard store != nil else { return }
        saving?.invalidate()
        saving = Timer.scheduledTimer(withTimeInterval: 0.5, repeats: false) { [weak self] _ in self?.save() }
    }

    public func save() {
        saving?.invalidate()
        guard let store else { return }
        if let d = try? JSONEncoder().encode(look) { store.set(d, forKey: "look") }
        if let d = try? JSONEncoder().encode(choices) { store.set(d, forKey: "choices") }
    }

    // Undo. Changes that follow each other quickly, such as from dragging a slider, count as one.

    private var past: [Look] = [], future: [Look] = [], last = -Double.infinity, quiet = false
    public var canUndo: Bool { !past.isEmpty }
    public var canRedo: Bool { !future.isEmpty }

    private func remember(_ old: Look) {
        let now = Player.now()
        defer { last = now }
        if quiet { return }
        future = []
        if now - last > 0.8 || past.isEmpty { past.append(old); if past.count > 60 { past.removeFirst() } }
    }

    public func undo() { swap(&past, &future) }
    public func redo() { swap(&future, &past) }
    private func swap(_ from: inout [Look], _ to: inout [Look]) {
        guard let next = from.popLast() else { return }
        to.append(look)
        change(quietly: next)
        last = -Double.infinity
    }

    /// Switches on or off that the background is chosen for each song.
    func match(_ on: Bool) { var l = look; l.match = on; if on { l.background = .space }; look = l }

    /// Changes that the app makes by itself, such as a new style for each song, are not for undoing.
    func change(quietly next: Look) { quiet = true; look = next; quiet = false }

    /// Everything as it was at first, except the photos and the saved looks.
    public func reset() { last = -Double.infinity; look = Look() }

    public func saveLook(_ name: String) {
        let name = name.trimmingCharacters(in: .whitespaces)
        if name.isEmpty { return }
        choices.looks.removeAll { $0.name == name }
        choices.looks.append(SavedLook(name: name, look: look))
    }
    public func use(_ saved: SavedLook) { last = -Double.infinity; var l = saved.look; l.clamp(); look = l }
    public func forget(_ saved: SavedLook) { choices.looks.removeAll { $0.name == saved.name } }
}

extension RGB {
    /// "#8B7BFF"
    init?(hex: String) {
        let s = hex.trimmingCharacters(in: CharacterSet(charactersIn: "# "))
        guard s.count == 6, let n = UInt32(s, radix: 16) else { return nil }
        self.init(Double(n >> 16 & 255) / 255, Double(n >> 8 & 255) / 255, Double(n & 255) / 255)
    }
    var hex: String {
        func b(_ x: Double) -> Int { Int((min(1, max(0, x)) * 255).rounded()) }
        return String(format: "#%02X%02X%02X", b(r), b(g), b(self.b))
    }

    /// Lighter still, for words on top of a darkened cover.
    var onPicture: RGB {
        let c = forText, white = RGB(1, 1, 1)
        var lift = 0.35, light = c.mixed(white, lift)
        while light.luminance < 0.53, lift < 1 { lift += 0.03; light = c.mixed(white, lift) }
        return light
    }
    func cg(_ alpha: Double) -> CGColor { CGColor(srgbRed: r, green: g, blue: b, alpha: alpha) }
}

/// A colour pair that glides to its next value over about a second.
final class ColourFade {
    private var from: ColourPair, to: ColourPair, start = -Double.infinity
    init(_ first: ColourPair) { from = first; to = first }
    var active: Bool { Player.now() - start < 1 }
    var current: ColourPair {
        let x = min(1, max(0, Player.now() - start)), t = x * x * (3 - 2 * x)
        return ColourPair(from.a.mixed(to.a, t), from.b.mixed(to.b, t))
    }
    func go(_ next: ColourPair) {
        if next == to { return }
        from = current; to = next; start = Player.now()
    }
}

func limit(_ x: Double, _ low: Double = 0, _ high: Double = 1) -> Double { min(max(x, low), max(low, high)) }
func smooth(_ x: Double) -> Double { let x = limit(x); return x * x * (3 - 2 * x) }
func mix(_ a: Double, _ b: Double, _ p: Double) -> Double { a + (b - a) * p }

/// Always the same numbers for the same seed, on every Mac.
struct Dice: RandomNumberGenerator {
    private var state: UInt64
    init(_ seed: Int) { state = UInt64(truncatingIfNeeded: seed) &* 0x9E37_79B9_7F4A_7C15 &+ 0x1234_5678_9ABC_DEF1 }
    mutating func next() -> UInt64 {
        state = state &+ 0x9E37_79B9_7F4A_7C15
        var z = state
        z = (z ^ (z >> 30)) &* 0xBF58_476D_1CE4_E5B9
        z = (z ^ (z >> 27)) &* 0x94D0_49BB_1331_11EB
        return z ^ (z >> 31)
    }
    mutating func roll() -> Double { Double(next() >> 11) / Double(1 << 53) }
}
