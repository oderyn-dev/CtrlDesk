import SwiftUI

@main
struct CtrlDeskCompanion: App {
    #if os(iOS)
    @UIApplicationDelegateAdaptor(LinkApplicationDelegate.self) private var linkDelegate
    #endif
    #if os(macOS)
    @StateObject private var desktopCalendar = MacDeskPanel()
    #endif
    @StateObject private var model = CompanionModel()
    @Environment(\.scenePhase) private var phase
    private func calendarWindows<Content: View>(@ViewBuilder _ content: @escaping () -> Content) -> WindowGroup<Content> {
        #if os(macOS)
        return WindowGroup(id: MacDeskPanel.mainSceneID, content: content)
        #else
        return WindowGroup(content: content)
        #endif
    }
    var body: some Scene {
        calendarWindows {
            DeskView(model:model)
                .onAppear {
                    model.start()
                    #if os(iOS)
                    IncomingLinks.attach(model)
                    #endif
                }
                .onOpenURL { model.open($0) }
                .onChange(of:phase) { _, value in if value == .active { model.start() } }
                .task(id:phase == .active ? model.credential?.session : nil) {
                    guard phase == .active, model.credential != nil else { return }
                    while !Task.isCancelled {
                        do { try await Task.sleep(for:.seconds(45)) } catch { return }
                        await model.refresh()
                    }
                }
                #if os(macOS)
                .frame(minWidth:480,minHeight:540)
                .modifier(MacDeskAttachment(model: model, panel: desktopCalendar))
                #endif
        }
        #if os(macOS)
        .defaultSize(width:960,height:660)
        .commands {
            CommandGroup(after: .toolbar) {
                Button(desktopCalendar.visible ? "바탕화면 달력 숨기기" : "바탕화면 달력 표시") {
                    desktopCalendar.setVisible(!desktopCalendar.visible)
                }
            }
        }
        #endif
    }
}

