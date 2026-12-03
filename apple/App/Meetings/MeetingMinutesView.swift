#if os(iOS)
import SwiftUI
import UIKit

@MainActor
struct MeetingMinutesView: View {
    let occurrence: MeetingOccurrence
    @ObservedObject var model: CompanionModel
    @State private var excerpt: MeetingExcerpt?
    @State private var deliveryMessage = ""
    @State private var clearDelivery = false
    @StateObject private var recorder: MeetingRecorder
    @Environment(\.dismiss) private var dismiss
    @Environment(\.scenePhase) private var phase
    @State private var deleting: MeetingClip?
    @State private var showTranscript = false
    @FocusState private var editing: Bool

    init(_ occurrence: MeetingOccurrence, model: CompanionModel) {
        self.model = model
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
                    if !recorder.draft.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
                        Button { selectExcerpt(recorder.draft) } label: { Label("필기에서 PC로 보낼 글 선택", systemImage: "paperplane") }
                            .accessibilityIdentifier("meeting-share-draft")
                    }
                }
                if let old = recorder.record.pendingShare {
                    Section("회의 글 전송 확인") {
                        Text(old.text).lineLimit(2)
                        Button("전송 상태 확인·다시 보내기") { selectExcerpt(old.text) }
                        Button("이 전송 대기 지우기", role: .destructive) { clearDelivery = true }
                    }
                }
                if !deliveryMessage.isEmpty { Text(deliveryMessage).font(.footnote).foregroundStyle(.secondary) }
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
        .sheet(item: $excerpt) { item in
            MeetingExcerptView(excerpt: item, pc: occurrence.pc, recorder: recorder, model: model) {
                deliveryMessage = "선택한 글을 PC로 보냈습니다."
                excerpt = nil
            }
        }
        .alert("회의 글 전송 대기를 지울까요?", isPresented: $clearDelivery) {
            Button("지우기", role: .destructive) { if let pending = recorder.record.pendingShare { recorder.clearSelection(pending.id) } }
            Button("취소", role: .cancel) {}
        } message: { Text("PC에서 수신 여부를 확인하세요. 회의 원문과 녹음은 보관합니다.") }
        .onAppear { recorder.load() }
        .onDisappear { if excerpt == nil { recorder.leave() } }
        .onChange(of: phase) { _, next in
            if next == .background { recorder.leave() }
            else if next == .active { recorder.refreshSpeechSupport() }
        }
    }
    private func selectExcerpt(_ text: String) {
        guard let account = model.credential, account.endpoint.pin == occurrence.pc else {
            deliveryMessage = "이 회의의 Windows PC로 다시 연결하세요."; return
        }
        editing = false
        if let old = recorder.record.pendingShare {
            if old.text != text { deliveryMessage = "지난 회의 글의 전송 상태를 먼저 확인하세요."; return }
            excerpt = MeetingExcerpt(text: old.text, session: old.session, delivery: old.id)
        } else { excerpt = MeetingExcerpt(text: text, session: account.session, delivery: nil) }
    }
    @ViewBuilder private func candidates(_ label: String, _ values: [String]) -> some View {
        if !values.isEmpty {
            VStack(alignment: .leading, spacing: 5) {
                Text(label).font(.caption.weight(.semibold)).foregroundStyle(.secondary)
                ForEach(values, id: \.self) { value in
                    HStack(alignment: .firstTextBaseline) {
                        Text(value).textSelection(.enabled).frame(maxWidth: .infinity, alignment: .leading)
                        Button { selectExcerpt(value) } label: { Image(systemName: "paperplane") }
                            .buttonStyle(.borderless).accessibilityLabel("\(label) 문장을 PC로 보내기")
                    }
                }
            }
        }
    }
}

private struct MeetingExcerpt: Identifiable {
    let id = UUID()
    let text: String
    let session: UUID
    let delivery: UUID?
}

@MainActor
final class MeetingExcerptInput: NSObject, ObservableObject, UITextViewDelegate {
    @Published private(set) var text: String
    private weak var editor: UITextView?

    init(_ original: String) { text = original }

