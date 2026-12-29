import SwiftUI

/// The window of the Spotify DJ.
struct DjPane: View {
    @ObservedObject private var deck = Deck.shared
    @ObservedObject private var model = PlayerModel.shared
    @ObservedObject private var settings = Settings.shared
    @State private var kind: Deck.Mode = .queue
    @State private var chosen: String?
    @State private var newName = ""
    @State private var said = ""
    @State private var open: String?

    private var book: DjBook { deck.book }
    private var now: Card? { deck.current?.card }
    private var set: SongSet? { book.set(chosen) ?? book.sets.first }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 14) {
                Segments(choices: [("Follow my Spotify queue", Deck.Mode.queue), ("My sets", .set), ("Random mix", .mix)], value: $kind)
                nowCard
                if let now { box { CardEditor(card: now) { deck.rethink() } } }
                switch kind {
                case .set: box { sets }
                case .mix: box { mix }
                default: EmptyView()
                }
                nextUp
                box { how }
            }.padding(22)
        }
        .frame(width: 600, height: min(780, (NSScreen.main?.visibleFrame.height ?? 800) - 60)).background(Color.ink).environment(\.colorScheme, .dark).tint(.lit)
        .onAppear { if deck.on { kind = deck.mode }; chosen = deck.party ?? book.sets.first?.name }
    }

    private func box<V: View>(@ViewBuilder _ content: () -> V) -> some View {
        VStack(alignment: .leading, spacing: 8, content: content).padding(16).frame(maxWidth: .infinity, alignment: .leading).background(RoundedRectangle(cornerRadius: 14).fill(Color.white.opacity(0.055)))
    }
    private func head(_ text: String) -> some View { Text(text).font(.system(size: 15, weight: .bold)).foregroundColor(.white) }

    // ---- what plays ----

    private var idle: (String, String) {
        switch kind {
        case .set: return ("Your DJ set on Spotify", "The DJ picks the next song, plays its best part and moves on.")
        case .mix: return ("A random mix", "Songs and ready-made mashups in your languages, one after another.")
        default: return ("Your own Spotify queue", "The song that plays goes on, then the DJ takes your queue song by song. It changes nothing in it.")
        }
    }

    private var nowCard: some View {
        box {
            HStack(alignment: .top, spacing: 16) {
                Cover(image: now.flatMap(book.cover), side: 112)
                VStack(alignment: .leading, spacing: 4) {
                    Text(now?.title ?? (deck.changing ? "Starting\u{2026}" : idle.0)).font(.system(size: 20, weight: .bold, design: .rounded)).foregroundColor(.white).lineLimit(2)
                    Text(now?.artist ?? idle.1).font(.system(size: 13)).foregroundColor(.white.opacity(0.7)).fixedSize(horizontal: false, vertical: true)
                    if let c = deck.current { Text("Chosen because: \(c.why)").font(.system(size: 12)).foregroundColor(.white.opacity(0.55)) }
                    TimelineView(.periodic(from: .now, by: 0.5)) { _ in progress }
                }.frame(maxWidth: .infinity, alignment: .leading)
            }
            HStack(spacing: 8) {
                if deck.on, deck.mode == kind { Button("Stop") { deck.stop() } } else { Button("Start", action: start).keyboardShortcut(.defaultAction) }
                if deck.on {
                    Button("Skip") { deck.skip() }.disabled(deck.changing).help("To the next song now (Control-Option-N)")
                    if deck.mode != .queue { Button("Change next song") { deck.changeNext() }.disabled(deck.next.isEmpty) }
                    Button("Key part starts here") { deck.keyHere(); said = "Saved. From now on the DJ starts this song here." }.disabled(deck.changing || now == nil).help("When the best part of this song begins, press this. The DJ remembers it.")
                }
            }.buttonStyle(GlassButton()).padding(.top, 4)
            Note(deck.note ?? (deck.on ? (deck.changing ? "On the way to the next song\u{2026}" : said) : said.isEmpty ? (kind == .queue ? "Put on a playlist in Spotify first, then press Start." : "Spotify plays the music.") : said))
        }
    }

    private func start() {
        said = ""
        switch kind {
        case .set:
            if let set, !set.songs.isEmpty { deck.start(set: set.name) } else { said = "First copy songs in Spotify and paste them here, with the three steps below." }
        case .mix: deck.startMix()
        default: deck.startQueue()
        }
    }

    @ViewBuilder private var progress: some View {
        if deck.on, !deck.changing, let now, deck.ends.isFinite {
            let done = min(1, max(0, (deck.position - deck.starts) / max(1, deck.ends - deck.starts)))
            VStack(alignment: .leading, spacing: 4) {
                GeometryReader { g in
                    ZStack(alignment: .leading) { Capsule().fill(Color.white.opacity(0.14)); Capsule().fill(Color.lit).frame(width: g.size.width * done) }
                }.frame(height: 5)
                Text(!Player.shared.clock.playing ? "Paused. Press play to go on." : "\(settings.choices.djSeconds == 0 ? "Whole song" : now.keyFrom == 3 ? "Your key part" : now.keyFrom == 2 ? "Key part, found by its chorus" : "Key part, a first guess"): \(time(deck.starts)) to \(time(deck.ends)). Next song in \(time(max(0, deck.ends - deck.position)))")
                    .font(.system(size: 11).monospacedDigit()).foregroundColor(.white.opacity(0.6)).fixedSize(horizontal: false, vertical: true)
            }.padding(.top, 6)
        }
    }
    private func time(_ s: Double) -> String { let n = Int(max(0, s)); return String(format: "%d:%02d", n / 60, n % 60) }

    private var nextUp: some View {
        box {
            head("Next up")
            if deck.mode == .queue || !deck.on && kind == .queue { Note("The order is the one in your Spotify queue, which only Spotify knows. Songs with 1 star are skipped.") }
            else if deck.next.isEmpty { Note(deck.on ? "The DJ is choosing\u{2026}" : "Press Start. The DJ shows here what it has chosen and why.") }
            ForEach(deck.next.prefix(6)) { p in
                HStack(spacing: 10) {
                    Cover(image: book.cover(p.card), side: 36)
                    VStack(alignment: .leading, spacing: 1) {
                        Text(name(p.card)).font(.system(size: 13, weight: .semibold)).foregroundColor(.white).lineLimit(1)
                        Text(p.why).font(.system(size: 11)).foregroundColor(.white.opacity(0.55)).lineLimit(1)
                    }.frame(maxWidth: .infinity, alignment: .leading)
                    Button("Play now") { deck.playNow(p.card) }.buttonStyle(GlassButton(small: true)).disabled(deck.changing)
                    Button { deck.drop(p) } label: { Image(systemName: "xmark") }.buttonStyle(IconButton(size: 24)).help("Not this one").accessibilityLabel("Not this one")
                }
            }
        }
    }

    private func name(_ c: Card) -> String {
        if c.known { return c.artist.isEmpty ? c.title : "\(c.title)  \u{B7}  \(c.artist)" }
        let list = book.set(deck.party)?.songs.contains(c.link ?? "") == true ? book.set(deck.party) : set
        return "Song \((list?.songs.firstIndex(of: c.link ?? "") ?? 0) + 1), not played yet"
    }

    // ---- sets ----

    @ViewBuilder private var sets: some View {
        head("My sets")
        if !book.sets.isEmpty { Segments(choices: book.sets.map { ($0.name, $0.name) }, columns: 3, value: Binding(get: { set?.name ?? "" }, set: { chosen = $0; open = nil })) }
        HStack(spacing: 8) {
            TextField("Name of a new set, such as Party", text: $newName).textFieldStyle(.roundedBorder).onSubmit(make)
            Button("New set", action: make).buttonStyle(GlassButton())
        }
        VStack(alignment: .leading, spacing: 2) {
            Note("1. Open a playlist in the Spotify app and click one of its songs.")
            Note("2. Press Command-A to select all songs, then Command-C to copy them.")
            Note("3. Come back here and press Paste songs.")
        }
        HStack(spacing: 8) {
            Button("Paste songs", action: paste)
            if let set { Button("Delete this set") { book.delete(set.name); chosen = book.sets.first?.name; said = "The set \(set.name) is deleted. Your ratings are kept."; deck.rethink() } }
        }.buttonStyle(GlassButton())
        if let set {
            Text("\(set.name): \(set.songs.count) \(set.songs.count == 1 ? "song" : "songs")").font(.system(size: 13, weight: .semibold)).foregroundColor(.white).padding(.top, 4)
            LazyVStack(alignment: .leading, spacing: 6) {
                ForEach(Array(book.cards(set.name).enumerated()), id: \.element.file) { n, c in row(n, c, set.name) }
            }
        }
    }

    private func row(_ n: Int, _ c: Card, _ name: String) -> some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack(spacing: 10) {
                Cover(image: book.cover(c), side: 32)
                Button { open = open == c.file ? nil : c.file } label: {
                    VStack(alignment: .leading, spacing: 1) {
                        Text(c.known ? c.title : "Song \(n + 1)").font(.system(size: 13, weight: .medium)).foregroundColor(.white).lineLimit(1)
                        Text(c.known ? c.artist : "Gets its name when it first plays").font(.system(size: 11)).foregroundColor(.white.opacity(0.55)).lineLimit(1)
                    }.frame(maxWidth: .infinity, alignment: .leading).contentShape(Rectangle())
                }.buttonStyle(.plain).help("Stars, mood and energy")
                if c.rating > 0 { Text(String(repeating: "\u{2605}", count: c.rating)).font(.system(size: 11)).foregroundColor(.lit) }
                if deck.mode == .set, deck.party == name { Button("Play next") { deck.playNext(c) }.buttonStyle(GlassButton(small: true)) }
                Button { book.remove(c, from: name); deck.rethink() } label: { Image(systemName: "xmark") }.buttonStyle(IconButton(size: 24)).help("Take it out of this set").accessibilityLabel("Take it out of this set")
            }
            if open == c.file { CardEditor(card: c) { deck.rethink() }.padding(.leading, 42).padding(.bottom, 6) }
        }
    }

    private func make() {
        chosen = book.make(newName)
        newName = ""
        said = "Now copy songs in Spotify and paste them here."
        deck.rethink()
    }

    /// Only reads what was copied when the person presses the button.
    private func paste() {
        let found = DjBook.read(NSPasteboard.general.string(forType: .string) ?? "")
        if found.songs.isEmpty {
            said = found.lists > 0 ? "That is a link to a whole playlist or album. Open it in Spotify, click one song, press Command-A and Command-C, then paste again." : "No Spotify songs have been copied yet. Follow the three steps."
            return
        }
        let name = set?.name ?? book.make("My set")
        chosen = name
        let new = book.add(found.songs, to: name), old = found.songs.count - new + found.repeated
        said = "\(new) \(new == 1 ? "song" : "songs") added to \(name)." + (old > 0 ? " \(old) repeated \(old == 1 ? "link was" : "links were") left out." : "")
        deck.rethink()
    }

    // ---- the random mix ----

    @ViewBuilder private var mix: some View {
        let mine = settings.choices.djLanguages
        head("Random mix")
        Segments(choices: [("Songs and mashups", MixKind.both), ("Only songs", .songs), ("Only mashups", .mashups)], value: $settings.choices.djMix)
        LazyVGrid(columns: Array(repeating: GridItem(.flexible(), spacing: 4), count: 5), spacing: 4) {
            ForEach(DjLanguage.all, id: \.name) { l in
                Chip(name: l.name, on: mine.contains(l.name)) { if mine.contains(l.name) { settings.choices.djLanguages.removeAll { $0 == l.name } } else { settings.choices.djLanguages.append(l.name) } }
            }
        }
        Note(mine.isEmpty ? "It plays songs in all languages. Click a language to hear only that one." : "It plays only \(mine.joined(separator: ", ")). Click one again to leave it out.")
        Note("This mix searches Spotify through its web service, so connect Spotify once under Songs. It plays its own songs in place of your queue. To keep your queue, use Follow my Spotify queue. Spotify lets no app mix its songs, so the mashups are ones that others have made.")
    }

    // ---- how it works ----

    @ViewBuilder private var how: some View {
        head("How the DJ works")
        Row(label: "Each song") { Segments(choices: [("30 s", 30), ("45 s", 45), ("75 s", 75), ("All of it", 0)], value: $settings.choices.djSeconds) }
        Row(label: "Mood") { Segments(choices: [("Time of day", 0)] + Vibe.allCases.map { ($0.name, $0.rawValue) }, columns: 3, value: $settings.choices.djMood) }
        Row(label: "Transition") { Segments(choices: HopKind.allCases.map { ($0.name, $0) }, columns: 4, value: $settings.choices.djHop) }
        Note("The mood is for My sets. Transitions show over the full-screen lyrics.")
        Note("Spotify plays all the music itself. The DJ only presses play, pause, next and jump, and never records or mixes a song, so there is a short silence between two songs. Your ratings stay on this Mac.")
    }
}

