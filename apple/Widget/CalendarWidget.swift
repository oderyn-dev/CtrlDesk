import SwiftUI
import WidgetKit

struct CalendarEntry: TimelineEntry {
    let date: Date
    let cache: DeskCache
    let fault: Bool
    var day: String { Days.today(date) }
    var agenda: Agenda? { cache.agenda(for:day) }
}
struct CalendarProvider: TimelineProvider {
    func placeholder(in context: Context) -> CalendarEntry {
        let now = Date(), day = Days.today()
        let bounds = Days.grid(day)
        let sample = DeskEvent(id:"example",title:"설계 검토",day:day,endDay:day,start:"09:30",end:nil,allDay:false,kind:"meeting")
        let page = Agenda(version:1,from:bounds.first!,to:bounds.last!,events:[sample],tasks:[])
        var cache = DeskCache(session:UUID())
        cache.save(Page(started:now,agenda:page),month:Days.month(day),acknowledged:[])
        return CalendarEntry(date:now,cache:cache,fault:false)
    }
    func getSnapshot(in context: Context, completion: @escaping (CalendarEntry) -> Void) {
        if context.isPreview { completion(placeholder(in:context)); return }
        let state = (try? CacheDisk.shared().read()) ?? DeskCache()
        completion(CalendarEntry(date:Date(),cache:state,fault:false))
    }
    func getTimeline(in context: Context, completion: @escaping (Timeline<CalendarEntry>) -> Void) {
        Task {
            var cache = DeskCache()
            var fault = false
            do {
                let disk = try CacheDisk.shared()
                cache = try disk.read()
                if let session = cache.session {
                    guard let account = try Vault.read(), account.session == session else { throw DeskError.unpaired }
                    do {
                        let now = Date(), day = Days.today(now)
                        let page = try await DeviceAPI(account).agenda(for:day)
                        cache = try disk.modify(session:session) { $0.save(Page(started:now,agenda:page),month:Days.month(day),acknowledged:[]) }
                    } catch DeskError.revoked {
                        try disk.clearIfCurrent(session)
                        cache = try disk.read()
                    } catch {
                        cache = try disk.read()
                        fault = true
                    }
                }
            } catch {
                if case DeskError.unpaired = error { cache = DeskCache() }
                fault = true
            }
            let current = Date()
            let midnight = Calendar.current.startOfDay(for:Calendar.current.date(byAdding:.day,value:1,to:current)!)
            let entry = CalendarEntry(date:current,cache:cache,fault:fault)
            let next = min(midnight,current.addingTimeInterval(1800))
            completion(Timeline(entries:[entry],policy:.after(next)))
        }
    }
}

