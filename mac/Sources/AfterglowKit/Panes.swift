import AppKit
import ServiceManagement
import SwiftUI

/// Opens when Space is chosen as the background: all pictures of space, in groups. A click shows one at once.
struct SpacePicker: View {
    @ObservedObject var settings = Settings.shared
    let done: () -> Void
    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            MatchSwitch(settings: settings)
            SpaceTiles(settings: settings, columns: 6, height: 72)
            Row(label: "View") { Segments(choices: names(SpaceAngle.self), value: $settings.look.angle) }.disabled(!settings.look.space.isPlanet).opacity(settings.look.space.isPlanet ? 1 : 0.35)
            Row(label: "Motion") { Segments(choices: names(SpaceMotion.self), value: $settings.look.motion) }
            HStack {
                Note("The picture is behind the lyrics. Colours, brightness and blur are in Edit, under Background.")
                Button("Show it", action: done).buttonStyle(GlassButton()).keyboardShortcut(.defaultAction)
            }
        }.padding(22).frame(width: 760).background(Color.ink).environment(\.colorScheme, .dark).tint(.lit)
    }
}

/// Everything that is not part of a look.
struct SettingsPane: View {
    @ObservedObject var settings = Settings.shared
    @State private var login = SMAppService.mainApp.status == .enabled
    @State private var screens = NSScreen.screens
    static var editEmojis: () -> Void = {}
    private var c: Binding<Choices> { $settings.choices }

    private func head(_ text: String) -> some View { Text(text).font(.system(size: 15, weight: .semibold)).foregroundColor(.white).padding(.top, 14).padding(.bottom, 2) }
    private func box(_ text: String, _ on: Binding<Bool>) -> some View { Toggle(text, isOn: on).toggleStyle(.checkbox).font(.system(size: 13)).padding(.vertical, 2) }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 2) {
                Note("How the lyrics and the light look is in the Edit panel: open the lyrics and choose Edit.")
                head("Displays")
                box("Open the lyrics in a window instead of full screen", c.windowed).disabled(Screens.two(settings.choices) != nil)
                Note("What each display shows while the lyrics are in full screen. Afterglow remembers this for every display you connect.")
                ForEach(screens, id: \.self) { s in
                    Row(label: s.localizedName) {
                        Picker("", selection: Binding(get: { settings.choices.screens[Screens.key(s)] ?? (Screens.roles(settings.choices, near: screens.first).first?.screen == s ? .lyrics : .edge) }, set: { settings.choices.twoScreens = false; settings.choices.screens[Screens.key(s)] = $0 })) {
                            ForEach(ScreenRole.allCases, id: \.self) { Text($0.name).tag($0) }
                        }.labelsHidden().disabled(Screens.two(settings.choices) != nil)
                    }
                }
                HStack { box("Two screens: controls on one, lyrics on the other", c.twoScreens); Spacer(); Button("Swap screens") { settings.choices.swapped.toggle() }.disabled(Screens.two(settings.choices) == nil) }
                if let why = Screens.problem(settings.choices) { Note(why) }

                head("Sound")
                if Sound.possible { box("The light and the visualizer move with the sound of this Mac", c.listen); Note("Your Mac asks for permission the first time. The sound is only measured, never recorded, kept or sent.") }
                else { Note("To move with the real sound, Afterglow needs macOS 14.4 or later. Here the light breathes gently by itself.") }

                head("Live wallpaper")
                box("Show the lyrics screen behind the desktop icons", c.wallpaper)
                box("On every display", c.wallpaperEverywhere).disabled(!settings.choices.wallpaper)

                head("Desktop lyrics")
                box("Show the lyrics over the desktop (Control-Option-D)", c.desktop)
                Group {
                    if screens.count > 1 {
                        Row(label: "Display") {
                            Picker("", selection: Binding(get: { settings.choices.desktopScreen ?? screens.first.map(Screens.key) ?? "" }, set: { settings.choices.desktopScreen = $0 })) { ForEach(screens, id: \.self) { Text($0.localizedName).tag(Screens.key($0)) } }.labelsHidden()
                        }
                    }
                    Row(label: "Opacity") { Slide("Opacity", 0.2...1, c.desktopOpacity) }
                    Row(label: "Size") { Slide("Size", 0.5...1.8, c.desktopSize) }
                    Row(label: "Left to right") { Slide("Left to right", 0...1, c.desktopAcross, step: 0.01) }
                    Row(label: "Top to bottom") { Slide("Top to bottom", 0...1, c.desktopDown, step: 0.01) }
                }.disabled(!settings.choices.desktop).opacity(settings.choices.desktop ? 1 : 0.4)

                Group {
                    head("Cover page")
                    Row(label: "Before lyrics") { Slide("Time before the lyrics", 0...10, c.coverSeconds, step: 0.5) { String(format: "%.1f s", $0) } }
                    Group {
                        head("Lyrics timing, all songs")
                        Row(label: "Later or sooner") { Slide("Later or sooner", -1...1, c.timing, step: 0.05) { String(format: "%+.2f s", $0) } }
                        Note("Wireless headphones play a little late. If the lyrics are always too early, move this to the left. For one song only, use Sooner and Later over its lyrics.")
                    }
                    head("General")
                    box("Shuffle: a different lyrics style for each song", c.shuffle)
                    box("Keep the screen on while music plays", c.keepAwake)
                    box("Open Afterglow at login", Binding(get: { login }, set: { on in
                        do { if on { try SMAppService.mainApp.register() } else { try SMAppService.mainApp.unregister() } } catch { NSLog("Afterglow: %@", "\(error)"); SMAppService.openSystemSettingsLoginItems() }
                        login = SMAppService.mainApp.status == .enabled
                    }))
                    Button("Edit the emoji list") { Self.editEmojis() }.padding(.vertical, 4).help("Opens emojis.json. Restart Afterglow to use your changes.")
                    head("Shortcuts")
                    Note("Control-Option-L opens the lyrics, F switches full screen on or off, C the cover page, S chooses a song, G switches the edge light, D the lyrics over the desktop, M swaps two screens.")
                }
            }.padding(.horizontal, 24).padding(.bottom, 24)
        }
        .frame(width: 500, height: min(700, (NSScreen.main?.visibleFrame.height ?? 800) - 60)).background(Color.ink).environment(\.colorScheme, .dark).tint(.lit)
        .onReceive(NotificationCenter.default.publisher(for: NSApplication.didChangeScreenParametersNotification)) { _ in screens = NSScreen.screens }
    }
}