private struct Cover: View {
    let image: CGImage?, side: CGFloat
    var body: some View {
        ZStack {
            Color.white.opacity(0.08)
            if let image { Image(image, scale: 1, label: Text("Album art")).resizable().aspectRatio(contentMode: .fill) } else { Image(systemName: "music.note").font(.system(size: side * 0.36)).foregroundColor(.white.opacity(0.3)) }
        }.frame(width: side, height: side).clipShape(RoundedRectangle(cornerRadius: side * 0.09))
    }
}

private struct Chip: View {
    let name: String, on: Bool, act: () -> Void
    var body: some View {
        Button(action: act) {
            Text(name).font(.system(size: 12, weight: .medium)).lineLimit(1).minimumScaleFactor(0.7).foregroundColor(.white.opacity(on ? 1 : 0.75)).padding(.horizontal, 4).frame(maxWidth: .infinity, minHeight: 26)
                .background(RoundedRectangle(cornerRadius: 7).fill(on ? Color.lit.opacity(0.62) : Color.glass)).contentShape(Rectangle())
        }.buttonStyle(.plain).accessibilityAddTraits(on ? .isSelected : [])
    }
}

/// Stars, moods and energy of one song. A second click on the same star or number takes it away.
private struct CardEditor: View {
    let card: Card, changed: () -> Void
    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack(spacing: 6) {
                label("Stars")
                ForEach(1...5, id: \.self) { n in
                    Button { card.rating = card.rating == n ? 0 : n; changed() } label: { Image(systemName: n <= card.rating ? "star.fill" : "star").font(.system(size: 16)).foregroundColor(n <= card.rating ? .lit : .white.opacity(0.5)).frame(width: 24, height: 24).contentShape(Rectangle()) }
                        .buttonStyle(.plain).accessibilityLabel("\(n) \(n == 1 ? "star" : "stars")")
                }
                if card.rating == 1 { Text("The DJ leaves it out").font(.system(size: 11)).foregroundColor(.white.opacity(0.55)) }
            }
            HStack(spacing: 6) {
                label("Mood")
                ForEach(Vibe.allCases, id: \.rawValue) { v in Chip(name: v.name, on: card.vibes & v.rawValue != 0) { card.vibes ^= v.rawValue; changed() } }
            }
            HStack(spacing: 6) {
                label("Energy")
                ForEach(1...5, id: \.self) { n in Chip(name: "\(n)", on: card.energy == n) { card.energy = card.energy == n ? 0 : n; changed() } }
            }
        }
    }
    private func label(_ text: String) -> some View { Text(text).font(.system(size: 12)).foregroundColor(.white.opacity(0.7)).frame(width: 52, alignment: .leading) }
}
