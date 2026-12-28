import AppKit
import SwiftUI

/// Connects the Edit panel with the window it belongs to.
final class EditModel: ObservableObject {
    weak var window: LyricsWindow?
    @Published var open: Set<String> = EditModel.kept { didSet { EditModel.kept = open } }
    /// Which parts are open, kept while the app runs.
    private static var kept: Set<String> = ["Lyrics"]
    init(_ window: LyricsWindow?) { self.window = window }

    /// The view that is being changed: this window's, or the other screen's.
    var stage: LyricsView? { window.flatMap { $0.stage() ?? $0.words } }
    static var openPhotos: (LyricsWindow?) -> Void = { _ in }
    static var openSpace: () -> Void = {}
    static var openCredits: () -> Void = {}
}

/// Changes how the lyrics screen looks while it plays. Every control writes to the settings at once, and the lyrics screen follows them.
struct EditPanel: View {
    @ObservedObject var model: EditModel
    @ObservedObject var settings = Settings.shared
    @ObservedObject private var player = PlayerModel.shared
    @State private var name = ""
    private var look: Binding<Look> { $settings.look }
    private var l: Look { settings.look }

    var body: some View {
        VStack(spacing: 0) {
            HStack(spacing: 8) {
                Text("Edit").font(.system(size: 20, weight: .bold, design: .rounded)).foregroundColor(.white)
                Spacer()
                Button { settings.undo() } label: { Image(systemName: "arrow.uturn.backward") }.disabled(!settings.canUndo).help("Undo")
                Button { settings.redo() } label: { Image(systemName: "arrow.uturn.forward") }.disabled(!settings.canRedo).help("Redo")
                Button { settings.reset() } label: { Image(systemName: "arrow.counterclockwise") }.help("Reset: everything back to the standard look")
                Button { model.window?.edit(false) } label: { Image(systemName: "xmark") }.help("Close the panel (Esc)")
            }.buttonStyle(IconButton()).padding(.horizontal, 20).padding(.top, 18)
            Preview(model: model).frame(height: Preview.size(model.stage).height).padding(.top, 10)
            Note("Drag things in the picture to move them. Double-click puts them back.").padding(.horizontal, 20).padding(.bottom, 4)
            ScrollView(.vertical) {
                VStack(alignment: .leading, spacing: 0) { parts }.padding(.horizontal, 20).padding(.bottom, 30)
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity).background(Color.ink.opacity(0.96)).environment(\.colorScheme, .dark).tint(.lit)
    }

    private func part<C: View>(_ title: String, @ViewBuilder _ content: @escaping () -> C) -> some View {
        let on = model.open.contains(title)
        return VStack(alignment: .leading, spacing: 0) {
            Button { if on { model.open.remove(title) } else { model.open.insert(title) } } label: {
                HStack { Text(title).font(.system(size: 14, weight: .semibold)).foregroundColor(.white); Spacer(); Image(systemName: "chevron.right").font(.system(size: 11, weight: .bold)).foregroundColor(.white.opacity(0.5)).rotationEffect(.degrees(on ? 90 : 0)) }
                    .frame(height: 40).contentShape(Rectangle())
            }.buttonStyle(.plain)
            if on { content().padding(.bottom, 4) }
            Rectangle().fill(Color.white.opacity(0.1)).frame(height: 1)
        }
    }

    @ViewBuilder private var parts: some View {
        part("Screens") { screens }
        part("My looks") { looks }
        part("Lyrics") { lyrics }
        part("Colours") { colours }
        part("Background") { background }
        part("Visualizer") { ring }
        part("Clock") {
            Row(label: "Show") { Segments(choices: [("Large", .large), ("Top left", .topLeft), ("Top right", .topRight), ("Off", .off), ("Bottom left", .bottomLeft), ("Bottom right", ClockPlace.bottomRight)], columns: 3, value: look.clock) }
            if l.clock == .bottomLeft, l.moon { Note("The song list is in the bottom left corner, so the clock is shown above, on the left.") }
        }
        part("Song list") {
            Row(label: "Song list") { Switch("Song list", look.moon) }
            Note("Songs around a small moon in the bottom left corner. Afterglow keeps the songs you have played on this Mac only.")
            HStack {
                Button("Clear the list") { SongList.shared.clear() }.help("Forgets the songs you have played")
                Button(SongList.shared.spotify.connected ? "Choose a song" : "Connect Spotify\u{2026}") { model.window?.wantsSongs(nil) }
            }.buttonStyle(GlassButton()).padding(.vertical, 6)
        }
        part("Edge light") { edge }
    }

    // ---- the parts ----

    @ViewBuilder private var screens: some View {
        Row(label: "Show on") { Segments(choices: [("One screen", false), ("Two screens", true)], value: $settings.choices.twoScreens) }
        Button("Swap screens") { settings.choices.swapped.toggle() }.buttonStyle(GlassButton()).disabled(Screens.two(settings.choices) == nil).padding(.vertical, 4).help("Control-Option-M")
        Note(Screens.problem(settings.choices) ?? (Screens.two(settings.choices) != nil ? "Controls on one screen, lyrics on the other. Afterglow remembers this when you unplug the monitor." : "Two screens puts the controls here and the lyrics on your other screen."))
        Row(label: "Live wallpaper") { Switch("Live wallpaper", $settings.choices.wallpaper) }
        Note("Shows the lyrics screen behind your desktop icons.")
        Row(label: "Over desktop") { Switch("Lyrics over the desktop", $settings.choices.desktop) }
        Note("Lyrics over your other windows while you do something else. More about it is in Settings.")
    }

    @ViewBuilder private var looks: some View {
        HStack {
            TextField("Name this look", text: $name).textFieldStyle(.plain).font(.system(size: 13)).padding(.horizontal, 10).frame(height: 30).background(RoundedRectangle(cornerRadius: 8).fill(Color.glass)).onSubmit(save)
            Button("Save", action: save).buttonStyle(GlassButton()).disabled(name.trimmingCharacters(in: .whitespaces).isEmpty)
        }.padding(.vertical, 6)
        if settings.choices.looks.isEmpty { Note("Looks you save appear here. A click loads one.") }
        ForEach(settings.choices.looks) { s in
            HStack {
                Button { settings.use(s) } label: { Text(s.name).lineLimit(1).frame(maxWidth: .infinity, alignment: .leading) }.buttonStyle(GlassButton())
                Button { settings.forget(s) } label: { Image(systemName: "xmark") }.buttonStyle(IconButton(size: 24)).help("Delete \(s.name)")
            }.padding(.vertical, 3)
        }
    }
    private func save() { settings.saveLook(String(name.prefix(40))); name = "" }

    /// The middle of something, whether chosen or given by the style.
    private func place(_ r: CGRect?) -> CGPoint { r.map { CGPoint(x: $0.midX, y: $0.midY) } ?? CGPoint(x: 0.5, y: 0.57) }
    private func across(_ x: WritableKeyPath<Look, Double?>, _ y: WritableKeyPath<Look, Double?>, _ now: CGPoint) -> Binding<Double> { Binding(get: { l[keyPath: x] ?? now.x }, set: { var n = l; n[keyPath: x] = $0; n[keyPath: y] = n[keyPath: y] ?? now.y; settings.look = n }) }
    private func down(_ x: WritableKeyPath<Look, Double?>, _ y: WritableKeyPath<Look, Double?>, _ now: CGPoint) -> Binding<Double> { Binding(get: { l[keyPath: y] ?? now.y }, set: { var n = l; n[keyPath: y] = $0; n[keyPath: x] = n[keyPath: x] ?? now.x; settings.look = n }) }

    @ViewBuilder private var lyrics: some View {
        let at = place(model.stage?.lyricsPlace)
        Row(label: "Style") { Segments(choices: names(LyricsStyle.self), columns: 3, value: look.style) }
        Row(label: "Font") { Segments(choices: TextFace.all.filter(\.there).map { ($0.name, $0.name) }, columns: 2, value: look.font) { Font(TextFace.find($0).font(12.5) as CTFont) } }
        Row(label: "Text size") { Slide("Text size", 0.6...1.4, look.textSize) }
        Row(label: "Left to right") { Slide("Lyrics, left to right", 0.1...0.9, across(\.lyricsX, \.lyricsY, at), step: 0.01) }
        Row(label: "Top to bottom") { Slide("Lyrics, top to bottom", 0.1...0.9, down(\.lyricsX, \.lyricsY, at), step: 0.01) }
        Row(label: "Icon style") { Segments(choices: [("Emoji", .emoji), ("Icons", .matching), ("Mixed", IconStyle.mixed)], value: look.icons) }
        Row(label: "How many") { Segments(choices: names(EmojiLevel.self), value: look.emojis) }
        Row(label: "Timing") {
            HStack(spacing: 6) {
                Button("Sooner") { Player.shared.shiftLyrics(0.1) }.help("0.1 s sooner (left arrow)")
                Text(String(format: "%+.1f s", Player.shared.offset)).font(.system(size: 13, weight: .semibold).monospacedDigit()).foregroundColor(.white).frame(width: 56)
                Button("Later") { Player.shared.shiftLyrics(-0.1) }.help("0.1 s later (right arrow)")
                Button { Player.shared.shiftLyrics(-Player.shared.offset) } label: { Image(systemName: "arrow.counterclockwise") }.disabled(Player.shared.offset == 0).help("Back to 0")
            }.buttonStyle(GlassButton(small: true)).disabled(Player.shared.track == nil).help("For this song. Afterglow remembers it.")
        }
        Row(label: "Shuffle") { Switch("A different style for each song", $settings.choices.shuffle).help("A different style for each song") }
    }

    @ViewBuilder private var colours: some View {
        Row(label: "Taken from") { Segments(choices: [("The album", false), ("My choice", true)], value: look.ownColours) }
        Row(label: "Edge light") { Segments(choices: [("One colour", false), ("Two colours", true)], value: look.twoColours) }
        if l.twoColours { Row(label: "Balance") { Slide("Share of the first colour", 0.1...0.9, look.balance) } }
        if l.ownColours {
            HStack { Wheel(name: "First colour", hex: look.colour1); if l.twoColours { Wheel(name: "Second colour", hex: look.colour2) } }.padding(.vertical, 8)
        }
    }

    @ViewBuilder private var background: some View {
        Row(label: "Show") {
            // A click on Space also opens all of its pictures.
            Segments(choices: names(Background.self), columns: 3, value: Binding(get: { l.background }, set: { settings.look.background = $0; if $0 == .space { EditModel.openSpace() } }))
        }
        if l.background == .space {
            MatchSwitch(settings: settings)
            SpaceTiles(settings: settings, columns: 4, height: 50).padding(.vertical, 4)
            if l.space.isPlanet { Row(label: "View") { Segments(choices: names(SpaceAngle.self), columns: 2, value: look.angle) } }
            if l.space == .solarSystem { Note("Click a planet in the picture above to fly there. Click beside it to come back.") }
        }
        if l.background == .photo {
            LazyVGrid(columns: Array(repeating: GridItem(.flexible(), spacing: 6), count: 4), spacing: 6) {
                ForEach(settings.choices.photos, id: \.self) { p in
                    Tile(name: "", image: Heavens.thumb(p, photo: true), on: l.photo == p, height: 50) { settings.look.photo = p }
                        .contextMenu { Button("Remove this photo") { remove(p) } }.help("Right-click to remove it")
                }
            }.padding(.vertical, 4)
            Button("Add photos\u{2026}") { EditModel.openPhotos(model.window) }.buttonStyle(GlassButton()).help("Afterglow keeps a copy, so you can move the original").padding(.vertical, 4)
        }
        if l.background == .space || l.background == .photo {
            Row(label: "Motion") { Segments(choices: names(SpaceMotion.self), columns: 2, value: look.motion) }
            Row(label: "Filter") { Segments(choices: names(SpaceFilter.self), columns: 2, value: look.filter) }
            if l.filter != .natural { Row(label: "Strength") { Slide("Strength of the filter", 0...1, look.filterStrength) } }
            Row(label: "Brightness") { Slide("Brightness of the background", 0.4...1.6, look.brightness) }
            Row(label: "Blur") { Slide("Blur of the background", 0...1, look.blur) }
            if !(l.match && l.background == .space) { Row(label: "Shuffle") { Segments(choices: [("Off", .off), ("Every song", .everySong), ("Few minutes", SpaceShuffle.everyFewMinutes)], value: look.spaceShuffle) }.help("Another planet, or another of your photos") }
        }
        if l.background == .space { Button("Where the pictures come from") { EditModel.openCredits() }.buttonStyle(GlassButton(small: true)).padding(.vertical, 4) }
        Row(label: "Particles") { Segments(choices: names(SpeckLevel.self), value: look.specks) }
    }
    private func remove(_ p: String) {
        settings.choices.photos.removeAll { $0 == p }
        if l.photo == p { settings.look.photo = settings.choices.photos.first }
        Heavens.drop(p)
    }

    @ViewBuilder private var ring: some View {
        Row(label: "Visualizer") { Switch("Visualizer", look.ring) }
        if l.ring {
            let at = place(model.stage?.ringPlace), discs: [SpaceBody?] = [.moon, nil] + Heavens.order.filter { $0 != .moon }
            LazyVGrid(columns: Array(repeating: GridItem(.flexible(), spacing: 6), count: 4), spacing: 6) {
                ForEach(discs, id: \.self) { d in
                    Tile(name: d.map { title($0) } ?? "Album cover", image: d.map { Heavens.thumb($0.rawValue) } ?? Player.shared.art.map { NSImage(cgImage: $0, size: .zero) }, on: l.ringDisc == d, height: 50) { settings.look.ringDisc = d }
                }
            }.padding(.vertical, 6)
            Row(label: "Spin slowly") { Switch("Spin slowly", look.ringSpin) }
            Row(label: "Size") { Slide("Size of the visualizer", 0.5...2, look.ringSize) }
            Row(label: "Left to right") { Slide("Visualizer, left to right", 0.1...0.9, across(\.ringX, \.ringY, at), step: 0.01) }
            Row(label: "Top to bottom") { Slide("Visualizer, top to bottom", 0.1...0.9, down(\.ringX, \.ringY, at), step: 0.01) }
            Row(label: "Bars") { Slide("Number of bars", 40...240, Binding(get: { Double(l.ringBars) }, set: { settings.look.ringBars = Int($0) }), step: 4) { "\(Int($0))" } }
            Row(label: "Bar length") { Slide("Length of the bars", 0.3...2, look.ringLength) }
            Row(label: "Glow") { Slide("Glow of the visualizer", 0...1.5, look.ringGlow) }
            Row(label: "Colour") { Segments(choices: names(RingColour.self), value: look.ringColour) }
            if l.ringColour == .mine { Wheel(name: "Colour of the bars", hex: look.ringOwn).padding(.vertical, 8) }
            HearingNote(settings: settings)
        }
    }

    @ViewBuilder private var edge: some View {
        Row(label: "Edge light") { Switch("Edge light", look.glow) }
        Row(label: "Animation") { Segments(choices: names(GlowMode.self), columns: 3, value: look.mode) }
        if l.mode == .flash {
            Row(label: "Flash") { Switch("Flash on strong beats", look.flashOn) }
            Row(label: "Strength") { Slide("Strength of the flash", 0...1, look.flashStrength) }
            Note("The border glows softly on strong beats, never more than twice a second.")
        }
        Row(label: "Brightness") { Slide("Brightness of the edge light", 0.2...1.5, look.intensity) }
        Row(label: "Thickness") { Slide("Thickness of the edge light", 1...10, look.thickness, step: 0.5) { String(format: "%.1f", $0) } }
        Row(label: "Glow spread") { Slide("Spread of the edge light", 20...220, look.spread, step: 5) { "\(Int($0))" } }
        HearingNote(settings: settings)
    }
}

/// Whether the light can follow the real sound, and how to allow it.
struct HearingNote: View {
    @ObservedObject var settings: Settings
    var body: some View {
        if Sound.possible {
            Row(label: "Follow music") { Switch("Move with the sound of this Mac", $settings.choices.listen) }
            Note(settings.choices.listen ? "The light moves with the bass of whatever plays. If it only breathes slowly, allow Afterglow under System Settings > Privacy & Security > Screen & System Audio Recording." : "Off: the light breathes gently by itself. Switch it on and your Mac asks whether Afterglow may hear what plays. It never records or keeps anything.")
        } else { Note("To move with the real sound, Afterglow needs macOS 14.4 or later. Here the light breathes gently by itself.") }
    }
}

/// A small live copy of the lyrics screen, in which things can be dragged.
struct Preview: NSViewRepresentable {
    let model: EditModel
    @MainActor static func size(_ v: LyricsView?) -> CGSize {
        let s = v?.bounds.size ?? CGSize(width: 16, height: 9), k = min(360 / max(1, s.width), 220 / max(1, s.height))
        return CGSize(width: s.width * k, height: s.height * k)
    }
    func makeNSView(context: Context) -> PreviewView { PreviewView(model) }
    func updateNSView(_ v: PreviewView, context: Context) { v.follow() }
    static func dismantleNSView(_ v: PreviewView, coordinator: ()) { v.stop() }
}

final class PreviewView: NSView {
    private struct Grip { let name: String, place: () -> CGRect?, move: (Double?, Double?) -> Void }
    private let model: EditModel, marks = CALayer(), outline = CAShapeLayer(), lines = CAShapeLayer(), label = CATextLayer()
    private(set) var copy: LyricsView?
    private var held: Grip?, over: Grip?, offset = CGPoint.zero, from = CGPoint.zero, moved = false
    private var settings: Settings { .shared }

