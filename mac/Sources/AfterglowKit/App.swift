import AppKit
import Carbon.HIToolbox
import ServiceManagement
import UniformTypeIdentifiers

public final class AppDelegate: NSObject, NSApplicationDelegate, NSMenuDelegate {
    private var item: NSStatusItem!
    private let glow = Glow()
    /// The full-screen windows, one for each screen that shows something. The first has the buttons.
    private var views: [LyricsWindow] = []
    private var wallpapers: [LyricsWindow] = []
    private var desktop: DesktopLyrics?
    private var songs: SongsWindow?
    private var picker: PaneWindow?, pane: PaneWindow?, small: PaneWindow?
    private let list = SongList.shared
    private var keys: [EventHotKeyRef?] = []
    private let saved = UserDefaults.standard
    private var awake: NSObjectProtocol?, planets: Timer?, wasPlaying = false, locked = false, dark = false, arranging = false, screens: [CGRect] = []
    private var player: Player { .shared }
    private var settings: Settings { .shared }
    public var lyrics: LyricsWindow? { views.first }

    public func applicationDidFinishLaunching(_ n: Notification) {
        item = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        item.button?.image = NSImage(systemSymbolName: "waveform.circle", accessibilityDescription: "Afterglow")
        let menu = NSMenu()
        menu.delegate = self
        item.menu = menu
        addEditMenu()
        // A song that was chosen leads straight to its lyrics.
        list.picked = { [weak self] in self?.songs?.close(); self?.openLyrics() }
        screens = NSScreen.screens.map(\.frame)
        NotificationCenter.default.addObserver(forName: NSApplication.didChangeScreenParametersNotification, object: nil, queue: .main) { [weak self] _ in self?.screensChanged() }
        addKeys()
        // Someone who switches to another app wants to see it.
        let work = NSWorkspace.shared.notificationCenter
        work.addObserver(forName: NSWorkspace.didActivateApplicationNotification, object: nil, queue: .main) { [weak self] n in
            if (n.userInfo?[NSWorkspace.applicationUserInfoKey] as? NSRunningApplication)?.processIdentifier != getpid() { self?.lift(false); self?.songs?.level = .normal }
        }
        NotificationCenter.default.addObserver(forName: NSWindow.didBecomeKeyNotification, object: nil, queue: .main) { [weak self] n in
            guard let self, let w = n.object as? NSWindow else { return }
            if self.panes.contains(where: { $0 === w }) { self.raise(w) } else if self.views.contains(where: { $0 === w }) { self.lift(!self.player.asking) }
        }
        // Nothing is drawn while the Mac is locked or its screen is off.
        work.addObserver(forName: NSWorkspace.screensDidSleepNotification, object: nil, queue: .main) { [weak self] _ in self?.dark = true; self?.suspend() }
        work.addObserver(forName: NSWorkspace.screensDidWakeNotification, object: nil, queue: .main) { [weak self] _ in self?.dark = false; self?.suspend(); Sound.shared.restart() }
        let system = DistributedNotificationCenter.default()
        system.addObserver(forName: .init("com.apple.screenIsLocked"), object: nil, queue: .main) { [weak self] _ in self?.locked = true; self?.suspend() }
        system.addObserver(forName: .init("com.apple.screenIsUnlocked"), object: nil, queue: .main) { [weak self] _ in self?.locked = false; self?.suspend() }
        EditModel.openPhotos = { [weak self] in self?.addPhotos($0) }
        EditModel.openSpace = { [weak self] in self?.openSpace() }
        EditModel.openCredits = { [weak self] in self?.say("Where the pictures come from", Heavens.credits); self?.lift(true) }
        SettingsPane.editEmojis = { [weak self] in self?.editEmojis() }
        planets = Timer.scheduledTimer(withTimeInterval: 240, repeats: true) { [weak self] _ in
            guard let self, self.settings.look.spaceShuffle == .everyFewMinutes, !self.views.isEmpty || !self.wallpapers.isEmpty, self.player.steady, !self.locked, !self.dark else { return }
            self.player.nextPlanet()
        }
        player.watchers.append { [weak self] in self?.refresh() }

        let flags = CommandLine.arguments
        settings.watchers.append { [weak self] in self?.settingsChanged() }
        for f in flags { if let v = LyricsStyle(rawValue: String(f.dropFirst(8))), f.hasPrefix("--style=") { settings.look.style = v } }
        settingsChanged()
        if flags.contains("--demo") { player.playDemo(); openLyrics() }
        if flags.contains("--space") { settings.look.background = .space }
        if flags.contains("--match") { settings.match(true) }
        if flags.contains("--edit") { settings.look.background = .space; lyrics?.edit(true) }
        if flags.contains("--songs") { openSongs() }
        if flags.contains("--settings") { openSettings() }
        if flags.contains("--player") { openPlayer() }
        if flags.contains("--paused") { player.seekDemo(10); player.toggle() }
        let atLogin = NSAppleEventManager.shared().currentAppleEvent?.paramDescriptor(forKeyword: AEKeyword(keyAEPropData))?.enumCodeValue == OSType(keyAELaunchedAsLogInItem)
        if !flags.contains("--demo"), !atLogin {
            if saved.bool(forKey: "welcomed") { askSound(); openLyrics() } else { welcome() }
        }
        player.start()          // after the welcome, which explains the question that macOS asks now
    }

