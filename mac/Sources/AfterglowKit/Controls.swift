import SwiftUI

// The small parts that the Edit panel, the settings and the pictures of space are made of.

extension Color {
    static let ink = Color(.sRGB, red: 0.071, green: 0.067, blue: 0.094)
    static let glass = Color.white.opacity(0.10)
    static let lit = Color(.sRGB, red: 0.545, green: 0.482, blue: 1)
    init(_ c: RGB) { self.init(.sRGB, red: c.r, green: c.g, blue: c.b) }
}

struct GlassButton: ButtonStyle {
    var small = false
    @Environment(\.isEnabled) private var enabled
    func makeBody(configuration: Configuration) -> some View {
        configuration.label.font(.system(size: small ? 12 : 13, weight: .medium)).foregroundColor(.white)
            .padding(.horizontal, small ? 10 : 14).frame(minHeight: small ? 24 : 30)
            .background(RoundedRectangle(cornerRadius: 8).fill(Color.white.opacity(configuration.isPressed ? 0.24 : 0.12)))
            .opacity(enabled ? 1 : 0.4)
    }
}

struct IconButton: ButtonStyle {
    var size: CGFloat = 30
    @Environment(\.isEnabled) private var enabled
    func makeBody(configuration: Configuration) -> some View {
        configuration.label.font(.system(size: size * 0.42, weight: .semibold)).foregroundColor(.white).frame(width: size, height: size)
            .background(Circle().fill(Color.white.opacity(configuration.isPressed ? 0.26 : 0.12))).opacity(enabled ? 1 : 0.35)
    }
}

/// A name at the left and something to change at the right.
struct Row<Content: View>: View {
    let label: String
    @ViewBuilder var content: () -> Content
    var body: some View {
        HStack(alignment: .center, spacing: 10) {
            Text(label).font(.system(size: 13)).foregroundColor(.white.opacity(0.85)).frame(width: 92, alignment: .leading)
            content().frame(maxWidth: .infinity, alignment: .leading)
        }.padding(.vertical, 5)
    }
}

struct Note: View {
    let text: String
    init(_ text: String) { self.text = text }
    var body: some View { Text(text).font(.system(size: 12)).foregroundColor(.white.opacity(0.6)).fixedSize(horizontal: false, vertical: true).frame(maxWidth: .infinity, alignment: .leading).padding(.vertical, 3) }
}

/// A few choices beside each other.
struct Segments<T: Hashable>: View {
    let choices: [(String, T)]
    var columns = 0
    @Binding var value: T
    var font: (T) -> Font = { _ in .system(size: 12, weight: .medium) }
    var body: some View {
        LazyVGrid(columns: Array(repeating: GridItem(.flexible(), spacing: 4), count: columns > 0 ? columns : choices.count), spacing: 4) {
            ForEach(choices, id: \.1) { name, v in
                Button { value = v } label: {
                    Text(name).font(font(v)).lineLimit(1).minimumScaleFactor(0.7).foregroundColor(.white.opacity(v == value ? 1 : 0.75))
                        .padding(.horizontal, 4).frame(maxWidth: .infinity, minHeight: 28)
                        .background(RoundedRectangle(cornerRadius: 7).fill(v == value ? Color.lit.opacity(0.62) : Color.glass)).contentShape(Rectangle())
                }.buttonStyle(.plain).accessibilityAddTraits(v == value ? .isSelected : [])
            }
        }
    }
}

func names<T: RawRepresentable & CaseIterable>(_: T.Type) -> [(String, T)] where T.RawValue == String { T.allCases.map { (title($0), $0) } }

