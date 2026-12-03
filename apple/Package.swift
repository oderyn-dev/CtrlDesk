// swift-tools-version: 5.9
import PackageDescription

let package = Package(
    name: "CtrlDeskCompanion",
    platforms: [.iOS(.v17), .macOS(.v14)],
    targets: [
        .target(name: "CtrlDeskCore", path: "Shared"),
        .target(name: "CtrlDeskCards", path: "App/Cards", exclude: ["BusinessCardViews.swift"]),
        .target(name: "CtrlDeskMeetings", path: "App/Meetings", exclude: ["MeetingMinutesView.swift", "MeetingRecorder.swift"]),
        .testTarget(name: "CtrlDeskCoreTests", dependencies: ["CtrlDeskCore", "CtrlDeskCards", "CtrlDeskMeetings"], path: "Tests")
    ]
)
