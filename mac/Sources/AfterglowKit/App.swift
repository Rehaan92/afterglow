import AppKit
import Carbon.HIToolbox
import ServiceManagement

public final class AppDelegate: NSObject, NSApplicationDelegate, NSMenuDelegate {
    private var item: NSStatusItem!
    private var glows: [GlowWindow] = []
    public private(set) var lyrics: LyricsWindow?
    private var keys: [EventHotKeyRef?] = []
    private let saved = UserDefaults.standard
    private var player: Player { .shared }
    private var glowOn: Bool {
        get { saved.object(forKey: "glow") as? Bool ?? true }
        set { saved.set(newValue, forKey: "glow"); refresh() }
    }

    public func applicationDidFinishLaunching(_ n: Notification) {
        item = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        item.button?.image = NSImage(systemSymbolName: "waveform.circle", accessibilityDescription: "Afterglow")
        let menu = NSMenu()
        menu.delegate = self
        item.menu = menu
        makeGlows()
        NotificationCenter.default.addObserver(forName: NSApplication.didChangeScreenParametersNotification, object: nil, queue: .main) { [weak self] _ in self?.screensChanged() }
        addKeys()
        // Someone who switches to another app wants to see it.
        NSWorkspace.shared.notificationCenter.addObserver(forName: NSWorkspace.didActivateApplicationNotification, object: nil, queue: .main) { [weak self] n in
            if (n.userInfo?[NSWorkspace.applicationUserInfoKey] as? NSRunningApplication)?.processIdentifier != getpid() { self?.lyrics?.onTop = false }
        }
        NotificationCenter.default.addObserver(forName: NSWindow.didBecomeKeyNotification, object: nil, queue: .main) { [weak self] n in
            guard let self, let w = self.lyrics, w === n.object as? NSWindow else { return }
            w.onTop = !self.player.asking
        }
        player.watchers.append { [weak self] in self?.refresh() }

        let flags = CommandLine.arguments
        if flags.contains("--demo") { player.playDemo(); openLyrics() }
        if flags.contains("--paused") { player.seekDemo(10); player.toggle() }
        let atLogin = NSAppleEventManager.shared().currentAppleEvent?.paramDescriptor(forKeyword: AEKeyword(keyAEPropData))?.enumCodeValue == OSType(keyAELaunchedAsLogInItem)
        if !flags.contains("--demo"), !atLogin { if saved.bool(forKey: "welcomed") { openLyrics() } else { welcome() } }
        player.start()          // after the welcome, which explains the question that macOS asks now
    }

    private func welcome() {
        NSApp.activate(ignoringOtherApps: true)
        let a = NSAlert()
        a.messageText = "Welcome to Afterglow"
        a.informativeText = "Play a song in the Spotify or Apple Music app. The edges of your screen light up in the colours of its cover, and the lyrics fill the screen in time with it.\n\nYour Mac will ask whether Afterglow may control that app. Choose Allow: it is how Afterglow sees the song.\n\nTo find lyrics, the song's title, artist, album and length are sent to lrclib.net.\n\nAfterglow lives in the menu bar, at the top right of your screen."
        a.addButton(withTitle: "Open the lyrics")
        a.addButton(withTitle: "Try the demo")
        let answer = a.runModal()
        saved.set(true, forKey: "welcomed")
        if answer == .alertSecondButtonReturn { player.playDemo() }
        openLyrics()
    }

    /// Opening the app again while it runs shows the lyrics.
    public func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool { openLyrics(); return false }

    // Windows

    private func makeGlows() { glows = NSScreen.screens.map(GlowWindow.init) }

    private func screensChanged() {
        // Moving the Dock counts as a change too, but only the screens themselves matter here.
        if glows.map(\.frame) == NSScreen.screens.map(\.frame) { return }
        glows.forEach { $0.orderOut(nil) }
        makeGlows()
        if lyrics != nil { lyrics?.close(); openLyrics() }
        refresh()
    }

    private func refresh() {
        for g in glows { g.show(glowOn && player.clock.playing, player.colours) }
        if player.asking { lyrics?.onTop = false }          // or the question would be hidden behind the lyrics
        lyrics?.refresh()
    }

    @objc private func openLyrics() {
        if lyrics != nil { NSApp.activate(ignoringOtherApps: true); lyrics?.makeKeyAndOrderFront(nil); return }
        let mouse = NSEvent.mouseLocation
        guard let screen = NSScreen.screens.first(where: { $0.frame.contains(mouse) }) ?? NSScreen.main else { return }
        let w = LyricsWindow(screen: screen)
        w.closed = { [weak self] in self?.lyrics = nil }
        lyrics = w
        NSApp.activate(ignoringOtherApps: true)
        w.onTop = !player.asking
        w.makeKeyAndOrderFront(nil)
        w.refresh()
        w.wake()
    }