    init(_ model: EditModel) {
        self.model = model
        super.init(frame: .zero)
        let root = CALayer()
        layer = root
        wantsLayer = true
        for l in [outline, lines] { l.fillColor = nil; l.strokeColor = .white; l.lineWidth = 1.2; marks.addSublayer(l) }
        outline.lineDashPattern = [4, 3]
        label.fontSize = 11; label.font = NSFont.systemFont(ofSize: 11); label.backgroundColor = CGColor(gray: 0.07, alpha: 0.8); label.cornerRadius = 4; label.alignmentMode = .center; label.contentsScale = 2
        marks.addSublayer(label)
        marks.zPosition = 10
        addTrackingArea(NSTrackingArea(rect: .zero, options: [.mouseMoved, .mouseEnteredAndExited, .activeAlways, .inVisibleRect], owner: self))
        setAccessibilityLabel("Live preview of the lyrics screen")
    }
    required init?(coder: NSCoder) { fatalError() }
    override var isFlipped: Bool { true }

    /// Copies the view that is being changed, which can be another one after the screens have been swapped.
    func follow() {
        guard let stage = model.stage, stage.bounds.width > 0 else { return }
        if copy == nil || copy?.wholeSize != stage.bounds.size {
            copy?.stop(); copy?.removeFromSuperview()
            let c = LyricsView(frame: place, role: stage.role == .albumArt ? .albumArt : .preview, whole: stage.bounds.size)
            c.layer?.cornerRadius = 8; c.layer?.borderWidth = 1; c.layer?.borderColor = CGColor(gray: 1, alpha: 0.2)
            addSubview(c)
            layer?.addSublayer(marks)
            copy = c
        }
        copy?.aside = stage.aside; copy?.bar = stage.bar
        copy?.refresh()
        mark()
    }
    func stop() { copy?.stop(); copy?.removeFromSuperview(); copy = nil }

