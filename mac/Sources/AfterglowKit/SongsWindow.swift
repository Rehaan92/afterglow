import AppKit

/// For choosing a song without opening Spotify: a search box, the songs to come and the ones that have played. A click plays one and leads to its lyrics.
public final class SongsWindow: NSWindow, NSTableViewDataSource, NSTableViewDelegate, NSSearchFieldDelegate {
    struct Line: Equatable { var song: Spotify.Song, ahead: Bool }
    enum Row: Equatable { case head(String), song(Line) }

    private let list: SongList
    private var spotify: Spotify { list.spotify }
    private var player: Player { list.player }
    let box = NSSearchField(), table = SongTable()
    private let message = SongsWindow.label("", 13), setup = NSStackView(), steps = SongsWindow.label("", 13)
    let client = NSTextField()
    private var first: [NSView] = [], connect: NSButton!
    private let cover = NSImageView(), title2 = SongsWindow.label("", 13, .semibold), artist = SongsWindow.label("", 12), play = NSButton()
    private let scroll = NSScrollView()
    private(set) var rows: [Row] = []
    private var found: [Spotify.Song] = [], asked = "", search = 0, typing: Timer?, busy = false, over = false
    /// How long the typing has to pause before Spotify is asked. Spotify counts every search.
    var patience = 0.5
    public var closed: () -> Void = {}
    /// What the window says and what is missing, for the checks.
    var says: String { message.isHidden ? "" : message.stringValue }
    var missing: String? { setup.isHidden ? nil : steps.stringValue }
    var ready: Bool { !busy && typing == nil && !searching }
    private var searching = false, waited = false

    public init(_ list: SongList = .shared) {
        self.list = list
        super.init(contentRect: NSRect(x: 0, y: 0, width: 460, height: 680), styleMask: [.titled, .closable, .fullSizeContentView], backing: .buffered, defer: false)
        title = "Choose a song"
        titlebarAppearsTransparent = true
        isReleasedWhenClosed = false
        appearance = NSAppearance(named: .darkAqua)
        backgroundColor = NSColor(srgbRed: 0.075, green: 0.07, blue: 0.098, alpha: 1)
        build()
        list.viewers += 1
        list.watchers.append { [weak self] in self?.fill() }
        player.watchers.append { [weak self] in self?.showNow() }
        showNow()
        fill()
        center()
        initialFirstResponder = spotify.canPlay ? box : client
    }

    private static func label(_ text: String, _ size: CGFloat, _ weight: NSFont.Weight = .regular) -> NSTextField {
        let l = NSTextField(labelWithString: text)
        l.font = .systemFont(ofSize: size, weight: weight)
        l.lineBreakMode = .byTruncatingTail
        l.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
        return l
    }