    public func applicationWillTerminate(_ n: Notification) { settings.save() }

    private func welcome() {
        NSApp.activate(ignoringOtherApps: true)
        let a = NSAlert()
        a.messageText = "Welcome to Afterglow"
        a.informativeText = "Play a song in the Spotify or Apple Music app. The edges of your screen light up in the colours of its cover, and the lyrics open in a window in time with it. The Full screen button at its top right lets them fill the screen.\n\nYour Mac will ask whether Afterglow may control that app. Choose Allow: it is how Afterglow sees the song.\n\nTo find lyrics, the song's title, artist, album and length are sent to lrclib.net.\n\nAfterglow lives in the menu bar, at the top right of your screen."
        a.addButton(withTitle: "Open the lyrics")
        a.addButton(withTitle: "Try the demo")
        let answer = a.runModal()
        saved.set(true, forKey: "welcomed")
        askSound()
        if answer == .alertSecondButtonReturn { player.playDemo() }
        openLyrics()
    }

    /// Asked once. It can be changed in Settings at any time.
    private func askSound() {
        if !Sound.possible || settings.choices.listen || saved.bool(forKey: "askedSound") { return }
        saved.set(true, forKey: "askedSound")
        NSApp.activate(ignoringOtherApps: true)
        let a = NSAlert()
        a.messageText = "Should the light move with the music?"
        a.informativeText = "Afterglow can listen to what your Mac plays and let the light move with the bass. The sound is only measured. It is never recorded, kept or sent, and the microphone is never used.\n\nIf you choose Yes, your Mac asks for permission once. Without it, the light breathes gently by itself. You can change this later in Settings."
        a.addButton(withTitle: "Yes")
        a.addButton(withTitle: "Not now")
        if a.runModal() == .alertFirstButtonReturn { settings.choices.listen = true }
    }

    /// Opening the app again while it runs shows the lyrics.
    public func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool { openLyrics(); return false }

    // ---- what follows the song and the settings ----

    private func refresh() {
        Sound.shared.demo = player.demo != nil
        if player.steady, !wasPlaying, !views.isEmpty { glow.flareUp() }
        wasPlaying = player.steady
        glow.restWhenPaused = !views.isEmpty
        glow.refresh()
        if player.asking { lift(false) }          // or the question would be hidden behind the lyrics
        for w in views + wallpapers { w.refresh() }
        desktop?.wake()
        keepAwake()
    }