    private var place: CGRect { let s = Preview.size(model.stage); return CGRect(x: ((bounds.width - s.width) / 2).rounded(), y: 0, width: s.width, height: s.height) }
    override func layout() { super.layout(); copy?.frame = place; follow() }
    override func hitTest(_ point: NSPoint) -> NSView? { super.hitTest(point) != nil ? self : nil }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }

    private var grips: [Grip] {
        [Grip(name: "Lyrics", place: { [weak self] in self?.copy?.lyricsPlace }, move: { x, y in var l = Settings.shared.look; l.lyricsX = x; l.lyricsY = y; Settings.shared.look = l }),
         Grip(name: "Visualizer", place: { [weak self] in self?.copy?.ringPlace }, move: { x, y in var l = Settings.shared.look; l.ringX = x; l.ringY = y; Settings.shared.look = l })]
    }
    private func share(_ e: NSEvent) -> CGPoint { let p = convert(e.locationInWindow, from: nil), r = place; return CGPoint(x: (p.x - r.minX) / max(1, r.width), y: (p.y - r.minY) / max(1, r.height)) }
    /// What is under the mouse; the smaller one when two lie on top of each other.
    private func at(_ p: CGPoint) -> Grip? { grips.filter { $0.place()?.contains(p) == true }.min { a, b in let x = a.place()!, y = b.place()!; return x.width * x.height < y.width * y.height } }