struct Slide: View {
    let range: ClosedRange<Double>, step: Double
    @Binding var value: Double
    let show: (Double) -> String
    let name: String
    /// In percent, as most of them are.
    init(_ name: String, _ range: ClosedRange<Double>, _ value: Binding<Double>, step: Double = 0.05, show: @escaping (Double) -> String = { "\(Int(($0 * 100).rounded()))%" }) {
        self.name = name; self.range = range; self.step = step; _value = value; self.show = show
    }
    var body: some View {
        HStack(spacing: 8) {
            // Steps of the slider itself would draw a row of marks.
            Slider(value: Binding(get: { min(range.upperBound, max(range.lowerBound, value)) }, set: { value = min(range.upperBound, max(range.lowerBound, ($0 / step).rounded() * step)) }), in: range).controlSize(.small).accessibilityLabel(name)
            Text(show(value)).font(.system(size: 12, weight: .medium).monospacedDigit()).foregroundColor(.white.opacity(0.7)).frame(width: 46, alignment: .trailing)
        }
    }
}

struct Switch: View {
    let name: String
    @Binding var on: Bool
    init(_ name: String, _ on: Binding<Bool>) { self.name = name; _on = on }
    var body: some View { Toggle(name, isOn: $on).labelsHidden().toggleStyle(.switch).controlSize(.small).accessibilityLabel(name) }
}

/// A picture that can be chosen.
struct Tile: View {
    let name: String, image: NSImage?, on: Bool, height: CGFloat, act: () -> Void
    var body: some View {
        Button(action: act) {
            Color.glass.frame(minWidth: 0, maxWidth: .infinity).frame(height: height)
            .overlay { if let image { Image(nsImage: image).resizable().aspectRatio(contentMode: .fill) } }
            .overlay { if !name.isEmpty { LinearGradient(colors: [.clear, .black.opacity(0.75)], startPoint: .center, endPoint: .bottom) } }
            .overlay(alignment: .bottomLeading) { if !name.isEmpty { Text(name).font(.system(size: 11, weight: .semibold)).lineLimit(1).minimumScaleFactor(0.7).foregroundColor(.white).padding(.horizontal, 7).padding(.vertical, 5) } }
            .clipShape(RoundedRectangle(cornerRadius: 8))
            .overlay(RoundedRectangle(cornerRadius: 8).strokeBorder(on ? Color.lit : Color.white.opacity(0.14), lineWidth: on ? 2.5 : 1)).contentShape(Rectangle())
        }.buttonStyle(.plain).accessibilityLabel(name.isEmpty ? "Photo" : name).accessibilityAddTraits(on ? .isSelected : [])
    }
}

/// A circle of all colours: around it the colour, towards the middle paler.
struct Wheel: View {
    let name: String
    @Binding var hex: String
    private let size: CGFloat = 116
    var body: some View {
        let now = (RGB(hex: hex) ?? RGB(1, 1, 1)).hsv, a = now.h * .pi / 180, r = now.s * Double(size) / 2
        VStack(spacing: 6) {
            ZStack {
                Circle().fill(AngularGradient(colors: (0...12).map { Color(RGB(h: Double($0 % 12) * 30, s: 1, v: 1)) }, center: .center))
                Circle().fill(RadialGradient(colors: [.white, .white.opacity(0)], center: .center, startRadius: 0, endRadius: size / 2))
                Circle().fill(Color(RGB(hex: hex) ?? RGB(1, 1, 1))).overlay(Circle().strokeBorder(.white, lineWidth: 2)).shadow(radius: 2).frame(width: 18, height: 18).offset(x: r * cos(a), y: r * sin(a))
            }
            .frame(width: size, height: size).contentShape(Circle())
            .gesture(DragGesture(minimumDistance: 0).onChanged { d in
                let x = Double(d.location.x - size / 2), y = Double(d.location.y - size / 2)
                hex = RGB(h: (atan2(y, x) * 180 / .pi + 360).truncatingRemainder(dividingBy: 360), s: min(1, hypot(x, y) / Double(size / 2)), v: 1).hex
            })
            .accessibilityLabel(name)
            Text(name).font(.system(size: 11)).foregroundColor(.white.opacity(0.65))
        }.frame(maxWidth: .infinity)
    }
}