struct DeskView: View {
    @ObservedObject var model: CompanionModel
    @State private var entrySheet = false
    @State private var meetingTitle: String?
    #if os(iOS)
    @State private var meetingRecord: MeetingOccurrence?
    @State private var cardsOpen = false
    #endif
    private let columns = Array(repeating:GridItem(.flexible(),spacing:1),count:7)
    var body: some View {
        NavigationStack {
            GeometryReader { size in
                if size.size.width >= 760 {
                    HStack(alignment:.top,spacing:22) {
                        ScrollView { calendar(wide:true) }.frame(maxWidth:.infinity)
                        Divider()
                        ScrollView { agenda }.frame(width:min(350,size.size.width * 0.34))
                    }.padding(20)
                } else {
                    ScrollView { VStack(alignment:.leading,spacing:20) { calendar(wide:false); Divider(); agenda }.padding(14) }
                }
            }
            .navigationTitle("업무 달력")
            .toolbar {
                #if os(iOS)
                ToolbarItem {
                    Button { cardsOpen = true } label: { Label("명함첩",systemImage:"person.text.rectangle") }
                        .accessibilityIdentifier("open-business-cards")
                }
                #endif
                ToolbarItem { Button { model.connectionSheet = true } label: { Label("PC 연결 · 텍스트",systemImage:"display.2") }.accessibilityIdentifier("pc-connection") }
                ToolbarItem { Button { Task { await model.refresh() } } label: { Label("새로고침",systemImage:"arrow.clockwise") }.disabled(model.busy || model.credential == nil) }
            }
        }
        .sheet(isPresented:$model.connectionSheet, onDismiss:{ model.cancelAddressChange() }) { ConnectionView(model:model) }
        .sheet(isPresented:$entrySheet) { EntryView(model:model) }
        #if os(iOS)
        .sheet(isPresented:$cardsOpen) { BusinessCardsView() }
        .sheet(item: $meetingRecord) { MeetingMinutesView($0, model: model) }
        #endif
        .confirmationDialog("작성 중인 메모에 회의 제목을 추가할까요?",
                            isPresented:Binding(get:{ meetingTitle != nil }, set:{ if !$0 { meetingTitle = nil } }),
                            presenting:meetingTitle) { title in
            Button("메모에 제목 추가") { model.outgoing += "\n" + title; model.connectionSheet = true }
            Button("작성 중인 메모 열기") { model.connectionSheet = true }
            Button("취소",role:.cancel) {}
        }
    }
    private func calendar(wide: Bool) -> some View {
        VStack(alignment:.leading,spacing:10) {
            HStack {
                Text(Days.monthTitle(model.selected)).font(.title2.bold()).accessibilityAddTraits(.isHeader)
                Spacer()
                Button { model.select(Days.shifted(model.selected,months:-1)) } label: { Image(systemName:"chevron.left") }.accessibilityLabel("이전 달").accessibilityIdentifier("previous-month")
                Button("오늘") { model.select(Days.today()) }
                Button { model.select(Days.shifted(model.selected,months:1)) } label: { Image(systemName:"chevron.right") }.accessibilityLabel("다음 달")
            }.buttonStyle(.borderless)
            LazyVGrid(columns:columns,spacing:1) {
                ForEach(Days.weekdays,id:\.self) { Text($0).font(.caption).foregroundStyle(.secondary).padding(.vertical,4).frame(maxWidth:.infinity) }
                ForEach(Days.grid(model.selected),id:\.self) { day in
                    dayCell(day,wide:wide)
                }
            }
        }
    }
    private func dayCell(_ day: String, wide: Bool) -> some View {
        let events = model.agenda?.events(on:day) ?? []
        let seenMonth = Days.month(day) == Days.month(model.selected)
        let isSelected = day == model.selected
        let isToday = day == Days.today()
        let number = String(Int(day.suffix(2)) ?? 0)
        return Button { model.select(day) } label: {
            VStack(alignment:.leading,spacing:3) {
                Text(number).font(.subheadline.weight(isToday || isSelected ? .bold : .regular))
                    .foregroundStyle(isToday ? Color.accentColor : (seenMonth ? Color.primary : Color.secondary))
                if wide {
                    if let first = events.first {
                        Text(first.title).font(.caption2).lineLimit(2).fixedSize(horizontal:false,vertical:true).foregroundStyle(.secondary)
                        if events.count > 1 { Text("+\(events.count-1)").font(.caption2).foregroundStyle(.secondary) }
                    }
                } else if !events.isEmpty {
                    Capsule().fill(Color.accentColor).frame(width:12,height:3).accessibilityHidden(true)
                }
                Spacer(minLength:0)
            }.padding(5).frame(maxWidth:.infinity,minHeight:wide ? 72 : 42,alignment:.topLeading)
                .background(isSelected ? Color.accentColor.opacity(0.16) : Color.secondary.opacity(seenMonth ? 0.065 : 0.025))
                .overlay(alignment:.topLeading) { if isToday { Rectangle().fill(Color.accentColor).frame(width:2) } }
                .contentShape(Rectangle())
        }.buttonStyle(.plain)
         .accessibilityLabel("\(Days.shortLabel(day)), \(events.count)개 일정\(isToday ? ", 오늘" : "")")
         .accessibilityAddTraits(isSelected ? [.isSelected] : [])
    }
    private var agenda: some View {
        VStack(alignment:.leading,spacing:14) {
            HStack {
                Text(Days.shortLabel(model.selected)).font(.headline)
                Spacer()
                if model.credential != nil {
                    Button { entrySheet = true } label: { Label("추가",systemImage:"plus") }.accessibilityIdentifier("add-entry")
                }
            }
            if model.credential == nil {
                Text("Windows와 연결하면 일정과 할 일을 여기에서 확인할 수 있습니다.").foregroundStyle(.secondary)
                Button("Windows PC 연결") { model.connectionSheet = true }.buttonStyle(.borderedProminent)
            } else {
                let events = model.agenda?.events(on:model.selected) ?? []
                if model.agenda == nil {
                    Text(model.busy ? "일정을 불러오는 중…" : "이 달의 일정을 아직 받지 못했습니다.").font(.subheadline).foregroundStyle(.secondary)
                } else if events.isEmpty { Text("이날 등록한 일정이 없습니다.").font(.subheadline).foregroundStyle(.secondary) }
                ForEach(events) { event in
                    HStack(alignment:.top,spacing:9) {
                        Text(event.clock).font(.caption.monospacedDigit()).foregroundStyle(.secondary).frame(minWidth:32,alignment:.leading)
                        #if os(iOS)
                        if event.kind == "meeting", let pc = model.credential?.endpoint.pin {
                            Button {
                                meetingRecord = MeetingOccurrence(pc: pc, event: event.id, title: event.title, day: event.day, time: event.clock)
                            } label: {
                                HStack {
                                    Text(event.title).frame(maxWidth: .infinity, alignment: .leading)
                                    Image(systemName: "waveform.and.mic").font(.subheadline).foregroundStyle(.secondary)
                                }.contentShape(Rectangle())
                            }.buttonStyle(.plain).accessibilityIdentifier("open-meeting-record").accessibilityHint("회의 녹음과 필기 열기")
                        } else { Text(event.title).frame(maxWidth: .infinity, alignment: .leading) }
                        #else
                        Text(event.title).frame(maxWidth:.infinity,alignment:.leading)
                        #endif
                        if event.kind == "meeting" {
                            Button {
                                if model.outgoing.isEmpty { model.outgoing = event.title; model.connectionSheet = true }
                                else { meetingTitle = event.title }
                            } label: { Image(systemName:"paperplane") }
                                .buttonStyle(.borderless).accessibilityLabel("이 회의 제목을 PC로 보내기")
                        }
                    }
                }
                Divider()
                Text("내 할 일").font(.headline)
                if let tasks = model.agenda?.tasks, tasks.isEmpty { Text("등록한 할 일이 없습니다.").font(.subheadline).foregroundStyle(.secondary) }
                ForEach(model.agenda?.tasks ?? []) { task in
                    let pending = model.cache.pending.first { $0.task?.id == task.id }
                    let done = pending?.task?.done ?? task.done
                    Button { model.toggle(task) } label: {
                        HStack(alignment:.firstTextBaseline,spacing:9) {
                            Image(systemName:done ? "checkmark.circle.fill" : "circle").foregroundStyle(done ? Color.accentColor : Color.secondary)
                            Text(task.title).strikethrough(done).frame(maxWidth:.infinity,alignment:.leading)
                            if let due = task.due, !due.isEmpty { Text(String(due.suffix(5))).font(.caption).foregroundStyle(.secondary) }
                        }.contentShape(Rectangle())
                    }.buttonStyle(.plain).disabled(pending != nil)
                }
                if !model.cache.pending.isEmpty {
                    Divider()
                    Text("PC 전송 대기 \(model.cache.pending.count)").font(.subheadline.weight(.semibold))
                    ForEach(model.cache.pending) { op in
                        HStack {
                            Text(op.title).font(.subheadline)
                            Spacer()
                            if op.conflict { Button("PC 상태 적용") { model.discardConflict(op) }.font(.caption) }
                        }
                    }
                }
                if let stamp = model.cache.pageDate(for:model.selected) {
                    Text("최근 동기화 \(stamp.formatted(date:.abbreviated,time:.shortened))").font(.caption).foregroundStyle(.secondary)
                }
                if let notice = Agenda.zoneNotice(model.agenda?.zone) {
                    Text(notice).font(.caption).foregroundStyle(.secondary)
                }
            }
            if !model.message.isEmpty { Text(model.message).font(.caption).foregroundStyle(.secondary) }
        }.frame(maxWidth:.infinity,alignment:.leading)
    }
}

