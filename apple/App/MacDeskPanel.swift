#if os(macOS)
import AppKit
import CoreGraphics
import SwiftUI

@MainActor
final class MacDeskPanel: NSObject, ObservableObject, NSWindowDelegate {
    static let mainSceneID = "ctrldesk-calendar"
    private static let visibilityKey = "desktopMonth.visible"
    private static let originKey = "desktopMonth.origin"
    private static let size = NSSize(width: 374, height: 346)
    @Published private(set) var visible: Bool
    private weak var model: CompanionModel?
    private var openMainWindow: (() -> Void)?
    private var panel: NSPanel?
    private var refreshTimer: Timer?
    private var positioning = false
    private let defaults: UserDefaults

    init(defaults: UserDefaults = .standard) {
        self.defaults = defaults
        #if CTRLDESK_PORTABLE
        let initiallyVisible = true
        #else
        let initiallyVisible = false
        #endif
        visible = defaults.object(forKey: Self.visibilityKey) as? Bool ?? initiallyVisible
        super.init()
        NotificationCenter.default.addObserver(self, selector: #selector(screensChanged),
                                               name: NSApplication.didChangeScreenParametersNotification, object: nil)
    }

    func attach(model: CompanionModel, openMainWindow: @escaping () -> Void) {
        self.model = model
        self.openMainWindow = openMainWindow
        if visible && panel?.isVisible != true { show() }
    }

    func setVisible(_ value: Bool) {
        visible = value
        defaults.set(value, forKey: Self.visibilityKey)
        if value {
            show()
        } else {
            if let panel { defaults.set(NSStringFromPoint(panel.frame.origin), forKey: Self.originKey) }
            panel?.orderOut(nil)
            refreshTimer?.invalidate()
            refreshTimer = nil
        }
    }

    private func show() {
        guard let model else { return }
        if panel == nil {
            let window = NSPanel(contentRect: NSRect(origin: .zero, size: Self.size),
                                 styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
            window.title = "CtrlDesk 바탕화면 달력"
            window.identifier = NSUserInterfaceItemIdentifier("CtrlDeskDesktopMonth")
            window.collectionBehavior = [.canJoinAllSpaces, .stationary, .ignoresCycle, .fullScreenNone]
            window.hidesOnDeactivate = false
            window.becomesKeyOnlyIfNeeded = true
            window.isFloatingPanel = false
            window.level = NSWindow.Level(rawValue: Int(CGWindowLevelForKey(.desktopIconWindow)) + 1)
            window.isReleasedWhenClosed = false
            window.isExcludedFromWindowsMenu = true
            window.isOpaque = false
            window.backgroundColor = .clear
            window.hasShadow = true
            window.animationBehavior = .none
            window.contentView = DesktopMonthHostingView(rootView: DesktopMonthView(model: model,
                daySelected: { [weak self] day in self?.open(day: day) },
                connect: { [weak self] in self?.openConnection() },
                hide: { [weak self] in self?.setVisible(false) }))
            window.delegate = self
            panel = window
        }
        place()
        panel?.orderFrontRegardless()
        if refreshTimer == nil {
            let timer = Timer(timeInterval: 60, repeats: true) { [weak self] _ in
                Task { @MainActor [weak self] in
                    guard let self, self.visible, !NSApp.isActive, let model = self.model,
                          model.credential != nil, !model.busy else { return }
                    await model.refresh()
                }
            }
            RunLoop.main.add(timer, forMode: .common)
            refreshTimer = timer
        }
    }

    func open(day: String) {
        guard Days.date(day) != nil else { return }
        model?.select(day)
        showMainWindow()
    }

    private func openConnection() {
        model?.connectionSheet = true
        showMainWindow()
    }

    private func showMainWindow() {
        NSApp.activate()
        if let existing = NSApp.windows.first(where: {
            !($0 is NSPanel) && $0.canBecomeMain && ($0.isVisible || $0.isMiniaturized) && $0.sheetParent == nil
        }) {
            if existing.isMiniaturized { existing.deminiaturize(nil) }
            existing.makeKeyAndOrderFront(nil)
        } else {
            openMainWindow?()
        }
    }

    func windowDidMove(_ notification: Notification) {
        guard !positioning, let window = notification.object as? NSWindow, window === panel else { return }
        defaults.set(NSStringFromPoint(window.frame.origin), forKey: Self.originKey)
    }

    @objc private func screensChanged() {
        if visible { place() }
    }

    private func place() {
        guard let panel, let preferred = NSScreen.main ?? NSScreen.screens.first else { return }
        let saved = defaults.string(forKey: Self.originKey).map { NSPointFromString($0) }
        let frame = Self.placement(saved: saved, screens: NSScreen.screens.map(\.visibleFrame),
                                   preferred: preferred.visibleFrame)
        positioning = true
        panel.setFrame(frame, display: false)
        positioning = false
    }

    static func placement(saved: NSPoint?, screens: [NSRect], preferred: NSRect) -> NSRect {
        let defaultOrigin = NSPoint(x: preferred.maxX - size.width - 20, y: preferred.maxY - size.height - 20)
        var origin = defaultOrigin
        var screen = preferred
        if let saved, saved.x.isFinite && saved.y.isFinite {
            let old = NSRect(origin: saved, size: size)
            let overlaps = screens.map { rect -> (NSRect, CGFloat) in
                let shared = old.intersection(rect)
                return (rect, shared.isNull ? 0 : shared.width * shared.height)
            }
            if let best = overlaps.max(by: { $0.1 < $1.1 }), best.1 > 0 {
                screen = best.0
                origin = saved
            }
        }
        let fitted = NSSize(width: min(size.width, screen.width), height: min(size.height, screen.height))
        origin.x = max(screen.minX, min(origin.x, screen.maxX - fitted.width))
        origin.y = max(screen.minY, min(origin.y, screen.maxY - fitted.height))
        return NSRect(origin: origin, size: fitted)
    }
}

struct MacDeskAttachment: ViewModifier {
    @ObservedObject var model: CompanionModel
    var panel: MacDeskPanel
    @Environment(\.openWindow) private var openWindow
    func body(content: Content) -> some View {
        content.onAppear {
            panel.attach(model: model) { openWindow(id: MacDeskPanel.mainSceneID) }
        }
    }
}

// Allow a first click while Finder owns the menu bar, including on macOS 14.
private final class DesktopMonthHostingView<Content: View>: NSHostingView<Content> {
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
}

// Give the month title a drag region without intercepting date or navigation buttons.
private struct MonthDragArea: NSViewRepresentable {
    class DragView: NSView {
        override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
        override func mouseDown(with event: NSEvent) { window?.performDrag(with: event) }
        override func resetCursorRects() { addCursorRect(bounds, cursor: .openHand) }
    }
    func makeNSView(context: Context) -> DragView { DragView() }
    func updateNSView(_ nsView: DragView, context: Context) {}
}

private struct DesktopMonthView: View {
    @ObservedObject var model: CompanionModel
    let daySelected: (String) -> Void
    let connect: () -> Void
    let hide: () -> Void
    private let columns = Array(repeating: GridItem(.flexible(), spacing: 3), count: 7)

