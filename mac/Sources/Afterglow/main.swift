import AfterglowKit
import AppKit

let delegate = AppDelegate()
NSApplication.shared.delegate = delegate
NSApplication.shared.setActivationPolicy(.accessory)      // lives in the menu bar, not in the Dock
NSApplication.shared.run()