private struct EntryView: View {
    @ObservedObject var model: CompanionModel
    @Environment(\.dismiss) private var dismiss
    @State private var title = ""
    @State private var start = ""
    @State private var kind = "event"
    var body: some View {
        VStack(alignment:.leading,spacing:16) {
            HStack { Text(Days.shortLabel(model.selected)).font(.headline); Spacer(); Button("닫기") { dismiss() } }
            Picker("항목",selection:$kind) { Text("일정").tag("event"); Text("할 일").tag("task") }.pickerStyle(.segmented)
            TextField("제목",text:$title).textFieldStyle(.roundedBorder).accessibilityIdentifier("entry-title")
            if kind == "event" {
                TextField("시작 시간 (예: 09:30, 종일이면 비움)",text:$start).textFieldStyle(.roundedBorder)
                if !start.isEmpty && !Days.validTime(start) { Text("시간은 00:00에서 23:59 사이로 입력하세요.").font(.caption) }
            }
            Button("저장") { if model.add(title:title,start:kind == "task" ? "" : start,kind:kind) { dismiss() } }
                .buttonStyle(.borderedProminent).accessibilityIdentifier("save-entry")
                .disabled(!Days.validTitle(title) || (kind == "event" && !start.isEmpty && !Days.validTime(start)))
            if !model.message.isEmpty { Text(model.message).font(.caption).foregroundStyle(.secondary) }
            Spacer(minLength:0)
        }.padding(20).frame(idealWidth:420,minHeight:245)
        #if os(iOS)
        .presentationDetents([.medium,.large])
        #endif
    }
}