    var body: some View {
        TimelineView(.periodic(from: .now, by: 60)) { clock in
            let today = Days.today(clock.date)
            let agenda = model.agenda
            VStack(alignment: .leading, spacing: 8) {
                HStack(spacing: 8) {
                    Text(Days.monthTitle(model.selected))
                        .font(.headline)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .overlay(MonthDragArea().accessibilityHidden(true))
                        .help("월 제목을 드래그해 옮기기")
                    Button { model.select(Days.shifted(model.selected, months: -1)) } label: {
                        Image(systemName: "chevron.left")
                    }.accessibilityLabel("이전 달")
                    Button("오늘") { model.select(today) }.font(.caption)
                    Button { model.select(Days.shifted(model.selected, months: 1)) } label: {
                        Image(systemName: "chevron.right")
                    }.accessibilityLabel("다음 달")
                    Button(action: hide) { Image(systemName: "xmark") }
                        .accessibilityLabel("바탕화면 달력 숨기기").help("바탕화면 달력 숨기기")
                }.buttonStyle(.borderless)
                Divider()
                LazyVGrid(columns: columns, spacing: 3) {
                    ForEach(Days.weekdays, id: \.self) { weekday in
                        Text(weekday).font(.caption2).foregroundStyle(.secondary)
                    }
                    ForEach(Days.grid(model.selected), id: \.self) { day in
                        let events = agenda?.events(on: day) ?? []
                        let isToday = day == today
                        Button { daySelected(day) } label: {
                            VStack(alignment: .leading, spacing: 1) {
                                Text(String(Int(day.suffix(2)) ?? 0))
                                    .font(.caption.monospacedDigit().weight(isToday ? .bold : .regular))
                                    .foregroundStyle(isToday ? Color.accentColor : Color.primary)
                                if let first = events.first {
                                    Text(first.title).font(.caption2).lineLimit(1).foregroundStyle(.secondary)
                                }
                                Spacer(minLength: 0)
                            }
                            .padding(.horizontal, 4).padding(.vertical, 2)
                            .frame(maxWidth: .infinity, minHeight: 33, maxHeight: 33, alignment: .topLeading)
                            .background(RoundedRectangle(cornerRadius: 4).fill(
                                isToday ? Color.accentColor.opacity(0.18) :
                                    day == model.selected ? Color.secondary.opacity(0.13) : Color.clear))
                            .opacity(Days.month(day) == Days.month(model.selected) ? 1 : 0.48)
                            .contentShape(Rectangle())
                        }
                        .buttonStyle(.plain)
                        .accessibilityLabel("\(Days.shortLabel(day)), 일정 \(events.count)개")
                        .accessibilityValue(events.prefix(2).map(\.title).joined(separator: ", "))
                        .help(([Days.shortLabel(day)] + events.map(\.title)).joined(separator: "\n"))
                    }
                }
                Spacer(minLength: 0)
                Divider()
                if model.credential == nil {
                    Button("Windows PC 연결", action: connect).buttonStyle(.link).font(.caption)
                } else if let stamp = model.cache.pageDate(for: model.selected) {
                    Text("최근 동기화 \(stamp.formatted(date: .abbreviated, time: .shortened))")
                        .font(.caption2).foregroundStyle(.secondary)
                } else {
                    Text(model.busy ? "일정을 불러오는 중…" : "이 달의 일정을 아직 받지 못했습니다.")
                        .font(.caption2).foregroundStyle(.secondary)
                }
            }
            .padding(13)
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
            .background(.regularMaterial, in: RoundedRectangle(cornerRadius: 14))
            .overlay(RoundedRectangle(cornerRadius: 14).strokeBorder(.quaternary, lineWidth: 1))
        }
    }
}
#endif
