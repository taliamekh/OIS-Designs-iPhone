// swift-tools-version: 5.9
import PackageDescription

let package = Package(
    name: "OISRoomScanner",
    platforms: [.iOS(.v17), .macOS(.v13)],
    products: [.library(name: "OISRoomScanner", type: .dynamic, targets: ["OISRoomScanner"])],
    targets: [
        .target(name: "OISRoomScanner"),
        .testTarget(name: "OISRoomScannerTests", dependencies: ["OISRoomScanner"])
    ]
)
