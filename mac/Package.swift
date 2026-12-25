// swift-tools-version:5.9
import PackageDescription

let package = Package(
    name: "Afterglow",
    platforms: [.macOS(.v13)],
    targets: [
        .target(name: "AfterglowKit"),
        .executableTarget(name: "Afterglow", dependencies: ["AfterglowKit"]),
        .executableTarget(name: "Checks", dependencies: ["AfterglowKit"]),
    ]
)
