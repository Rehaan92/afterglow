import AfterglowKit
import AppKit

// Checks emojis.json        everything that can be tried without a music app
// Checks music              reads the song that the Music app is playing, and pauses it
// Checks icon FOLDER        draws the app icon in every size
let args = CommandLine.arguments
if args.count > 2, args[1] == "icon" {
    for n in [16, 32, 128, 256, 512] {
        try! SelfCheck.icon(n).write(to: URL(fileURLWithPath: "\(args[2])/icon_\(n)x\(n).png"))
        try! SelfCheck.icon(n * 2).write(to: URL(fileURLWithPath: "\(args[2])/icon_\(n)x\(n)@2x.png"))
    }
} else if args.count > 1, args[1] == "music" {
    exit(SelfCheck.music() ? 0 : 1)
} else if args.count > 1 {
    let ok = await SelfCheck.run(emojis: try! Data(contentsOf: URL(fileURLWithPath: args[1])))
    exit(ok ? 0 : 1)
}
