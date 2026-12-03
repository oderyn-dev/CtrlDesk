import AppKit
import Foundation

// Runs in a separate macOS process with an isolated preferences suite and synthetic, in-memory agenda.
@main @MainActor
struct DesktopPanelChecks {
    static func main() {
        let app = NSApplication.shared
        app.setActivationPolicy(.accessory)
        app.finishLaunching()
        let domain = "dev.oderyn.ctrldesk.panel-check." + UUID().uuidString
        let defaults = UserDefaults(suiteName: domain)!
        defer { defaults.removePersistentDomain(forName: domain) }
        let model = CompanionModel()
        model.selected = "2026-12-03"
        let sample = DeskEvent(id: "fixture", title: "합성 도면 검토", day: "2026-12-04", endDay: "2026-12-04",
                               start: "09:30", end: "10:00", allDay: false, kind: "meeting")
        let month = Agenda(version: 1, from: "2026-11-30", to: "2027-01-10", events: [sample], tasks: [])
        model.cache.save(Page(started: Date(), agenda: month), month: "2026-12", acknowledged: [])
        let display = NSScreen.main!.visibleFrame
        let badOrigin = NSPoint(x: display.minX - 10000, y: display.minY - 10000)
        let safe = MacDeskPanel.placement(saved: badOrigin, screens: [display], preferred: display)
        precondition(display.contains(safe), "Panel must return to a connected display")
        var opened = 0
        let first = MacDeskPanel(defaults: defaults)
        first.attach(model: model) { opened += 1 }
        func currentWindow() -> NSWindow {
            let matches = app.windows.filter { $0.identifier?.rawValue == "CtrlDeskDesktopMonth" && $0.isVisible }
            precondition(matches.count == 1, "Exactly one desktop month must be visible")
            return matches[0]
        }
        let window = currentWindow()
        precondition(window.level.rawValue == Int(CGWindowLevelForKey(.desktopIconWindow)) + 1 &&
                     window.level.rawValue < NSWindow.Level.normal.rawValue, "Window level must stay below normal apps")
        let target = NSPoint(x: floor(display.minX + 23), y: floor(display.minY + 31))
        window.setFrameOrigin(target)
        RunLoop.main.run(until: Date().addingTimeInterval(0.15))
        first.open(day: sample.day)
        precondition(opened == 1 && model.selected == sample.day && model.agenda?.events(on: model.selected) == [sample],
                     "Tapping an agenda date must open that day on the same cached model")
        first.setVisible(false)
        precondition(!window.isVisible && !first.visible, "Hiding must remove the real panel")
        let next = MacDeskPanel(defaults: defaults)
        next.attach(model: model) { opened += 1 }
        precondition(!next.visible, "Hidden preference must survive panel reconstruction")
        next.setVisible(true)
        let restored = currentWindow().frame.origin
        precondition(abs(restored.x - target.x) < 1 && abs(restored.y - target.y) < 1,
                     "Saved desktop position must survive reconstruction and re-show")
        next.setVisible(false)
        print("Desktop month native checks passed: cached date opening, visibility, movement, restore and screen bounds.")
    }
}