    override func mouseDown(with e: NSEvent) {
        if e.clickCount == 2, let g = at(share(e)) { g.move(nil, nil); mark(); return }
        press(share(e))
    }
    override func mouseDragged(with e: NSEvent) { drag(share(e)) }
    override func mouseUp(with e: NSEvent) { release(share(e)) }
    override func mouseMoved(with e: NSEvent) { over = at(share(e)); (over == nil ? NSCursor.arrow : NSCursor.openHand).set(); mark() }
    override func mouseExited(with e: NSEvent) { over = nil; mark() }

    func press(_ p: CGPoint) {
        held = at(p); moved = false; from = p
        if let r = held?.place() { offset = CGPoint(x: r.midX - p.x, y: r.midY - p.y) }
        mark()
    }
    func drag(_ p: CGPoint) {
        guard let held else { return }
        // A click is not a drag, even with an unsteady hand.
        if !moved, hypot(p.x - from.x, p.y - from.y) < 0.012 { return }
        moved = true
        // Things snap to the middle of the screen.
        func near(_ v: Double) -> Double { (limit(abs(v - 0.5) < 0.018 ? 0.5 : v, 0.1, 0.9) * 10000).rounded() / 10000 }
        held.move(near(Double(p.x + offset.x)), near(Double(p.y + offset.y)))
        mark()
    }
    func release(_ p: CGPoint) {
        held = nil
        if !moved { copy?.click(p) }
        mark()
    }