    private func settingsChanged() {
        Sound.shared.allowed = settings.choices.listen
        glow.arrange(Screens.lit(settings.choices))
        arrangeWallpapers()
        if settings.choices.desktop != (desktop != nil) {
            if let desktop { desktop.close(); self.desktop = nil } else { desktop = DesktopLyrics() }
        } else { desktop?.settingsChanged() }
        if !views.isEmpty, !arranging { arrange() }
        views.forEach { $0.songsChanged() }
        wallpapers.forEach { $0.songsChanged() }
        cover()
        refresh()
    }

    /// The screen stays on for the full-screen view, or for any music if the person asked for that.
    private func keepAwake() {
        let on = player.clock.playing && !locked && !dark && (settings.choices.keepAwake || views.contains { !$0.windowed })
        if on, awake == nil { awake = ProcessInfo.processInfo.beginActivity(options: [.idleDisplaySleepDisabled, .userInitiatedAllowingIdleSystemSleep], reason: "Showing lyrics") }
        else if !on, let a = awake { ProcessInfo.processInfo.endActivity(a); awake = nil }
    }

    private func suspend() {
        let off = locked || dark
        glow.suspended = off
        glow.refresh()
        (views + wallpapers).forEach { $0.suspended = off }
        cover()
        keepAwake()
    }

    /// The lyrics over the desktop rest while the full-screen view covers them.
    private func cover() { desktop?.covered = locked || dark || views.contains { $0.display == desktop?.on && $0.onTop } }

    // ---- the full-screen windows ----

    private func screensChanged() {
        // Moving the Dock counts as a change too, but only the screens themselves matter here.
        let now = NSScreen.screens.map(\.frame)
        if now == screens { return }
        screens = now
        glow.arrange(Screens.lit(settings.choices))
        wallpapers.forEach { $0.close() }
        wallpapers = []
        arrangeWallpapers()
        desktop?.place(); desktop?.wake()
        if !views.isEmpty { let editing = views.contains(where: \.editing); closeLyrics(); openLyrics(); if editing { lyrics?.edit(true) } }
        refresh()
    }

    private var near: NSScreen? { let mouse = NSEvent.mouseLocation; return views.first?.display ?? NSScreen.screens.first { $0.frame.contains(mouse) } ?? .main }

    /// One window for each screen that shows something. Windows that stay the same are kept.
    private func arrange() {
        arranging = true
        defer { arranging = false }
        // Two screens are always full
        let windowed = settings.choices.windowed && Screens.two(settings.choices) == nil
        var wanted = Screens.roles(settings.choices, near: near)
        if windowed, let here = near ?? NSScreen.screens.first { wanted = [(here, .lyrics)] }
        if wanted.count == views.count, zip(wanted, views).allSatisfy({ $0.screen == $1.display && $0.role == $1.role && $1.windowed == windowed }) { return }
        let old = views, editing = old.contains(where: \.editing), top = !windowed && (old.first.map { $0.windowed ? !player.asking : $0.onTop } ?? !player.asking)
        views = wanted.map { screen, role in
            if let w = old.first(where: { $0.display == screen && $0.role == role && $0.windowed == windowed }) { return w }
            let w = LyricsWindow(screen: screen, role: role, windowed: windowed)
            w.wantsFull = { [weak self] in self?.toggleFull() }
            w.closed = { [weak self, weak w] in if let self, self.views.contains(where: { $0 === w }) { self.closeLyrics() } }
            w.wantsSongs = { [weak self] problem in self?.showSongs(problem) }
            w.wantsSettings = { [weak self] in self?.openSettings() }
            w.stage = { [weak self] in self?.views.first { $0.role == .stage }?.words }
            return w
        }
        for w in old where !views.contains(where: { $0 === w }) { w.close() }
        DispatchQueue.main.async { _ = old }          // a button in one of them may have asked for this, so it stays until that is over
        for w in views.reversed() { w.onTop = top; w.orderFront(nil) }
        lyrics?.makeKeyAndOrderFront(nil)
        views.forEach { $0.refresh() }
        if editing { lyrics?.edit(true) }
        lyrics?.wake()
        cover()
    }

