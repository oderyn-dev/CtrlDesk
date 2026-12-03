#if os(iOS)
import SwiftUI

@MainActor
struct MeetingMinutesView: View {
    let occurrence: MeetingOccurrence
    @StateObject private var recorder: MeetingRecorder
    @Environment(\.dismiss) private var dismiss
    @Environment(\.scenePhase) private var phase
    @State private var deleting: MeetingClip?
    @State private var showTranscript = false
    @FocusState private var editing: Bool

    init(_ occurrence: MeetingOccurrence) {
        self.occurrence = occurrence
        _recorder = StateObject(wrappedValue: MeetingRecorder(occurrence: occurrence))
    }
    private func time(_ seconds: Double) -> String {
        let s = max(0, Int(seconds))
        return s < 3_600 ? String(format: "%d:%02d", s / 60, s % 60) : String(format: "%d:%02d:%02d", s / 3_600, (s / 60) % 60, s % 60)
    }
    var body: some View {
        NavigationStack {
            Form {
                Section {
                    Text(occurrence.title).font(.title3.weight(.semibold))
                    Text([occurrence.day, occurrence.time].filter { !$0.isEmpty }.joined(separator: " · "))
                        .font(.subheadline.monospacedDigit()).foregroundStyle(.secondary)
                }
                Section {
                    if let clip = recorder.active {
                        HStack {
                            Label("녹음 중", systemImage: "record.circle.fill").foregroundStyle(.red)
                            Spacer()
                            TimelineView(.periodic(from: .now, by: 1)) { clock in
                                Text(time(clock.date.timeIntervalSince(clip.created))).monospacedDigit()
                            }
                        }
                        Button("녹음 중지", role: .destructive) { recorder.stop() }.accessibilityIdentifier("meeting-stop")
                    } else {
                        Toggle("기기 내 실시간 전사", isOn: $recorder.transcribe).disabled(recorder.requesting)
                        if recorder.transcribe {
                            Picker("전사 언어", selection: $recorder.language) {
                                Text("한국어").tag("ko-KR"); Text("Tiếng Việt").tag("vi-VN"); Text("English").tag("en-US")
                            }.disabled(recorder.requesting)
                            if !recorder.localSpeechReady {
                                Text("현재 기기에서 이 언어의 전사를 사용할 수 없습니다. 녹음과 필기는 가능합니다.").font(.footnote).foregroundStyle(.secondary)
                            }
                        }
                        Button {
                            editing = false; recorder.start()
                        } label: {
                            Label(recorder.requesting ? "마이크 확인 중…" : "녹음 시작", systemImage: "mic.fill")
                        }.accessibilityIdentifier("meeting-start").disabled(recorder.requesting)
                    }
                    if !recorder.status.isEmpty { Text(recorder.status).font(.footnote).foregroundStyle(.secondary) }
                    if !recorder.error.isEmpty { Text(recorder.error).font(.footnote).foregroundStyle(.red) }
                }
                Section("직접 필기") {
                    TextEditor(text: Binding(get: { recorder.draft }, set: recorder.saveDraft))
                        .frame(minHeight: 78).focused($editing).accessibilityLabel("직접 필기").accessibilityIdentifier("meeting-draft")
                }
                if !recorder.record.transcript.isEmpty || recorder.active != nil {
                    let notes = recorder.summary
                    Section {
                        if notes.topics.isEmpty && notes.decisions.isEmpty && notes.actions.isEmpty {
                            Text("발화가 확정되면 주요 논의와 결정·후속 작업 후보를 표시합니다.").font(.subheadline).foregroundStyle(.secondary)
                        }
                        candidates("주요 논의", notes.topics)
                        candidates("결정 후보", notes.decisions)
                        candidates("후속 작업 후보", notes.actions)
                    } header: { Text("발화에서 추출한 정리") }
                    Section {
                        DisclosureGroup("확정 전사 · \(recorder.record.transcript.count)", isExpanded: $showTranscript) {
                            ForEach(recorder.record.transcript) { item in
                                VStack(alignment: .leading, spacing: 3) {
                                    Text(time(item.offset)).font(.caption.monospacedDigit()).foregroundStyle(.secondary)
                                    Text(item.text).textSelection(.enabled)
                                }
                            }
                        }
                        if !recorder.partial.isEmpty {
                            VStack(alignment: .leading, spacing: 3) {
                                Text("듣는 중").font(.caption).foregroundStyle(.secondary)
                                Text(recorder.partial).foregroundStyle(.secondary)
                            }
                        }
                    }
                }
                let saved = recorder.record.clips.filter { !$0.open }
                if !saved.isEmpty {
                    Section("저장한 녹음") {
                        ForEach(saved.reversed()) { clip in
                            HStack {
                                Button { recorder.play(clip) } label: {
                                    Label(recorder.playing == clip.id ? "재생 중지" : "듣기", systemImage: recorder.playing == clip.id ? "stop.fill" : "play.fill")
                                }.buttonStyle(.borderless).disabled(recorder.active != nil || recorder.requesting)
                                VStack(alignment: .leading) {
                                    Text(clip.created, format: .dateTime.month().day().hour().minute())
                                    Text((clip.interrupted ? "중단 시점까지 · " : "") + time(clip.seconds)).font(.caption).foregroundStyle(.secondary)
                                }
                                Spacer()
                                Button(role: .destructive) { deleting = clip } label: { Image(systemName: "trash") }
                                    .buttonStyle(.borderless).accessibilityLabel("녹음 삭제")
                            }
                        }
                    }
                }
            }
            .navigationTitle("회의 기록").navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .confirmationAction) { Button("닫기") { recorder.leave(); dismiss() }.accessibilityIdentifier("close-meeting") }
                ToolbarItemGroup(placement: .keyboard) { Spacer(); Button("필기 완료") { editing = false } }
            }
            .confirmationDialog("이 녹음과 해당 전사를 삭제할까요?", isPresented: Binding(get: { deleting != nil }, set: { if !$0 { deleting = nil } }), presenting: deleting) { clip in
                Button("녹음·전사 삭제", role: .destructive) { recorder.remove(clip); deleting = nil }
                Button("취소", role: .cancel) { deleting = nil }
            } message: { _ in Text("직접 쓴 필기는 보관합니다.") }
        }
        .onAppear { recorder.load() }
        .onDisappear { recorder.leave() }
        .onChange(of: phase) { _, next in
            if next == .background { recorder.leave() }
            else if next == .active { recorder.refreshSpeechSupport() }
        }
    }
    @ViewBuilder private func candidates(_ label: String, _ values: [String]) -> some View {
        if !values.isEmpty {
            VStack(alignment: .leading, spacing: 5) {
                Text(label).font(.caption.weight(.semibold)).foregroundStyle(.secondary)
                ForEach(values, id: \.self) { Text($0).textSelection(.enabled) }
            }
        }
    }
}
#endif