struct CalendarWidgetView: View {
    let entry: CalendarEntry
    @Environment(\.widgetFamily) var family
    @ViewBuilder
    var body: some View {
        #if os(iOS)
        if family == .accessoryInline || family == .accessoryRectangular {
            let event = entry.agenda?.events(on:entry.day).first
            let label = event.map { $0.clock + " " + $0.title } ?? (entry.cache.paired ? "등록된 오늘 일정 없음" : "Windows PC 연결")
            if family == .accessoryInline {
                Text(label).privacySensitive().widgetURL(dayURL(entry.day)).containerBackground(.clear,for:.widget)
            } else {
                VStack(alignment:.leading,spacing:2) {
                    Text(Days.shortLabel(entry.day)).font(.caption.bold())
                    Text(label).font(.headline).lineLimit(2).privacySensitive()
                }.widgetURL(dayURL(entry.day)).containerBackground(.clear,for:.widget)
            }
        } else { home }
        #else
        home
        #endif
    }
    private var home: some View {
        VStack(alignment:.leading,spacing:6) {
            HStack {
                Text(family == .systemLarge ? Days.monthTitle(entry.day) : Days.shortLabel(entry.day))
                    .font(.headline).lineLimit(1).minimumScaleFactor(0.75)
                Spacer()
                if entry.fault { Image(systemName:"icloud.slash").foregroundStyle(.secondary).accessibilityLabel("저장된 일정") }
            }
            if !entry.cache.paired {
                Text("Windows PC 연결").font(.subheadline)
                Spacer(minLength:0)
            } else if family == .systemLarge {
                let cells = Days.grid(entry.day)
                let columns = Array(repeating:GridItem(.flexible(),spacing:2),count:7)
                VStack(spacing:3) {
                    LazyVGrid(columns:columns,spacing:2) {
                        ForEach(Days.weekdays,id:\.self) { Text($0).font(.caption2).foregroundStyle(.secondary).frame(maxWidth:.infinity) }
                        ForEach(cells,id:\.self) { day in
                            let events = entry.agenda?.events(on:day) ?? []
                            Link(destination:dayURL(day)) {
                                VStack(alignment:.leading,spacing:1) {
                                    Text(String(Int(day.suffix(2)) ?? 0)).font(.caption.weight(day == entry.day ? .bold : .regular))
                                    Text(events.first?.title ?? " ").font(.system(size:9)).lineLimit(1).privacySensitive()
                                }.frame(maxWidth:.infinity,minHeight:26,alignment:.topLeading).padding(1)
                                 .background(day == entry.day ? Color.accentColor.opacity(0.2) : Color.secondary.opacity(0.05))
                                 .foregroundStyle(Days.month(day) == Days.month(entry.day) ? Color.primary : Color.secondary)
                            }
                        }
                    }
                }
                Spacer(minLength:0)
            } else {
                let events = entry.agenda?.events(on:entry.day) ?? []
                let tasks = entry.agenda?.tasks.filter { !$0.done && $0.due == entry.day } ?? []
                if entry.agenda == nil {
                    Text("PC에서 일정을 받아오세요.").font(.caption).foregroundStyle(.secondary)
                } else if events.isEmpty && tasks.isEmpty {
                    Text("오늘 일정과 마감 할 일이 없습니다.").font(.subheadline).foregroundStyle(.secondary)
                }
                ForEach(Array(events.prefix(family == .systemSmall ? 1 : 2))) { item in
                    HStack(spacing:6) {
                        Text(item.clock).font(.caption.monospacedDigit()).foregroundStyle(.secondary)
                        Text(item.title).font(.subheadline).lineLimit(1)
                    }.privacySensitive()
                }
                if let task = tasks.first { Label(task.title,systemImage:"circle").font(.caption).lineLimit(1).privacySensitive() }
                Spacer(minLength:0)
            }
            if entry.fault, let saved = entry.cache.pageDate(for:entry.day) {
                Text("저장됨 \(saved.formatted(date:.abbreviated,time:.shortened))").font(.caption2).foregroundStyle(.secondary).lineLimit(1)
            }
        }.frame(maxWidth:.infinity,maxHeight:.infinity,alignment:.topLeading)
        .widgetURL(entry.cache.paired ? dayURL(entry.day) : URL(string:"ctrldesk://connect")!)
        .containerBackground(.background,for:.widget)
    }
    private func dayURL(_ day: String) -> URL { URL(string:"ctrldesk://day?date=" + day)! }
}
@main
struct CtrlDeskCalendarWidget: Widget {
    private var families: [WidgetFamily] {
        #if os(iOS)
        [.systemSmall,.systemMedium,.systemLarge,.accessoryInline,.accessoryRectangular]
        #else
        [.systemSmall,.systemMedium,.systemLarge]
        #endif
    }
    var body: some WidgetConfiguration {
        StaticConfiguration(kind:"CtrlDesk.Calendar",provider:CalendarProvider()) { entry in CalendarWidgetView(entry:entry) }
            .configurationDisplayName("CtrlDesk 업무 달력")
            .description("오늘 일정과 마감 할 일, 월간 업무 달력을 확인합니다.")
            .supportedFamilies(families)
    }
}
