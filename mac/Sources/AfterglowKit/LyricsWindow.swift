import AppKit

/// A button that is exactly as large as asked, without the room macOS leaves for a shadow.
private final class RoundButton: NSButton {
    override var alignmentRectInsets: NSEdgeInsets { NSEdgeInsetsZero }
}

/// Fills one screen. Moving the mouse shows the buttons, scrolling turns the songs around the moon, Esc closes it.
public final class LyricsWindow: NSWindow {
    let words = LyricsView(frame: .zero)
    private let bar = NSStackView(), shift = NSTextField(labelWithString: ""), play: NSButton = RoundButton()
    private var hide: Timer?
    private let list: SongList
    let wheel: MoonWheel
    private var over = false
    /// Opens the window for choosing a song, with something that went wrong if there is any.
    public var wantsSongs: (String?) -> Void = { _ in }
    public var closed: () -> Void = {}

    public init(screen: NSScreen, list: SongList = .shared) {
        self.list = list
        wheel = MoonWheel(screen: screen.frame.size)
        super.init(contentRect: screen.frame, styleMask: .borderless, backing: .buffered, defer: false)
        backgroundColor = .black
        isReleasedWhenClosed = false
        collectionBehavior = [.fullScreenPrimary, .managed]
        animationBehavior = .utilityWindow
        acceptsMouseMovedEvents = true
        let root = NSView(frame: NSRect(origin: .zero, size: screen.frame.size))
        words.frame = root.bounds
        words.autoresizingMask = [.width, .height]
        root.addSubview(words)
        root.addSubview(wheel)
        buildBar(root)
        contentView = root
        root.addTrackingArea(NSTrackingArea(rect: .zero, options: [.mouseMoved, .activeAlways, .inVisibleRect], owner: self))
        setFrame(screen.frame, display: false)
        wheel.clicked = { [weak self] song, ahead in self?.play(song, ahead) }
        list.viewers += 1
        list.watchers.append { [weak self] in self?.songsChanged() }
        songsChanged()
    }

    /// The songs around the moon, unless the person has switched them off.
    public static var moon: Bool {
        get { UserDefaults.standard.object(forKey: "moon") as? Bool ?? true }
        set { UserDefaults.standard.set(newValue, forKey: "moon") }
    }

    public func songsChanged() {
        if over { return }
        let on = Self.moon
        wheel.colour = Player.shared.colours.a.forText
        wheel.set(on ? list.items : [], on ? list.place : nil, demo: Player.shared.demo != nil)
        words.aside = wheel.radius * 1.06
        barLeft?.constant = words.aside + 16
    }

    private func play(_ song: Spotify.Song, _ ahead: Bool) {
        Task { @MainActor in if let problem = await list.play(song, ahead: ahead), !over { wantsSongs(problem) } }
    }
    private var barLeft: NSLayoutConstraint?
    var barFrame: CGRect { bar.frame }

    /// Over the menu bar and the Dock, or level with other windows.
    var onTop = false { didSet { level = onTop ? NSWindow.Level(rawValue: NSWindow.Level.mainMenu.rawValue + 1) : .normal } }

    public override var canBecomeKey: Bool { true }
    public override var canBecomeMain: Bool { true }

