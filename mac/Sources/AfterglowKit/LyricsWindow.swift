import AppKit
import SwiftUI

/// A button that is exactly as large as asked, without the room macOS leaves for a shadow.
private final class RoundButton: NSButton {
    override var alignmentRectInsets: NSEdgeInsets { NSEdgeInsetsZero }
}

/// Fills one screen, or is a normal window. Moving the mouse shows the buttons, scrolling turns the songs around the moon, Esc closes the full-screen view.
public final class LyricsWindow: NSWindow {
    static let panelWidth: CGFloat = 400
    let words: LyricsView, role: ViewRole
    /// A normal window that can be moved and resized.
    let windowed: Bool
    private let home: NSScreen
    /// The screen it is on.
    var display: NSScreen { windowed ? screen ?? home : home }
    private let tools = NSStackView(), timing = NSStackView(), moved = NSTextField(labelWithString: "")
    private var full: NSButton!, toolsTop: NSLayoutConstraint?, toolsRight: NSLayoutConstraint?, wheelSize = CGSize.zero
    /// From the window to full screen, or back.
    var wantsFull: () -> Void = {}
    private let bar = NSStackView(), play: NSButton = RoundButton(), loud = NSSlider(value: 50, minValue: 0, maxValue: 100, target: nil, action: nil)
    private var page: NSButton!, swap: NSButton!, texts: [NSView] = [], jumps: [NSView] = [], volume: [NSView] = []
    private var hide: Timer?, panel: NSView?
    private let list: SongList, root: NSView
    private(set) var wheel: MoonWheel
    private var over = false, barLeft: NSLayoutConstraint?, barRight: NSLayoutConstraint?, barMiddle: NSLayoutConstraint?
    /// Opens the window for choosing a song, with something that went wrong if there is any.
    public var wantsSongs: (String?) -> Void = { _ in }
    public var wantsSettings: () -> Void = {}
    public var closed: () -> Void = {}
    /// The view that the preview in the Edit panel copies.
    var stage: () -> LyricsView? = { nil }

    private static let placeName = "Afterglow lyrics", leastWheel: CGFloat = 0.62

    /// The place of a new window: in the middle, clearly smaller than the screen.
    private static func start(_ screen: NSScreen) -> NSRect {
        let r = screen.visibleFrame, w = (r.width * 0.7).rounded(), h = (r.height * 0.72).rounded()
        return NSRect(x: (r.midX - w / 2).rounded(), y: (r.midY - h / 2).rounded(), width: w, height: h)
    }