    @objc private func toggleLyrics() { if let lyrics { lyrics.close() } else { openLyrics() } }
    @objc private func toggleGlow() { glowOn.toggle() }
    @objc private func toggleDemo() { if player.demo == nil { player.playDemo(); openLyrics() } else { player.endDemo() } }

    // Menu bar

    public func menuNeedsUpdate(_ menu: NSMenu) {
        menu.removeAllItems()
        func add(_ title: String, _ action: Selector?, on: Bool = false, key: String = "") {
            let i = NSMenuItem(title: title, action: action, keyEquivalent: key)
            i.target = self
            i.state = on ? .on : .off
            if !key.isEmpty { i.keyEquivalentModifierMask = [.control, .option] }
            menu.addItem(i)
        }
        add(player.track.map { $0.artist.isEmpty ? $0.title : "\($0.title), \($0.artist)" } ?? "Nothing playing", nil)
        if let app = player.refused { add("Let Afterglow see \(app)\u{2026}", #selector(openPrivacySettings)) }
        menu.addItem(.separator())
        add("Lyrics", #selector(toggleLyrics), on: lyrics != nil, key: "l")
        add("Edge light", #selector(toggleGlow), on: glowOn, key: "g")
        add(player.demo == nil ? "Play the demo" : "Leave the demo", #selector(toggleDemo))
        menu.addItem(.separator())
        add("Open at login", #selector(toggleLogin), on: SMAppService.mainApp.status == .enabled)
        add("About Afterglow", #selector(about))
        add("Privacy policy", #selector(privacy))
        menu.addItem(.separator())
        let quit = NSMenuItem(title: "Quit Afterglow", action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q")
        menu.addItem(quit)
    }

    @objc private func openPrivacySettings() { open("x-apple.systempreferences:com.apple.preference.security?Privacy_Automation") }
    @objc private func privacy() { open("https://github.com/Rehaan92/afterglow/blob/main/PRIVACY.md") }
    private func open(_ link: String) { if let u = URL(string: link) { NSWorkspace.shared.open(u) } }

    @objc private func toggleLogin() {
        do { if SMAppService.mainApp.status == .enabled { try SMAppService.mainApp.unregister() } else { try SMAppService.mainApp.register() } }
        catch {
            let a = NSAlert(error: error)
            a.informativeText = "You can also add Afterglow yourself in System Settings > General > Login Items."
            lyrics?.onTop = false
            NSApp.activate(ignoringOtherApps: true)
            a.runModal()
        }
    }

    @objc private func about() {
        lyrics?.onTop = false
        NSApp.activate(ignoringOtherApps: true)
        NSApp.orderFrontStandardAboutPanel(options: [.credits: NSAttributedString(string: "Your music as light and lyrics.\nFree and open source, under the MIT licence.\nLyrics from LRCLIB.", attributes: [.font: NSFont.systemFont(ofSize: 11), .foregroundColor: NSColor.labelColor])])
    }

    // Control-Option-L and Control-Option-G, from any app

    private static var actions: [UInt32: () -> Void] = [:]

    private func addKeys() {
        var kind = EventTypeSpec(eventClass: OSType(kEventClassKeyboard), eventKind: UInt32(kEventHotKeyPressed))
        InstallEventHandler(GetApplicationEventTarget(), { _, event, _ in
            var id = EventHotKeyID()
            GetEventParameter(event, EventParamName(kEventParamDirectObject), EventParamType(typeEventHotKeyID), nil, MemoryLayout<EventHotKeyID>.size, nil, &id)
            AppDelegate.actions[id.id]?()
            return noErr
        }, 1, &kind, nil, nil)
        for (n, key, action) in [(1, kVK_ANSI_L, { [weak self] in self?.toggleLyrics() }), (2, kVK_ANSI_G, { [weak self] in self?.toggleGlow() })] as [(UInt32, Int, () -> Void)] {
            var ref: EventHotKeyRef?
            RegisterEventHotKey(UInt32(key), UInt32(controlKey | optionKey), EventHotKeyID(signature: 0x4147_4C57, id: n), GetApplicationEventTarget(), 0, &ref)
            keys.append(ref)
            Self.actions[n] = action
        }
    }
}