    private func build() {
        box.placeholderString = "Search for a song or an artist"
        box.controlSize = .large; box.font = .systemFont(ofSize: 15)
        box.delegate = self
        for l in [message, steps] { l.lineBreakMode = .byWordWrapping; l.maximumNumberOfLines = 0; l.preferredMaxLayoutWidth = 420; l.isSelectable = l === steps }
        message.isHidden = true

        func button(_ name: String, _ action: Selector) -> NSButton { let b = NSButton(title: name, target: self, action: action); b.bezelStyle = .rounded; return b }
        client.placeholderString = "Client ID"
        client.target = self; client.action = #selector(login)
        client.stringValue = spotify.client ?? ""
        connect = button("Connect", #selector(login))
        connect.keyEquivalent = "\r"
        let links = NSStackView(views: [button("Open Spotify's page", #selector(dashboard)), button("Copy the address", #selector(copyAddress))]), entry = NSStackView(views: [client, connect])
        first = [links]
        setup.orientation = .vertical; setup.alignment = .leading; setup.spacing = 12
        [steps, links, entry].forEach(setup.addArrangedSubview)

        let column = NSTableColumn()
        column.resizingMask = .autoresizingMask
        table.addTableColumn(column)
        table.headerView = nil
        table.backgroundColor = .clear
        table.style = .plain
        table.intercellSpacing = .zero
        table.dataSource = self; table.delegate = self
        table.target = self; table.action = #selector(clickedRow)
        table.enter = { [weak self] in guard let self else { return }; self.choose(self.table.selectedRow) }
        table.setAccessibilityLabel("Songs")
        scroll.documentView = table
        scroll.drawsBackground = false
        scroll.hasVerticalScroller = true
        scroll.setContentHuggingPriority(.init(1), for: .vertical)

        // What plays now, with the usual buttons
        Self.round(cover)
        artist.textColor = .secondaryLabelColor
        func symbol(_ b: NSButton, _ s: String, _ name: String, _ action: Selector) {
            b.image = NSImage(systemSymbolName: s, accessibilityDescription: name)?.withSymbolConfiguration(.init(pointSize: 17, weight: .semibold))
            b.isBordered = false; b.toolTip = name; b.target = self; b.action = action
            b.widthAnchor.constraint(equalToConstant: 34).isActive = true
        }
        let before = NSButton(), after = NSButton()
        symbol(before, "backward.fill", "Previous song", #selector(previousSong)); symbol(play, "play.fill", "Play or pause", #selector(playPause)); symbol(after, "forward.fill", "Next song", #selector(nextSong))
        let names = NSStackView(views: [title2, artist])
        names.orientation = .vertical; names.alignment = .leading; names.spacing = 2
        names.setHuggingPriority(.init(1), for: .horizontal)
        let foot = NSStackView(views: [cover, names, before, play, after])
        foot.spacing = 8; foot.setCustomSpacing(12, after: cover)
        let line = NSBox(); line.boxType = .separator

        let all = NSStackView(views: [box, message, setup, scroll, line, foot])
        all.orientation = .vertical; all.alignment = .leading; all.spacing = 12
        all.edgeInsets = NSEdgeInsets(top: 40, left: 20, bottom: 14, right: 20)
        all.translatesAutoresizingMaskIntoConstraints = false
        let root = NSView()
        root.addSubview(all)
        contentView = root
        NSLayoutConstraint.activate([
            all.topAnchor.constraint(equalTo: root.topAnchor), all.bottomAnchor.constraint(equalTo: root.bottomAnchor), all.leadingAnchor.constraint(equalTo: root.leadingAnchor), all.trailingAnchor.constraint(equalTo: root.trailingAnchor),
            root.widthAnchor.constraint(equalToConstant: 460), root.heightAnchor.constraint(equalToConstant: 680), client.widthAnchor.constraint(equalToConstant: 300),
        ])
        for v in [box, message, setup, scroll, line, foot] as [NSView] { v.widthAnchor.constraint(equalTo: all.widthAnchor, constant: -40).isActive = true }
    }

    static func round(_ v: NSImageView) {
        v.wantsLayer = true
        v.layer?.cornerRadius = 4; v.layer?.masksToBounds = true
        v.layer?.backgroundColor = CGColor(srgbRed: 0.18, green: 0.17, blue: 0.22, alpha: 1)
        v.contentTintColor = NSColor(white: 1, alpha: 0.6)
        v.imageScaling = .scaleProportionallyDown
        NSLayoutConstraint.activate([v.widthAnchor.constraint(equalToConstant: 44), v.heightAnchor.constraint(equalToConstant: 44)])
    }

    static func picture(_ image: CGImage?) -> NSImage? { image.map { NSImage(cgImage: $0, size: NSSize(width: 44, height: 44)) } ?? NSImage(systemSymbolName: "music.note", accessibilityDescription: nil)?.withSymbolConfiguration(.init(pointSize: 18, weight: .regular)) }

    /// Shows what went wrong, or nothing.
    func tell(_ text: String?) { message.stringValue = text ?? ""; message.isHidden = text == nil }

    private func showNow() {
        if over { return }
        title2.stringValue = player.track?.title ?? "Nothing is playing"
        artist.stringValue = player.track?.artist ?? ""
        artist.isHidden = artist.stringValue.isEmpty
        cover.image = Self.picture(player.art)
        play.image = NSImage(systemSymbolName: player.clock.playing ? "pause.fill" : "play.fill", accessibilityDescription: player.clock.playing ? "Pause" : "Play")?.withSymbolConfiguration(.init(pointSize: 21, weight: .semibold))
    }

    @objc private func previousSong() { player.skip(-1) }
    @objc private func nextSong() { player.skip(1) }
    @objc private func playPause() { player.toggle() }

    // Connecting

    private static let how = """
    To choose songs here, connect Afterglow to your Spotify once. It is free, but you need Spotify Premium.

    1. Open Spotify's page for apps with the button below, and log in there.
    2. Choose Create app. Give it any name and description. As the Redirect URI, enter \(Spotify.redirect) and choose Add. Tick Web API, then choose Save.
    3. Copy the Client ID that the page shows, and paste it below.

    Your browser then opens Spotify's own page, where you press Agree. Afterglow never sees your password.
    """

    @objc private func dashboard() { if let u = URL(string: "https://developer.spotify.com/dashboard/create") { NSWorkspace.shared.open(u) } }
    @objc private func copyAddress() { NSPasteboard.general.clearContents(); NSPasteboard.general.setString(Spotify.redirect, forType: .string); tell("Copied: \(Spotify.redirect)") }
    @objc private func login() { tell(nil); let id = client.stringValue; Task { await spotify.connect(id) } }

    // The lists

    private func fill() {
        if over { return }
        let can = spotify.canPlay
        // Back from the browser
        if waited, !spotify.waiting, isVisible { NSApp.activate(ignoringOtherApps: true); makeKeyAndOrderFront(nil); makeFirstResponder(can ? box : client) }
        waited = spotify.waiting
        setup.isHidden = can
        box.isEnabled = can
        steps.stringValue = (spotify.problem.map { $0 + "\n\n" } ?? "") + (spotify.waiting ? "Waiting for you to press Agree on Spotify's page in your browser\u{2026}" : Self.how)
        first.forEach { $0.isHidden = spotify.waiting }
        connect.title = spotify.waiting ? "Open the page again" : "Connect"

        var next: [Row] = []
        func add(_ head: String, _ songs: [Spotify.Song], ahead: Bool) { if !songs.isEmpty { next.append(.head(head)); next += songs.map { .song(Line(song: $0, ahead: ahead)) } } }
        if can, !asked.isEmpty { add("Found on Spotify", found, ahead: false) }
        else if can {
            add("Up next on Spotify", player.demo == nil ? list.next : [], ahead: true)
            let before = list.place ?? list.items.count - list.next.count
            add("Played before", player.demo == nil ? list.items.prefix(max(0, before)).reversed() : [], ahead: false)
        }
        // The list stays as it is, with the place and the keyboard where they are, unless something in it has changed.
        if next == rows { return }
        rows = next
        table.reloadData()
    }

    public func controlTextDidChange(_ n: Notification) {
        guard n.object as? NSSearchField === box else { return }
        typed()
    }

    func typed() {
        typing?.invalidate(); typing = nil
        search += 1; searching = false
        tell(nil)
        if box.stringValue.trimmingCharacters(in: .whitespaces).isEmpty { found = []; asked = ""; fill(); return }
        let t = Timer(timeInterval: patience, repeats: false) { [weak self] _ in self?.look() }
        RunLoop.main.add(t, forMode: .common)
        typing = t
    }

    private func look() {
        typing?.invalidate(); typing = nil
        let words = box.stringValue.trimmingCharacters(in: .whitespaces)
        if words.isEmpty || !spotify.canPlay { return }
        search += 1; searching = true
        let mine = search
        Task { @MainActor in
            let (songs, problem) = await spotify.search(words)
            // The person has typed on, or closed the window.
            if mine != search || over { return }
            searching = false
            found = songs; asked = words
            tell(problem ?? (songs.isEmpty ? "Spotify found nothing. Try other words." : nil))
            fill()
            if !rows.isEmpty { table.scrollRowToVisible(0) }
        }
    }

    public func control(_ control: NSControl, textView: NSTextView, doCommandBy command: Selector) -> Bool {
        guard control === box else { return false }
        if command == #selector(NSResponder.cancelOperation(_:)) {
            if box.stringValue.isEmpty { close() } else { box.stringValue = ""; typed() }
            return true
        }
        guard command == #selector(NSResponder.insertNewline(_:)) || command == #selector(NSResponder.moveDown(_:)) else { return false }
        if typing != nil, command == #selector(NSResponder.insertNewline(_:)) { look(); return true }
        if let i = rows.firstIndex(where: { if case .song = $0 { return true }; return false }) { table.selectRowIndexes([i], byExtendingSelection: false); makeFirstResponder(table) }
        return true
    }

    public func numberOfRows(in tableView: NSTableView) -> Int { rows.count }
    public func tableView(_ tableView: NSTableView, heightOfRow row: Int) -> CGFloat { if case .head = rows[row] { return 38 }; return 56 }
    public func tableView(_ tableView: NSTableView, shouldSelectRow row: Int) -> Bool { if case .head = rows[row] { return false }; return true }

    public func tableView(_ tableView: NSTableView, viewFor tableColumn: NSTableColumn?, row: Int) -> NSView? {
        let cell = NSTableCellView()
        func pin(_ v: NSView, bottom: Bool) {
            v.translatesAutoresizingMaskIntoConstraints = false
            cell.addSubview(v)
            NSLayoutConstraint.activate([v.leadingAnchor.constraint(equalTo: cell.leadingAnchor, constant: 6), v.trailingAnchor.constraint(lessThanOrEqualTo: cell.trailingAnchor, constant: -8), bottom ? v.bottomAnchor.constraint(equalTo: cell.bottomAnchor, constant: -6) : v.centerYAnchor.constraint(equalTo: cell.centerYAnchor)])
        }
        switch rows[row] {
        case .head(let text): pin(Self.label(text, 14, .semibold), bottom: true)
        case .song(let line):
            let image = NSImageView(), name = Self.label(line.song.title, 13, .semibold), by = Self.label(line.song.artist, 12)
            Self.round(image)
            image.image = Self.picture(line.song.picture)
            by.textColor = .secondaryLabelColor
            let words = NSStackView(views: line.song.artist.isEmpty ? [name] : [name, by])
            words.orientation = .vertical; words.alignment = .leading; words.spacing = 2
            let all = NSStackView(views: [image, words])
            all.spacing = 12
            pin(all, bottom: false)
            cell.setAccessibilityLabel(line.song.artist.isEmpty ? "Play \(line.song.title)" : "Play \(line.song.title) by \(line.song.artist)")
        }
        return cell
    }

    @objc private func clickedRow() { choose(table.clickedRow) }

    func choose(_ row: Int) {
        guard rows.indices.contains(row), case .song(let line) = rows[row], !busy else { return }
        busy = true
        table.alphaValue = 0.55
        tell("Starting \u{201C}\(line.song.title)\u{201D}\u{2026}")
        Task { @MainActor in
            let problem = await list.play(line.song, ahead: line.ahead)
            busy = false
            table.alphaValue = 1
            // When it plays, the app closes this window and shows the lyrics.
            if !over { tell(problem) }
        }
    }

    public override func cancelOperation(_ sender: Any?) { close() }

    public override func close() {
        super.close()
        if over { return }
        over = true
        typing?.invalidate(); typing = nil
        list.viewers -= 1
        closed()
    }
}

/// Return plays the selected song.
final class SongTable: NSTableView {
    var enter: () -> Void = {}
    override func keyDown(with event: NSEvent) { if event.keyCode == 36 || event.keyCode == 76 { enter() } else { super.keyDown(with: event) } }
}