    private func closeLyrics() {
        let old = views
        views = []
        old.forEach { $0.close() }
        DispatchQueue.main.async { _ = old }
        cover()
        refresh()
    }

    /// In a window or in full screen, whichever the person used last.
    @objc private func openLyrics() {
        NSApp.activate(ignoringOtherApps: true)
        if views.isEmpty { player.flow.opened(); arrange(); lift(!player.asking) } else {
            if lyrics?.isMiniaturized == true { lyrics?.deminiaturize(nil) }
            lyrics?.makeKeyAndOrderFront(nil)
        }
        refresh()
    }

    /// The only way from the window to full screen, and back.
    @objc private func toggleFull() {
        if Screens.two(settings.choices) != nil { openLyrics(); return }
        if views.isEmpty { settings.choices.windowed = false } else { settings.choices.windowed.toggle() }
        openLyrics()
    }

    /// In front of the menu bar, or level with other windows. The lyrics on the second screen stay in front, because that screen is only for them.
    private func lift(_ up: Bool) {
        for w in views { w.onTop = !w.windowed && (up || w.role == .stage && !player.asking) }
        cover()
    }

    @objc private func toggleLyrics() {
        if views.isEmpty { player.flow.askLyrics(); let asked = player.flow; openLyrics(); asked.askLyrics(); refresh(); return }
        // A window may be behind others.
        if let w = lyrics, w.windowed, !NSApp.isActive || w.isMiniaturized { player.flow.askLyrics(); openLyrics(); return }
        if lyrics?.role != .lyrics || lyrics?.words.page == .lyrics || player.lyrics == .none { closeLyrics(); return }
        player.flow.askLyrics()
        openLyrics()
    }

    @objc private func toggleCover() {
        if !views.isEmpty, lyrics?.role != .lyrics || lyrics?.words.page == .cover && (player.flow.pinned || !player.steady) { closeLyrics(); return }
        openLyrics()
        player.flow.askCover()
        refresh()
    }

    private func arrangeWallpapers() {
        let wanted = !settings.choices.wallpaper ? [] : settings.choices.wallpaperEverywhere ? NSScreen.screens : Array(NSScreen.screens.prefix(1))
        if wanted == wallpapers.map(\.display) { return }
        wallpapers.forEach { $0.close() }
        wallpapers = wanted.map { LyricsWindow(screen: $0, role: .wallpaper, behind: true) }
        wallpapers.forEach { $0.orderFrontRegardless(); $0.refresh() }
    }

    // ---- the other windows ----

    private var panes: [NSWindow] { [songs, picker, pane, small].compactMap { $0 } }
    /// In front of the lyrics, which may cover the menu bar.
    private func raise(_ w: NSWindow) { w.level = lyrics?.onTop == true ? NSWindow.Level(rawValue: NSWindow.Level.mainMenu.rawValue + 2) : .normal }

    private func bring(_ w: NSWindow) {
        NSApp.activate(ignoringOtherApps: true)
        raise(w)
        w.makeKeyAndOrderFront(nil)
    }

    @objc private func openSongs() { showSongs(nil) }

    private func showSongs(_ problem: String?) {
        if songs == nil {
            let w = SongsWindow(list)
            w.closed = { [weak self] in self?.songs = nil; self?.lyrics?.makeKeyAndOrderFront(nil) }
            songs = w
        }
        if let problem { songs?.tell(problem) }
        bring(songs!)
    }

    @objc private func openSpace() {
        if picker == nil {
            let w = PaneWindow("Choose a space background", SpacePicker { [weak self] in
                self?.picker?.close()
                if self?.views.isEmpty == true, self?.wallpapers.isEmpty == true { self?.player.flow.askLyrics(); self?.openLyrics() }
            })
            w.closed = { [weak self] in self?.picker = nil; self?.lyrics?.makeKeyAndOrderFront(nil) }
            picker = w
        }
        bring(picker!)
    }