    /// A frame around what is held or under the mouse, and lines when it is in the middle.
    private func mark() {
        CATransaction.begin(); CATransaction.setDisableActions(true)
        defer { CATransaction.commit() }
        guard let g = held ?? over, let r = g.place() else { marks.isHidden = true; return }
        marks.isHidden = false
        marks.opacity = held == nil ? 0.55 : 0.95
        let p = place, box = CGRect(x: p.minX + r.minX * p.width, y: r.minY * p.height, width: r.width * p.width, height: r.height * p.height), path = CGMutablePath()
        outline.path = CGPath(roundedRect: box, cornerWidth: 6, cornerHeight: 6, transform: nil)
        if held != nil {
            if abs(r.midX - 0.5) < 0.001 { path.move(to: CGPoint(x: p.midX, y: 0)); path.addLine(to: CGPoint(x: p.midX, y: p.height)) }
            if abs(r.midY - 0.5) < 0.001 { path.move(to: CGPoint(x: p.minX, y: p.height / 2)); path.addLine(to: CGPoint(x: p.maxX, y: p.height / 2)) }
        }
        lines.path = path
        label.string = g.name
        label.frame = CGRect(x: min(max(p.minX, box.minX + 5), p.maxX - 64), y: min(max(0, box.minY + 5), p.height - 16), width: 60, height: 15)
    }
}