    func attach(_ view: UITextView) {
        editor = view
        view.font = .preferredFont(forTextStyle: .body)
        view.adjustsFontForContentSizeCategory = true
        view.backgroundColor = .clear
        view.autocapitalizationType = .none
        view.autocorrectionType = .no
        view.spellCheckingType = .no
        view.smartDashesType = .no
        view.smartQuotesType = .no
        view.smartInsertDeleteType = .no
        view.inlinePredictionType = .no
        view.accessibilityLabel = "PC로 보낼 글"
        view.accessibilityIdentifier = "meeting-excerpt"
        view.text = text
        view.delegate = self
    }
    func textViewDidChange(_ textView: UITextView) {
        guard textView === editor else { return }
        let value = textView.text ?? ""
        if text != value { text = value }
    }
    func clear() {
        editor?.unmarkText()
        editor?.text = ""
        editor?.selectedRange = NSRange(location: 0, length: 0)
        if !text.isEmpty { text = "" }
    }
    func confirmed() -> String {
        guard let editor else { return text }
        if editor.markedTextRange != nil { editor.unmarkText() }
        textViewDidChange(editor)
        return text
    }
}

@MainActor
private struct MeetingExcerptEditor: UIViewRepresentable {
    let input: MeetingExcerptInput
    func makeUIView(context: Context) -> UITextView {
        let view = UITextView()
        input.attach(view)
        return view
    }
    func updateUIView(_ view: UITextView, context: Context) {
        // UIKit owns the selection and marked text until the user clears or confirms.
    }
}

@MainActor
private struct MeetingExcerptView: View {
    let excerpt: MeetingExcerpt
    let pc: String
    @ObservedObject var recorder: MeetingRecorder
    @ObservedObject var model: CompanionModel
    let sent: () -> Void
    @Environment(\.dismiss) private var dismiss
    @StateObject private var input: MeetingExcerptInput
    @State private var sending = false
    @State private var attempted = false
    @State private var notice = ""

    init(excerpt: MeetingExcerpt, pc: String, recorder: MeetingRecorder, model: CompanionModel, sent: @escaping () -> Void) {
        self.excerpt = excerpt; self.pc = pc; self.recorder = recorder; self.model = model; self.sent = sent
        _input = StateObject(wrappedValue: MeetingExcerptInput(excerpt.text))
    }
    var body: some View {
        NavigationStack {
            Form {
                Section {
                    if let existing = recorder.record.pendingShare {
                        Text(existing.text).textSelection(.enabled)
                        Text("PC 수신을 확인하지 못한 글입니다. 같은 전송 번호로 다시 확인합니다.").font(.footnote).foregroundStyle(.secondary)
                    } else {
                        MeetingExcerptEditor(input: input).frame(minHeight: 128)
                    }
                    HStack {
                        Text("\(input.text.utf16.count)/4000").font(.caption).foregroundStyle(.secondary)
                        if recorder.record.pendingShare == nil {
                            Spacer()
                            Button("입력 지우기", action: input.clear)
                                .font(.footnote).buttonStyle(.borderless)
                                .disabled(input.text.isEmpty || sending).accessibilityIdentifier("clear-meeting-excerpt")
                        }
                    }
                }
                if !notice.isEmpty { Text(notice).font(.footnote).foregroundStyle(.secondary) }
            }
            .navigationTitle("PC로 보낼 글").navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) { Button("취소") { dismiss() }.disabled(sending).accessibilityIdentifier("cancel-meeting-share") }
                ToolbarItem(placement: .confirmationAction) {
                    Button(sending ? "보내는 중…" : "확인하고 보내기") {
                        guard !sending else { return }
                        let selected = input.confirmed()
                        guard DeskHandoff.validText(selected) else { return }
                        let retry = excerpt.delivery ?? (attempted ? recorder.record.pendingShare?.id : nil)
                        sending = true; attempted = true
                        Task {
                            defer { sending = false }
                            do { try await recorder.sendSelection(selected, retry: retry, pc: pc, session: excerpt.session, model: model); sent() }
                            catch { notice = error.localizedDescription }
                        }
                    }.disabled(sending || !DeskHandoff.validText(input.text)).accessibilityIdentifier("send-meeting-share")
                }
            }
        }.presentationDetents([.medium,.large]).interactiveDismissDisabled(sending)
    }
}
#endif