    @objc private func openSettings() {
        if pane == nil {
            let w = PaneWindow("Afterglow settings", SettingsPane())
            w.closed = { [weak self] in self?.pane = nil; self?.lyrics?.makeKeyAndOrderFront(nil) }
            pane = w
        }
        bring(pane!)
    }

    @objc private func openPlayer() {
        if small == nil {
            let w = PaneWindow("Afterglow", SmallPlayer(lyrics: { [weak self] in self?.player.flow.askLyrics(); self?.openLyrics() }, songs: { [weak self] in self?.openSongs() }, settings: { [weak self] in self?.openSettings() }), resizable: true)
            w.titlebarAppearsTransparent = true; w.titleVisibility = .hidden; w.isMovableByWindowBackground = true
            w.setContentSize(NSSize(width: 400, height: 620))
            w.closed = { [weak self] in self?.small = nil }
            small = w
        }
        bring(small!)
    }

    @objc private func openEdit() {
        if views.isEmpty { openLyrics() } else { lyrics?.makeKeyAndOrderFront(nil) }
        lyrics?.edit(true)
    }

    private func addPhotos(_ from: LyricsWindow?) {
        lift(false)
        NSApp.activate(ignoringOtherApps: true)
        let p = NSOpenPanel()
        p.allowedContentTypes = [.image]; p.allowsMultipleSelection = true; p.canChooseDirectories = false
        p.message = "Choose photos for the background. Afterglow keeps a copy."; p.prompt = "Add"
        if p.runModal() == .OK {
            let added = p.urls.compactMap(Heavens.add)
            settings.choices.photos += added
            if let first = added.first { settings.look.photo = first }
            if added.count < p.urls.count { say("Some files could not be added", "They are not pictures that this Mac can read.") }
        }
        from?.makeKeyAndOrderFront(nil)
        lift(!views.isEmpty)
    }

    private func editEmojis() {
        let own = Player.ownEmojis
        do {
            if !FileManager.default.fileExists(atPath: own.path), let list = Bundle.main.url(forResource: "emojis", withExtension: "json") {
                try FileManager.default.createDirectory(at: own.deletingLastPathComponent(), withIntermediateDirectories: true)
                try FileManager.default.copyItem(at: list, to: own)
            }
            lift(false)
            NSWorkspace.shared.open([own], withApplicationAt: URL(fileURLWithPath: "/System/Applications/TextEdit.app"), configuration: NSWorkspace.OpenConfiguration())
        } catch { say("The emoji list can't be opened", error.localizedDescription) }
    }

    private func say(_ title: String, _ text: String) {
        lift(false)
        NSApp.activate(ignoringOtherApps: true)
        let a = NSAlert()
        a.messageText = title; a.informativeText = text
        a.runModal()
    }

    @objc private func disconnect() { list.spotify.disconnect() }
    @objc private func clearList() { list.clear() }