    private func buildBar(_ root: NSView) {
        func button(_ symbol: String, _ name: String, _ size: CGFloat, _ action: Selector, _ b: NSButton = RoundButton()) -> NSButton {
            b.image = NSImage(systemSymbolName: symbol, accessibilityDescription: name)?.withSymbolConfiguration(.init(pointSize: size * 0.4, weight: .semibold))
            b.toolTip = name
            return style(b, size, size, action)
        }
        func label(_ text: String, _ tip: String, _ action: Selector) -> NSButton {
            let b = RoundButton()
            b.title = text; b.font = .systemFont(ofSize: 14, weight: .semibold); b.toolTip = tip
            return style(b, CGFloat(text.count) * 9 + 30, 40, action)
        }
        func style(_ b: NSButton, _ w: CGFloat, _ h: CGFloat, _ action: Selector) -> NSButton {
            b.isBordered = false; b.contentTintColor = .white; b.wantsLayer = true
            b.layer?.backgroundColor = CGColor(srgbRed: 0.17, green: 0.165, blue: 0.2, alpha: 0.9); b.layer?.cornerRadius = h / 2
            b.target = self; b.action = action; b.refusesFirstResponder = true
            b.translatesAutoresizingMaskIntoConstraints = false
            NSLayoutConstraint.activate([b.widthAnchor.constraint(equalToConstant: w), b.heightAnchor.constraint(equalToConstant: h)])
            return b
        }
        shift.textColor = .white; shift.font = .monospacedDigitSystemFont(ofSize: 14, weight: .medium); shift.alignment = .center
        shift.widthAnchor.constraint(equalToConstant: 60).isActive = true
        let items: [NSView] = [
            button("backward.fill", "Previous song", 44, #selector(previousSong)), button("play.fill", "Play or pause", 56, #selector(playPause), play), button("forward.fill", "Next song", 44, #selector(nextSong)),
            label("Sooner", "Lyrics 0.1 s sooner (left arrow)", #selector(sooner)), shift, label("Later", "Lyrics 0.1 s later (right arrow)", #selector(later)), label("Songs", "Choose a song on Spotify (S)", #selector(songs)), label("Close", "Close (Esc)", #selector(leave)),
        ]
        items.forEach(bar.addArrangedSubview)
        bar.spacing = 12; bar.setCustomSpacing(36, after: items[2]); bar.setCustomSpacing(36, after: items[5])
        bar.alignment = .centerY
        bar.alphaValue = 0
        bar.translatesAutoresizingMaskIntoConstraints = false
        root.addSubview(bar)
        // In the middle, but never over the songs around the moon
        let middle = bar.centerXAnchor.constraint(equalTo: root.centerXAnchor), left = bar.leadingAnchor.constraint(greaterThanOrEqualTo: root.leadingAnchor, constant: 16)
        // Weaker than the size of the window, or macOS would make the window wider than the screen instead
        middle.priority = .init(400); left.priority = .init(450)
        barLeft = left
        NSLayoutConstraint.activate([middle, left, bar.bottomAnchor.constraint(equalTo: root.bottomAnchor, constant: -56)])
    }

    @objc private func previousSong() { Player.shared.skip(-1); wake() }
    @objc private func nextSong() { Player.shared.skip(1); wake() }
    @objc private func playPause() { Player.shared.toggle(); wake() }
    @objc private func sooner() { Player.shared.shiftLyrics(0.1); wake() }
    @objc private func later() { Player.shared.shiftLyrics(-0.1); wake() }
    @objc private func songs() { wantsSongs(nil) }
    @objc func leave() { close() }

    public func refresh() {
        let on = Player.shared.clock.playing
        play.image = NSImage(systemSymbolName: on ? "pause.fill" : "play.fill", accessibilityDescription: on ? "Pause" : "Play")?.withSymbolConfiguration(.init(pointSize: 22, weight: .semibold))
        shift.stringValue = String(format: "%+.1f s", Player.shared.offset)
        wheel.colour = Player.shared.colours.a.forText
        words.refresh()
    }

    public override func mouseMoved(with event: NSEvent) {
        wake()
        (wheel.target(wheel.convert(event.locationInWindow, from: nil)) != nil ? NSCursor.pointingHand : NSCursor.arrow).set()
    }

    /// One notch of a mouse wheel is one song. On a trackpad the songs follow the fingers.
    public override func scrollWheel(with event: NSEvent) {
        let by = event.scrollingDeltaY
        if by == 0 { return }
        wheel.turn(event.hasPreciseScrollingDeltas ? -Double(by) / 40 : by < 0 ? 1 : -1)
    }

    /// Shows the buttons for a moment.
    func wake() {
        fade(1)
        hide?.invalidate()
        hide = Timer.scheduledTimer(withTimeInterval: 3, repeats: false) { [weak self] _ in
            guard let self, self.isVisible else { return }
            self.fade(0)
            if self.isKeyWindow { NSCursor.setHiddenUntilMouseMoves(true) }
        }
    }

    private func fade(_ to: CGFloat) { NSAnimationContext.runAnimationGroup { $0.duration = 0.25; bar.animator().alphaValue = to } }

    public override func keyDown(with event: NSEvent) {
        switch event.keyCode {
        case 53: close()
        case 49: Player.shared.toggle()
        case 123: sooner()
        case 124: later()
        case 125: wheel.turn(1)
        case 126: wheel.turn(-1)
        case 36, 76: wheel.choose()
        case 1: songs()
        default: super.keyDown(with: event)
        }
    }

    public override func close() {
        if !over { over = true; list.viewers -= 1 }
        words.stop()
        wheel.stop()
        hide?.invalidate()
        super.close()
        closed()
    }
}