/// One of the pictures of space that can be chosen.
struct SpaceChoice: Identifiable {
    let name: String, thumb: String, body: SpaceBody
    /// In the solar system: the planet the camera stays beside.
    var focus: SpaceBody?
    var id: String { thumb }
    static let all: [(group: String, choices: [SpaceChoice])] = [
        ("Planets", Heavens.order.map { SpaceChoice(name: title($0), thumb: $0.rawValue, body: $0) }),
        ("Solar system", [
            SpaceChoice(name: "All planets", thumb: "solarsystem", body: .solarSystem), SpaceChoice(name: "Beside Earth", thumb: "solar-earth", body: .solarSystem, focus: .earth),
            SpaceChoice(name: "Beside Jupiter", thumb: "solar-jupiter", body: .solarSystem, focus: .jupiter), SpaceChoice(name: "Beside Saturn", thumb: "solar-saturn", body: .solarSystem, focus: .saturn),
        ]),
        ("Stars", [
            SpaceChoice(name: "Starry sky", thumb: "stars", body: .stars), SpaceChoice(name: "Shooting stars", thumb: "shootingstars", body: .shootingStars),
            SpaceChoice(name: "Milky Way", thumb: "milkyway", body: .milkyWay), SpaceChoice(name: "Nebula", thumb: "nebula", body: .nebula),
        ]),
    ]
    func shown(_ l: Look) -> Bool { l.space == body && (body != .solarSystem || l.focus == focus) }
    func choose(_ l: inout Look) {
        // Who chooses a picture wants to keep it.
        l.background = .space; l.space = body; l.focus = focus; l.match = false
        // Shooting stars that stand still would be no shooting stars.
        if body == .shootingStars, l.motion == .still { l.motion = .slowSpin }
    }
}

/// Lets Afterglow choose the background for each song.
struct MatchSwitch: View {
    @ObservedObject var settings: Settings
    var body: some View {
        HStack(alignment: .center, spacing: 10) {
            VStack(alignment: .leading, spacing: 0) {
                Text("Match the song").font(.system(size: 13, weight: .semibold)).foregroundColor(.white)
                Note(settings.look.match ? settings.matched.map { "Now: " + $0 } ?? "Play a song to see it." : "Chooses the best picture, view and colours for each song, from its cover and its words.")
            }
            Switch("Match the song", Binding(get: { settings.look.match }, set: { settings.match($0) }))
        }.padding(.vertical, 4)
    }
}

struct SpaceTiles: View {
    @ObservedObject var settings: Settings
    let columns: Int, height: CGFloat
    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            ForEach(SpaceChoice.all, id: \.group) { group in
                Text(group.group).font(.system(size: 13, weight: .semibold)).foregroundColor(.white).padding(.top, 6)
                LazyVGrid(columns: Array(repeating: GridItem(.flexible(), spacing: 6), count: columns), spacing: 6) {
                    ForEach(group.choices) { c in
                        Tile(name: c.name, image: Heavens.thumb(c.thumb), on: settings.look.background == .space && c.shown(settings.look), height: height) { c.choose(&settings.look) }
                    }
                }
            }
        }
    }
}

/// The song and its state, for SwiftUI.
final class PlayerModel: ObservableObject {
    static let shared = PlayerModel()
    private init() { Player.shared.watchers.append { [weak self] in self?.objectWillChange.send() }; SongList.shared.watchers.append { [weak self] in self?.objectWillChange.send() } }
}

/// An ordinary window with SwiftUI inside.
final class PaneWindow: NSWindow {
    var closed: () -> Void = {}
    init<V: View>(_ name: String, _ view: V, resizable: Bool = false) {
        super.init(contentRect: NSRect(x: 0, y: 0, width: 400, height: 400), styleMask: resizable ? [.titled, .closable, .miniaturizable, .resizable, .fullSizeContentView] : [.titled, .closable], backing: .buffered, defer: false)
        title = name
        appearance = NSAppearance(named: .darkAqua)
        isReleasedWhenClosed = false
        let host = NSHostingView(rootView: view)
        contentView = host
        setContentSize(host.fittingSize)
        center()
    }
    override func keyDown(with event: NSEvent) { if event.keyCode == 53 { close() } else { super.keyDown(with: event) } }
    override func cancelOperation(_ sender: Any?) { close() }
    override func close() { super.close(); closed() }
}