    /// `behind`: under the icons of the desktop, as a wallpaper.
    init(screen: NSScreen, list: SongList = .shared, role: ViewRole = .lyrics, behind: Bool = false, windowed: Bool = false) {
        self.list = list; self.role = role; self.windowed = windowed
        home = screen
        let place = windowed ? Self.start(screen) : screen.frame
        words = LyricsView(frame: .zero, role: role)
        wheel = MoonWheel(screen: place.size, least: windowed ? Self.leastWheel : 0)
        root = NSView(frame: NSRect(origin: .zero, size: place.size))
        super.init(contentRect: place, styleMask: windowed ? [.titled, .closable, .miniaturizable, .resizable, .fullSizeContentView] : .borderless, backing: .buffered, defer: false)
        backgroundColor = .black
        isReleasedWhenClosed = false
        collectionBehavior = behind ? [.canJoinAllSpaces, .stationary, .ignoresCycle] : windowed ? [.fullScreenNone, .managed] : [.fullScreenPrimary, .managed]
        animationBehavior = behind ? .none : .utilityWindow
        acceptsMouseMovedEvents = !behind
        words.frame = root.bounds
        words.autoresizingMask = [.width, .height]
        root.addSubview(words)
        if role != .cover, role != .albumArt { root.addSubview(wheel) }
        if behind {
            ignoresMouseEvents = true
            level = NSWindow.Level(rawValue: Int(CGWindowLevelForKey(.desktopIconWindow)) - 1)
        } else {
            buildBar(root)
            root.addTrackingArea(NSTrackingArea(rect: .zero, options: [.mouseMoved, .activeAlways, .inVisibleRect], owner: self))
        }
        contentView = root
        wheelSize = place.size
        hearWheel()
        if windowed {
            title = "Afterglow"; titleVisibility = .hidden; titlebarAppearsTransparent = true
            appearance = NSAppearance(named: .darkAqua)
            minSize = NSSize(width: 760, height: 480)
            setFrame(place, display: false)
            setFrameUsingName(Self.placeName)
            setFrameAutosaveName(Self.placeName)
            // The green button does the same as the Full screen button.
            standardWindowButton(.zoomButton)?.target = self
            standardWindowButton(.zoomButton)?.action = #selector(turnFull)
            NotificationCenter.default.addObserver(self, selector: #selector(resized), name: NSWindow.didResizeNotification, object: self)
            NotificationCenter.default.addObserver(self, selector: #selector(resizeEnded), name: NSWindow.didEndLiveResizeNotification, object: self)
        } else { setFrame(screen.frame, display: false) }
        words.pageChanged = { [weak self] in self?.refreshBar() }
        list.viewers += 1
        list.watchers.append { [weak self] in self?.songsChanged() }
        // Behind other windows nobody sees it, so nothing is drawn.
        NotificationCenter.default.addObserver(self, selector: #selector(seen), name: NSWindow.didChangeOcclusionStateNotification, object: self)
        songsChanged()
        if windowed { fitWheel() }
    }

    private func hearWheel() { wheel.clicked = { [weak self] song, ahead in self?.play(song, ahead) } }

    @objc private func resized() { if over { return }; fitBar(); if !inLiveResize { fitWheel() } }
    @objc private func resizeEnded() { if !over { fitWheel() } }
    /// The songs around the moon are drawn for one size, so a window of another size gets new ones.
    private func fitWheel() {
        let size = root.bounds.size
        if size == wheelSize || wheel.superview == nil || size.width < 1 { return }
        wheelSize = size
        let old = wheel
        wheel = MoonWheel(screen: size, least: Self.leastWheel)
        root.addSubview(wheel, positioned: .above, relativeTo: words)
        old.stop()
        old.removeFromSuperview()
        hearWheel()
        songsChanged()
    }

    @objc private func seen() { words.asleep = suspended || !occlusionState.contains(.visible) }
    /// The Mac is locked or its screen is off.
    var suspended = false { didSet { if suspended != oldValue { seen() } } }

    func songsChanged() {
        if over { return }
        let on = Settings.shared.look.moon && wheel.superview != nil
        wheel.colour = Player.shared.shown.current.a.forText
        wheel.set(on ? list.items : [], on ? list.place : nil, demo: Player.shared.demo != nil)
        words.aside = wheel.radius * 1.06
        fitBar()
    }

    private func play(_ song: Spotify.Song, _ ahead: Bool) {
        Task { @MainActor in if let problem = await list.play(song, ahead: ahead), !over { wantsSongs(problem) } }
    }
    var barFrame: CGRect { root.layoutSubtreeIfNeeded(); return bar.frame }

    /// Over the menu bar and the Dock, or level with other windows.
    var onTop = false { didSet { if !ignoresMouseEvents { level = onTop && !windowed ? NSWindow.Level(rawValue: NSWindow.Level.mainMenu.rawValue + 1) : .normal } } }

    public override var canBecomeKey: Bool { !ignoresMouseEvents }
    public override var canBecomeMain: Bool { !ignoresMouseEvents }

    // ---- the buttons ----

    private func symbol(_ name: String, _ text: String, _ size: CGFloat) -> NSImage? { NSImage(systemSymbolName: name, accessibilityDescription: text)?.withSymbolConfiguration(.init(pointSize: size, weight: .semibold)) }

    private func buildBar(_ root: NSView) {
        func button(_ name: String, _ text: String, _ size: CGFloat, _ action: Selector, _ b: NSButton = RoundButton()) -> NSButton {
            b.image = symbol(name, text, size * 0.4)
            b.toolTip = text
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
        let back = button("gobackward.15", "15 seconds back", 40, #selector(jumpBack)), ahead = button("goforward.15", "15 seconds forward", 40, #selector(jumpAhead))
        let next = button("forward.fill", "Next song", 44, #selector(nextSong)), gear = button("gearshape.fill", "Settings", 40, #selector(openSettings))
        let speaker = NSImageView(image: symbol("speaker.wave.2.fill", "Volume", 14) ?? NSImage())
        speaker.contentTintColor = NSColor(white: 1, alpha: 0.75)
        loud.target = self; loud.action = #selector(volumeMoved); loud.refusesFirstResponder = true; loud.toolTip = "Volume of the music app"; loud.appearance = NSAppearance(named: .darkAqua)
        loud.widthAnchor.constraint(equalToConstant: 96).isActive = true
        page = label("Lyrics", "Cover or lyrics", #selector(turnPage)); swap = label("Swap", "The controls and the lyrics change places", #selector(swapScreens))
        let songs = label("Songs", "Choose a song on Spotify (S)", #selector(openSongs)), edit = label("Edit", "Change how everything looks (E)", #selector(openEdit)), leave = label("Close", "Close (Esc)", #selector(self.leave))
        jumps = [back, ahead]; volume = [speaker, loud]
        var items: [NSView] = [back, button("backward.fill", "Previous song", 44, #selector(previousSong)), button("play.fill", "Play or pause", 56, #selector(playPause), play), next, ahead, speaker, loud, page, swap, songs, edit, gear, leave]
        if windowed { items.removeLast() }          // it has the red button
        // The other screens only show something. The controls are on one of them.
        if role != .lyrics, role != .controls { items = [leave] }
        texts = [page, swap, songs, edit, gear, leave]
        items.forEach(bar.addArrangedSubview)
        bar.spacing = 10
        if items.count > 1 { bar.setCustomSpacing(28, after: ahead); bar.setCustomSpacing(28, after: loud); bar.setCustomSpacing(6, after: speaker) }
        bar.alignment = .centerY
        bar.alphaValue = 0
        bar.translatesAutoresizingMaskIntoConstraints = false
        root.addSubview(bar)
        // In the middle, but never over the songs around the moon or the Edit panel
        let middle = bar.centerXAnchor.constraint(equalTo: root.centerXAnchor), left = bar.leadingAnchor.constraint(greaterThanOrEqualTo: root.leadingAnchor, constant: 16), right = bar.trailingAnchor.constraint(lessThanOrEqualTo: root.trailingAnchor, constant: -16)
        // Weaker than the size of the window, or macOS would make the window wider than the screen instead
        middle.priority = .init(400); left.priority = .init(450); right.priority = .init(440)
        (barLeft, barRight, barMiddle) = (left, right, middle)
        NSLayoutConstraint.activate([middle, left, right, bar.bottomAnchor.constraint(equalTo: root.bottomAnchor, constant: windowed ? -28 : -56)])

        // At the top right: full screen or window, and the timing of this song's lyrics
        let name = windowed ? "Full screen" : "Exit full screen"
        let turn = label(name + "   ", windowed ? "Fill the whole screen (F)" : "Back to a normal window (F)", #selector(turnFull))
        turn.title = name
        turn.image = symbol(windowed ? "arrow.up.left.and.arrow.down.right" : "arrow.down.right.and.arrow.up.left", name, 13)
        turn.imagePosition = .imageLeading
        turn.alphaValue = windowed ? Self.resting : 0
        full = turn
        moved.font = .monospacedDigitSystemFont(ofSize: 13, weight: .semibold); moved.textColor = NSColor(white: 1, alpha: 0.8)
        let sooner = label("Sooner", "Lyrics too late? Show this song's lyrics 0.2 s sooner (Left arrow: 0.1 s)", #selector(moveSooner))
        let later = label("Later", "Lyrics too early? Show this song's lyrics 0.2 s later (Right arrow: 0.1 s)", #selector(moveLater))
        timing.addArrangedSubview(moved); timing.addArrangedSubview(sooner); timing.addArrangedSubview(later)
        timing.spacing = 8; timing.alignment = .centerY; timing.alphaValue = 0
        tools.orientation = .vertical; tools.alignment = .trailing; tools.spacing = 10
        tools.addArrangedSubview(turn); tools.addArrangedSubview(timing)
        tools.translatesAutoresizingMaskIntoConstraints = false
        tools.isHidden = role != .lyrics
        root.addSubview(tools)
        let top = tools.topAnchor.constraint(equalTo: root.topAnchor, constant: 20), side = tools.trailingAnchor.constraint(equalTo: root.trailingAnchor, constant: -20)
        (toolsTop, toolsRight) = (top, side)
        NSLayoutConstraint.activate([top, side])
        refreshBar()
    }

    /// In a window the Full screen button never disappears completely.
    private static let resting: CGFloat = 0.6

    /// Leaves out what does not fit beside the songs and the Edit panel.
    private func fitBar() {
        guard let barLeft, let barRight else { return }
        let aside = role == .cover || role == .albumArt ? 0 : words.aside, shut = panel == nil, room = frame.width - aside - (shut ? 0 : Self.panelWidth) - 48
        barLeft.constant = aside + 16
        barRight.constant = shut ? -16 : -Self.panelWidth - 16
        let two = Settings.shared.choices.twoScreens && role == .controls
        for t in texts { t.isHidden = !shut }
        page.isHidden = !shut || role != .lyrics
        swap.isHidden = !shut || !two
        for v in volume { v.isHidden = Player.shared.volume == nil && Player.shared.demo == nil || room < (shut ? 860 : 430) }
        for j in jumps { j.isHidden = room < (shut ? 740 : 300) }
        let wide = min(860, frame.width), up: CGFloat = windowed ? 96 : 124
        words.bar = role == .lyrics || role == .controls ? CGRect(x: (frame.width - wide) / 2, y: frame.height - up, width: wide, height: 80) : .zero
        // Below the title bar, and below the clock when that is in the same corner
        let u = max(0.4, min(frame.height / 1080, frame.width / 1700)), clock: CGFloat = Settings.shared.look.clock == .topRight ? 100 * u : 0
        toolsTop?.constant = (windowed ? 36 : 20) + clock
        toolsRight?.constant = shut ? -20 : -Self.panelWidth - 20
        timing.isHidden = words.page != .lyrics || Player.shared.timeline == nil
    }

    private func refreshBar() {
        guard page != nil else { return }
        let on = Player.shared.clock.playing
        play.image = symbol(on ? "pause.fill" : "play.fill", on ? "Pause" : "Play", 22)
        page.title = words.page == .lyrics ? "Cover" : "Lyrics"
        let by = Player.shared.offset
        moved.stringValue = by == 0 ? "Lyrics timing" : String(format: "%.1f s ", abs(by)) + (by > 0 ? "sooner" : "later")
        if let v = Player.shared.volume, loud.currentEditor() == nil, NSEvent.pressedMouseButtons == 0 { loud.doubleValue = v }
        fitBar()
    }

    @objc private func previousSong() { Player.shared.skip(-1); wake() }
    @objc private func nextSong() { Player.shared.skip(1); wake() }
    @objc private func playPause() { Player.shared.toggle(); wake() }
    @objc private func jumpBack() { Player.shared.seek(-15); wake() }
    @objc private func jumpAhead() { Player.shared.seek(15); wake() }
    @objc private func volumeMoved() { Player.shared.setVolume(loud.doubleValue); wake() }
    @objc private func turnPage() { let f = Player.shared.flow; if words.page == .lyrics { f.askCover() } else { f.askLyrics() }; words.refresh(); wake() }
    @objc private func swapScreens() { Settings.shared.choices.swapped.toggle() }
    @objc private func openSettings() { wantsSettings() }
    @objc private func openSongs() { wantsSongs(nil) }
    @objc private func openEdit() { edit(panel == nil) }
    @objc func leave() { close() }
    @objc private func turnFull() { if role == .lyrics { wantsFull() } }
    @objc private func moveSooner() { Player.shared.shiftLyrics(0.2); wake() }
    @objc private func moveLater() { Player.shared.shiftLyrics(-0.2); wake() }

    // ---- the Edit panel ----

    var editing: Bool { panel != nil }
    var modelForChecks: EditModel { EditModel(self) }

    /// Opens or closes the panel at the right side. The lyrics stay in sight while it is open.
    func edit(_ on: Bool) {
        if on == (panel != nil) || role != .lyrics && role != .controls { return }
        if on {
            let model = EditModel(self), host = NSHostingView(rootView: EditPanel(model: model))
            host.appearance = NSAppearance(named: .darkAqua)
            host.frame = NSRect(x: root.bounds.width - Self.panelWidth, y: 0, width: Self.panelWidth, height: root.bounds.height)
            host.autoresizingMask = [.minXMargin, .height]
            host.wantsLayer = true
            if #available(macOS 13.3, *) { host.safeAreaRegions = [] }
            root.addSubview(host)
            panel = host
        } else {
            panel?.removeFromSuperview()
            panel = nil
            makeFirstResponder(nil)
        }
        words.editing = on
        fitBar()
        wake()
    }

    /// Command-Z
    @objc func undo(_ sender: Any?) { Settings.shared.undo() }
    @objc func redo(_ sender: Any?) { Settings.shared.redo() }

    // ---- events ----

    public func refresh() {
        refreshBar()
        wheel.colour = Player.shared.shown.current.a.forText
        words.refresh()
    }

    private func overPanel(_ event: NSEvent) -> Bool { panel.map { $0.frame.contains(event.locationInWindow) } ?? false }

    public override func mouseMoved(with event: NSEvent) {
        if overPanel(event) { return }
        wake()
        (wheel.target(wheel.convert(event.locationInWindow, from: nil)) != nil ? NSCursor.pointingHand : NSCursor.arrow).set()
    }

    /// One notch of a mouse wheel is one song. On a trackpad the songs follow the fingers.
    public override func scrollWheel(with event: NSEvent) {
        let by = event.scrollingDeltaY
        if by == 0 || overPanel(event) { return }
        wheel.turn(event.hasPreciseScrollingDeltas ? -Double(by) / 40 : by < 0 ? 1 : -1)
    }

    /// Shows the buttons for a moment.
    func wake() {
        fade(1)
        hide?.invalidate()
        hide = Timer.scheduledTimer(withTimeInterval: 3, repeats: false) { [weak self] _ in
            guard let self, self.isVisible else { return }
            self.fade(0)
            if self.isKeyWindow, !self.editing, !self.windowed { NSCursor.setHiddenUntilMouseMoves(true) }
        }
    }

    private func fade(_ to: CGFloat) {
        NSAnimationContext.runAnimationGroup {
            $0.duration = 0.25
            bar.animator().alphaValue = to
            timing.animator().alphaValue = to
            full?.animator().alphaValue = windowed ? max(to, Self.resting) : to
        }
    }

    public override func keyDown(with event: NSEvent) {
        switch event.keyCode {
        case 53: if editing { edit(false) } else if !windowed { close() }
        case 3 where event.modifierFlags.intersection([.command, .control, .option]).isEmpty: turnFull()
        case 49: Player.shared.toggle()
        case 123: Player.shared.shiftLyrics(0.1); wake()
        case 124: Player.shared.shiftLyrics(-0.1); wake()
        case 125: wheel.turn(1)
        case 126: wheel.turn(-1)
        case 36, 76: wheel.choose()
        case 1: openSongs()
        case 14: openEdit()
        default: super.keyDown(with: event)
        }
    }

    public override func close() {
        if !over { over = true; list.viewers -= 1 }
        if windowed { setFrameAutosaveName("") }
        panel?.removeFromSuperview(); panel = nil
        words.stop()
        wheel.stop()
        hide?.invalidate()
        super.close()
        closed()
    }
}
