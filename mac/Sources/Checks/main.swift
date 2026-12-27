import AfterglowKit
import AppKit

// Checks emojis.json        everything that can be tried without a music app
// Checks music              reads the song that the Music app is playing, and pauses it
// Checks pictures FOLDER    shows the Songs window and the songs around the moon with a pretend Spotify, and takes pictures
// Checks sound              says whether it can hear what the Mac plays
// Checks icon FOLDER        draws the app icon in every size
let args = CommandLine.arguments
setvbuf(stdout, nil, _IOLBF, 0)
// This program has no folder of its own for the picture; it is run from the top of the repository.
MoonBall.map = MoonBall.read(URL(fileURLWithPath: "mac/moon.jpg"))
Heavens.folder = URL(fileURLWithPath: "src/Afterglow/Assets/sky")
if args.count > 2, args[1] == "icon" {
    for n in [16, 32, 128, 256, 512] {
        try! SelfCheck.icon(n).write(to: URL(fileURLWithPath: "\(args[2])/icon_\(n)x\(n).png"))
        try! SelfCheck.icon(n * 2).write(to: URL(fileURLWithPath: "\(args[2])/icon_\(n)x\(n)@2x.png"))
    }
} else if args.count > 2, args[1] == "pictures" {
    await SelfCheck.pictures(args[2])
} else if args.count > 1, args[1] == "sound" {
    await SelfCheck.hear()
} else if args.count > 1, args[1] == "music" {
    exit(SelfCheck.music() ? 0 : 1)
} else if args.count > 1 {
    let ok = await SelfCheck.run(emojis: try! Data(contentsOf: URL(fileURLWithPath: args[1])))
    exit(ok ? 0 : 1)
}