/// The small player: the cover with its light, and the buttons. A click on the cover lets it fill the window.
struct SmallPlayer: View {
    @ObservedObject private var model = PlayerModel.shared
    @State private var large = false
    let lyrics: () -> Void, songs: () -> Void, settings: () -> Void
    private var player: Player { .shared }

    var body: some View {
        GeometryReader { g in
            let side = large ? max(g.size.width, g.size.height) : min(g.size.width - 90, g.size.height - 300), pair = player.colours
            ZStack(alignment: .bottom) {
                Color(.sRGB, red: 0.051, green: 0.047, blue: 0.071)
                if !large {
                    // The light behind the cover
                    Ellipse().fill(RadialGradient(colors: [Color(pair.a).opacity(0.6), Color(pair.b).opacity(0.22), .clear], center: .center, startRadius: side * 0.3, endRadius: side * 0.85)).frame(width: side * 1.7, height: side * 1.7).position(x: g.size.width / 2, y: 60 + side / 2).allowsHitTesting(false)
                }
                cover(side).position(x: g.size.width / 2, y: large ? g.size.height / 2 : 60 + side / 2)
                if large { LinearGradient(colors: [.clear, .black.opacity(0.85), .black.opacity(0.94)], startPoint: UnitPoint(x: 0.5, y: 0.4), endPoint: .bottom).allowsHitTesting(false) }
                VStack(spacing: 4) {
                    Text(player.track?.title ?? "Nothing playing").font(.system(size: 24, weight: .bold, design: .rounded)).foregroundColor(.white).lineLimit(1)
                    Text(player.track?.artist ?? "Play a song in Spotify or Apple Music").font(.system(size: 15)).foregroundColor(.white.opacity(0.72)).lineLimit(1)
                    HStack(spacing: 18) {
                        Button { player.skip(-1) } label: { Image(systemName: "backward.fill") }.buttonStyle(IconButton(size: 50)).help("Previous")
                        Button { player.toggle() } label: { Image(systemName: player.clock.playing ? "pause.fill" : "play.fill") }.buttonStyle(IconButton(size: 66)).help("Play or pause")
                        Button { player.skip(1) } label: { Image(systemName: "forward.fill") }.buttonStyle(IconButton(size: 50)).help("Next")
                    }.padding(.top, 18)
                    HStack(spacing: 8) {
                        Button("Lyrics", action: lyrics)
                        Button("Songs", action: songs)
                        Button(action: settings) { Image(systemName: "gearshape.fill") }.help("Settings")
                    }.buttonStyle(GlassButton()).padding(.top, 16)
                }.padding(.horizontal, 28).padding(.bottom, 28)
            }.frame(width: g.size.width, height: g.size.height).clipped()
        }
        .ignoresSafeArea().frame(minWidth: 340, idealWidth: 400, maxWidth: .infinity, minHeight: 520, idealHeight: 620, maxHeight: .infinity).environment(\.colorScheme, .dark)
    }

    private func cover(_ side: CGFloat) -> some View {
        ZStack {
            Color(.sRGB, red: 0.106, green: 0.10, blue: 0.14)
            if let art = player.art { Image(art, scale: 1, label: Text("Album art")).resizable().aspectRatio(contentMode: .fill) } else { Image(systemName: "music.note").font(.system(size: 72)).foregroundColor(.white.opacity(0.25)) }
        }
        .frame(width: max(1, side), height: max(1, side)).clipShape(RoundedRectangle(cornerRadius: large ? 0 : 16)).contentShape(Rectangle())
        .onTapGesture { withAnimation(.easeInOut(duration: 0.45)) { large.toggle() } }.help(large ? "Make the cover smaller" : "Make the cover fill the window")
    }
}
