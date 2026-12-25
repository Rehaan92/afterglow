import AppKit

/// A button that is exactly as large as asked, without the room macOS leaves for a shadow.
private final class RoundButton: NSButton {
    override var alignmentRectInsets: NSEdgeInsets { NSEdgeInsetsZero }
}

/// Fills one screen. Moving the mouse shows the buttons; Esc closes it.
public final class LyricsWindow: NSWindow {
    let words = LyricsView(frame: .zero)
    private let bar = NSStackView(), shift = NSTextField(labelWithString: ""), play: NSButton = RoundButton()
    private var hide: Timer?
    public var closed: () -> Void = {}

    public init(screen: NSScreen) {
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
        buildBar(root)
        contentView = root
        root.addTrackingArea(NSTrackingArea(rect: .zero, options: [.mouseMoved, .activeAlways, .inVisibleRect], owner: self))
        setFrame(screen.frame, display: false)
    }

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
            label("Sooner", "Lyrics 0.1 s sooner (left arrow)", #selector(sooner)), shift, label("Later", "Lyrics 0.1 s later (right arrow)", #selector(later)), label("Close", "Close (Esc)", #selector(leave)),
        ]
        items.forEach(bar.addArrangedSubview)
        bar.spacing = 12; bar.setCustomSpacing(36, after: items[2]); bar.setCustomSpacing(36, after: items[5])
        bar.alignment = .centerY
        bar.alphaValue = 0
        bar.translatesAutoresizingMaskIntoConstraints = false
        root.addSubview(bar)
        NSLayoutConstraint.activate([bar.centerXAnchor.constraint(equalTo: root.centerXAnchor), bar.bottomAnchor.constraint(equalTo: root.bottomAnchor, constant: -56)])
    }

    @objc private func previousSong() { Player.shared.skip(-1); wake() }
    @objc private func nextSong() { Player.shared.skip(1); wake() }
    @objc private func playPause() { Player.shared.toggle(); wake() }
    @objc private func sooner() { Player.shared.shiftLyrics(0.1); wake() }
    @objc private func later() { Player.shared.shiftLyrics(-0.1); wake() }
    @objc func leave() { close() }

    public func refresh() {
        let on = Player.shared.clock.playing
        play.image = NSImage(systemSymbolName: on ? "pause.fill" : "play.fill", accessibilityDescription: on ? "Pause" : "Play")?.withSymbolConfiguration(.init(pointSize: 22, weight: .semibold))
        shift.stringValue = String(format: "%+.1f s", Player.shared.offset)
        words.refresh()
    }

    public override func mouseMoved(with event: NSEvent) { wake() }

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
        default: super.keyDown(with: event)
        }
    }

    public override func close() {
        words.stop()
        hide?.invalidate()
        super.close()
        closed()
    }
}
