// swift-tools-version: 5.9
import PackageDescription

let package = Package(
    name: "CtrlDeskCompanion",
    platforms: [.iOS(.v17), .macOS(.v14)],
    targets: [
        .target(name: "CtrlDeskCore", path: "Shared"),
        .testTarget(name: "CtrlDeskCoreTests", dependencies: ["CtrlDeskCore"], path: "Tests")
    ]
)