    /// Never seen, because the app has no menu of its own at the top, but without it Command-V would do nothing in a text field.
    private func addEditMenu() {
        let bar = NSMenu(), item = NSMenuItem(), edit = NSMenu(title: "Edit")
        for (name, action, key) in [("Undo", Selector(("undo:")), "z"), ("Redo", Selector(("redo:")), "Z"), ("Cut", #selector(NSText.cut(_:)), "x"), ("Copy", #selector(NSText.copy(_:)), "c"), ("Paste", #selector(NSText.paste(_:)), "v"), ("Select All", #selector(NSText.selectAll(_:)), "a"), ("Close", #selector(NSWindow.performClose(_:)), "w")] { edit.addItem(withTitle: name, action: action, keyEquivalent: key) }
        item.submenu = edit
        bar.addItem(item)
        NSApp.mainMenu = bar
    }

    @objc private func toggleGlow() { settings.look.glow.toggle() }
    @objc private func toggleMatch() { settings.match(!(settings.look.match && settings.look.background == .space)) }
    @objc private func toggleMoon() { settings.look.moon.toggle() }
    @objc private func toggleDesktop() { settings.choices.desktop.toggle() }
    @objc private func toggleWallpaper() { settings.choices.wallpaper.toggle() }
    @objc private func toggleDemo() { if player.demo == nil { player.playDemo(); openLyrics() } else { player.endDemo() } }
    @objc private func toggleTwo() {
        settings.choices.twoScreens.toggle()
        if let why = Screens.problem(settings.choices) { say("Two screens", why) } else if settings.choices.twoScreens { openLyrics() }
    }
    /// The controls and the lyrics change places. Without two-screen mode it starts it.
    @objc private func swapScreens() {
        if Screens.two(settings.choices) == nil {
            settings.choices.twoScreens = true
            if let why = Screens.problem(settings.choices) { settings.choices.twoScreens = false; say("Two screens", why); return }
        } else { settings.choices.swapped.toggle() }
        if views.isEmpty { openLyrics() }
    }
    @objc private func chooseStyle(_ i: NSMenuItem) { if let v = (i.representedObject as? String).flatMap(LyricsStyle.init) { settings.look.style = v } }
    @objc private func chooseBackground(_ i: NSMenuItem) {
        guard let v = (i.representedObject as? String).flatMap(Background.init) else { return }
        settings.look.background = v
        if v == .space { openSpace() } else if v == .photo, settings.choices.photos.isEmpty { addPhotos(lyrics) }
    }
    @objc private func chooseLight(_ i: NSMenuItem) { if let v = (i.representedObject as? String).flatMap(GlowMode.init) { settings.look.mode = v; settings.look.glow = true } }

    // ---- the menu ----

    public func menuNeedsUpdate(_ menu: NSMenu) {
        menu.removeAllItems()
        func make(_ title: String, _ action: Selector?, on: Bool = false, key: String = "", value: String? = nil) -> NSMenuItem {
            let i = NSMenuItem(title: title, action: action, keyEquivalent: key)
            i.target = self; i.state = on ? .on : .off; i.representedObject = value
            if !key.isEmpty { i.keyEquivalentModifierMask = [.control, .option] }
            return i
        }
        func add(_ title: String, _ action: Selector?, on: Bool = false, key: String = "") { menu.addItem(make(title, action, on: on, key: key)) }
        func more<T: RawRepresentable & CaseIterable & Equatable>(_ name: String, _: T.Type, _ now: T?, _ action: Selector) where T.RawValue == String {
            let i = NSMenuItem(title: name, action: nil, keyEquivalent: ""), sub = NSMenu()
            for v in T.allCases { sub.addItem(make(title(v), action, on: v == now, value: v.rawValue)) }
            i.submenu = sub
            menu.addItem(i)
        }
        let l = settings.look, c = settings.choices
        add(player.track.map { $0.artist.isEmpty ? $0.title : "\($0.title), \($0.artist)" } ?? "Nothing playing", nil)
        if let app = player.refused { add("Let Afterglow see \(app)\u{2026}", #selector(openPrivacySettings)) }
        menu.addItem(.separator())
        add("Lyrics", #selector(toggleLyrics), on: !views.isEmpty, key: "l")
        if Screens.two(c) == nil { add("Full screen", #selector(toggleFull), on: !views.isEmpty && !c.windowed, key: "f") }
        add("Cover page", #selector(toggleCover), key: "c")
        add("Small player", #selector(openPlayer), on: small != nil)
        add("Choose a song\u{2026}", #selector(openSongs), key: "s")
        add("Edit how it looks\u{2026}", #selector(openEdit))
        menu.addItem(.separator())
        more("Lyrics style", LyricsStyle.self, l.style, #selector(chooseStyle))
        more("Background", Background.self, l.background, #selector(chooseBackground))
        add("Match space to the song", #selector(toggleMatch), on: l.match && l.background == .space)
        more("Light", GlowMode.self, l.glow ? l.mode : nil, #selector(chooseLight))
        add("Edge light", #selector(toggleGlow), on: l.glow, key: "g")
        add("Songs around the moon", #selector(toggleMoon), on: l.moon)
        menu.addItem(.separator())
        add("Lyrics over the desktop", #selector(toggleDesktop), on: c.desktop, key: "d")
        add("Live wallpaper", #selector(toggleWallpaper), on: c.wallpaper)
        add("Two screens", #selector(toggleTwo), on: c.twoScreens)
        if Screens.two(c) != nil { add("Swap screens", #selector(swapScreens), key: "m") }
        menu.addItem(.separator())
        add(player.demo == nil ? "Play the demo" : "Leave the demo", #selector(toggleDemo))
        if list.played.count > 1 { add("Clear the song list", #selector(clearList)) }
        if list.spotify.connected { add("Disconnect Spotify", #selector(disconnect)) }
        add("Settings\u{2026}", #selector(openSettings))
        add("About Afterglow", #selector(about))
        add("Privacy policy", #selector(privacy))
        menu.addItem(.separator())
        let quit = NSMenuItem(title: "Quit Afterglow", action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q")
        menu.addItem(quit)
    }

    @objc private func openPrivacySettings() { open("x-apple.systempreferences:com.apple.preference.security?Privacy_Automation") }
    @objc private func privacy() { open("https://github.com/Rehaan92/afterglow/blob/main/PRIVACY.md") }
    private func open(_ link: String) { if let u = URL(string: link) { NSWorkspace.shared.open(u) } }

    @objc private func about() {
        lift(false)
        NSApp.activate(ignoringOtherApps: true)
        let text = "Your music as light and lyrics.\nFree and open source, under the MIT licence.\nLyrics from LRCLIB.\n\nMoon around the songs: Solar System Scope (CC BY 4.0), based on NASA data, made smaller.\n\n" + Heavens.credits
        NSApp.orderFrontStandardAboutPanel(options: [.credits: NSAttributedString(string: text, attributes: [.font: NSFont.systemFont(ofSize: 11), .foregroundColor: NSColor.labelColor])])
    }

    // Control-Option and a letter, from any app

    private static var actions: [UInt32: () -> Void] = [:]

    private func addKeys() {
        var kind = EventTypeSpec(eventClass: OSType(kEventClassKeyboard), eventKind: UInt32(kEventHotKeyPressed))
        InstallEventHandler(GetApplicationEventTarget(), { _, event, _ in
            var id = EventHotKeyID()
            GetEventParameter(event, EventParamName(kEventParamDirectObject), EventParamType(typeEventHotKeyID), nil, MemoryLayout<EventHotKeyID>.size, nil, &id)
            AppDelegate.actions[id.id]?()
            return noErr
        }, 1, &kind, nil, nil)
        let all: [(Int, () -> Void)] = [
            (kVK_ANSI_L, { [weak self] in self?.toggleLyrics() }), (kVK_ANSI_G, { [weak self] in self?.toggleGlow() }), (kVK_ANSI_S, { [weak self] in self?.openSongs() }),
            (kVK_ANSI_C, { [weak self] in self?.toggleCover() }), (kVK_ANSI_D, { [weak self] in self?.toggleDesktop() }), (kVK_ANSI_M, { [weak self] in self?.swapScreens() }),
            (kVK_ANSI_F, { [weak self] in self?.toggleFull() }),
        ]
        for (n, (key, action)) in all.enumerated() {
            var ref: EventHotKeyRef?
            RegisterEventHotKey(UInt32(key), UInt32(controlKey | optionKey), EventHotKeyID(signature: 0x4147_4C57, id: UInt32(n + 1)), GetApplicationEventTarget(), 0, &ref)
            keys.append(ref)
            Self.actions[UInt32(n + 1)] = action
        }
    }
}
