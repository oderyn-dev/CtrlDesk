#if os(iOS)
import SwiftUI
import PhotosUI
import AVFoundation

struct BusinessCardsView: View {
    @Environment(\.dismiss) private var dismiss
    @State private var items: [BusinessCard] = []
    @State private var search = ""
    @State private var editing: BusinessCard?
    @State private var error = ""
    private let book = BusinessCardBook.local

    var body: some View {
        NavigationStack {
            List {
                if !error.isEmpty { Text(error).foregroundStyle(.red) }
                let filtered = items.filter { $0.matches(search) }
                if filtered.isEmpty {
                    Text(search.isEmpty ? "아직 저장한 명함이 없습니다." : "일치하는 명함이 없습니다.").foregroundStyle(.secondary)
                }
                ForEach(filtered) { card in
                    Button { editing = card } label: {
                        VStack(alignment:.leading,spacing:4) {
                            Text(card.title).font(.headline).foregroundStyle(.primary)
                            let subtitle = [card.company == card.title ? "" : card.company,card.role].filter { !$0.isEmpty }.joined(separator:" · ")
                            if !subtitle.isEmpty { Text(subtitle).font(.subheadline).foregroundStyle(.secondary) }
                            else if !card.email.isEmpty && card.email != card.title { Text(card.email).font(.subheadline).foregroundStyle(.secondary) }
                        }.padding(.vertical,3)
                    }.accessibilityIdentifier("saved-business-card")
                }
            }
            .navigationTitle("명함첩")
            .searchable(text:$search,placement:.navigationBarDrawer(displayMode:.always),prompt:"이름, 회사, 전화번호 검색")
            .toolbar {
                ToolbarItem(placement:.cancellationAction) { Button("닫기") { dismiss() }.accessibilityIdentifier("close-cards") }
                ToolbarItem(placement:.primaryAction) {
                    Button { editing = BusinessCard() } label: { Label("명함 추가",systemImage:"plus") }.accessibilityIdentifier("new-card")
                }
            }
            .task { await reload() }
            .sheet(item:$editing,onDismiss:{ Task { await reload() } }) { card in
                BusinessCardEditor(initial:card,existing:items.contains { $0.id == card.id },book:book)
            }
        }
    }
    @MainActor private func reload() async {
        do { items = try await book.all(); error = "" }
        catch { self.error = "저장된 명함을 열 수 없습니다. " + error.localizedDescription }
    }
}

private struct BusinessCardEditor: View {
    let initial: BusinessCard
    let existing: Bool
    let book: BusinessCardBook
    @Environment(\.dismiss) private var dismiss
    @State private var card: BusinessCard
    @State private var photo: Data?
    @State private var photoChange = CardPhotoChange.keep
    @State private var selectedPhoto: PhotosPickerItem?
    @State private var camera = false
    @State private var openSettings = false
    @State private var showPhoto = false
    @State private var removing = false
    @State private var reading = false
    @State private var saving = false
    @State private var message = ""
    @State private var recognized: [String] = []
    @State private var imageTask: Task<Void,Never>?

    init(initial: BusinessCard, existing: Bool, book: BusinessCardBook) {
        self.initial = initial
        self.existing = existing
        self.book = book
        _card = State(initialValue:initial)
    }
    var body: some View {
        NavigationStack {
            Form {
                Section("명함 사진") {
                    if let photo, let image = UIImage(data:photo) {
                        Button { showPhoto = true } label: {
                            Image(uiImage:image).resizable().scaledToFit().frame(maxWidth:.infinity,maxHeight:155)
                        }.accessibilityLabel("명함 사진 크게 보기").accessibilityIdentifier("card-image")
                    }
                    HStack(spacing:18) {
                        Button { Task { await openCamera() } } label: { Label("촬영",systemImage:"camera") }
                            .buttonStyle(.borderless).accessibilityIdentifier("capture-card")
                        PhotosPicker(selection:$selectedPhoto, matching:.images) {
                            Label("사진 선택",systemImage:"photo.on.rectangle")
                        }.buttonStyle(.borderless).accessibilityIdentifier("pick-card-photo")
                        if photo != nil {
                            Spacer()
                            Button("사진 제거",role:.destructive) {
                                imageTask?.cancel(); photo = nil; photoChange = .remove
                                recognized = []; reading = false; message = ""
                            }.buttonStyle(.borderless)
                        }
                    }
                    if reading { ProgressView("글자 인식 중") }
                    if !message.isEmpty { Text(message).font(.footnote).foregroundStyle(.secondary) }
                    if openSettings, let settings = URL(string:UIApplication.openSettingsURLString) {
                        Link("카메라 권한 설정",destination:settings)
                    }
                }
                Section("연락처") {
                    field("이름",text:$card.name,id:"card-name")
                    field("회사",text:$card.company,id:"card-company")
                    field("직책",text:$card.role,id:"card-role")
                    field("전화",text:$card.phone,id:"card-phone").keyboardType(.phonePad)
                    field("이메일",text:$card.email,id:"card-email").keyboardType(.emailAddress).textInputAutocapitalization(.never)
                }
                if !recognized.isEmpty {
                    DisclosureGroup("인식한 글") { Text(recognized.joined(separator:"\n")).font(.subheadline).textSelection(.enabled) }
                }
                if existing {
                    Button("명함 삭제",role:.destructive) { removing = true }.accessibilityIdentifier("delete-card")
                }
            }
            .scrollDismissesKeyboard(.interactively)
            .navigationTitle(existing ? "명함 편집" : "명함 추가")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement:.cancellationAction) {
                    Button("취소") { imageTask?.cancel(); dismiss() }.disabled(saving).accessibilityIdentifier("cancel-card")
                }
                ToolbarItem(placement:.confirmationAction) {
                    Button("저장") { save() }.disabled(saving || reading || (!card.hasDetails && photo == nil))
                        .accessibilityIdentifier("save-card")
                }
            }
            .task {
                if let saved = try? await book.image(for:initial), case .keep = photoChange { photo = saved }
            }
            .onChange(of:selectedPhoto) { _, selection in
                guard let selection else { return }
                processPhoto { guard let bytes = try await selection.loadTransferable(type:Data.self) else { throw CardError.image }; return bytes }
            }
            .onDisappear { imageTask?.cancel() }
            .fullScreenCover(isPresented:$camera) {
                CardCamera { image in
                    camera = false
                    if let image { processPhoto { guard let data = image.jpegData(compressionQuality:0.94) else { throw CardError.image }; return data } }
                }.ignoresSafeArea()
            }
            .sheet(isPresented:$showPhoto) {
                NavigationStack {
                    if let photo, let image = UIImage(data:photo) {
                        Image(uiImage:image).resizable().scaledToFit().frame(maxWidth:.infinity,maxHeight:.infinity)
                            .navigationTitle("명함 사진").navigationBarTitleDisplayMode(.inline)
                            .toolbar { ToolbarItem { Button("닫기") { showPhoto = false } } }
                    }
                }
            }
            .confirmationDialog("이 명함과 저장한 사진을 삭제할까요?",isPresented:$removing) {
                Button("삭제",role:.destructive) {
                    Task {
                        do { try await book.remove(initial.id); dismiss() } catch { message = error.localizedDescription }
                    }
                }.accessibilityIdentifier("confirm-card-delete")
                Button("취소",role:.cancel) {}
            }
        }
    }
    private func field(_ name: String,text: Binding<String>,id: String) -> some View {
        HStack {
            Text(name).frame(width:55,alignment:.leading)
            TextField(name,text:text).autocorrectionDisabled().accessibilityIdentifier(id)
        }
    }
    @MainActor private func openCamera() async {
        openSettings = false
        guard UIImagePickerController.isSourceTypeAvailable(.camera) else {
            message = "이 기기에서 카메라를 사용할 수 없습니다. 사진을 선택하거나 직접 입력하세요."; return
        }
        let status = AVCaptureDevice.authorizationStatus(for:.video)
        let allowed: Bool
        if status == .notDetermined { allowed = await AVCaptureDevice.requestAccess(for:.video) }
        else { allowed = status == .authorized }
        guard allowed else {
            message = "카메라 접근을 허용하거나 사진 선택을 사용하세요."
            openSettings = true; return
        }
        message = ""
        camera = true
    }
    @MainActor private func processPhoto(_ load: @escaping @MainActor () async throws -> Data) {
        imageTask?.cancel()
        reading = true; message = ""; recognized = []; openSettings = false
        imageTask = Task {
            defer { if !Task.isCancelled { reading = false } }
            do {
                let input = try await load()
                let display = try await Task.detached(priority:.userInitiated) { try CardRecognition.image(input) }.value
                try Task.checkCancellation()
                photo = display; photoChange = .replace(display)
                let lines = try await Task.detached(priority:.userInitiated) { try CardRecognition.lines(in:display) }.value
                try Task.checkCancellation()
                recognized = lines
                card.fillEmptyFields(from:CardRecognition.parse(lines))
                message = lines.isEmpty ? "사진에서 글자를 읽지 못했습니다. 직접 입력한 뒤 사진과 함께 저장하세요." : "인식한 연락처를 확인한 뒤 저장하세요."
            } catch {
                guard !Task.isCancelled else { return }
                if photo != nil { message = "사진이 첨부되어 있습니다. 연락처를 직접 입력한 뒤 저장하세요." }
                else { message = CardError.image.localizedDescription }
            }
        }
    }
    @MainActor private func save() {
        guard !saving else { return }
        saving = true
        Task {
            do { try await book.save(card,photo:photoChange); dismiss() }
            catch { message = error.localizedDescription }
            saving = false
        }
    }
}

private struct CardCamera: UIViewControllerRepresentable {
    let finish: (UIImage?) -> Void
    final class Coordinator: NSObject, UIImagePickerControllerDelegate, UINavigationControllerDelegate {
        let finish: (UIImage?) -> Void
        init(_ finish: @escaping (UIImage?) -> Void) { self.finish = finish }
        func imagePickerController(_ picker: UIImagePickerController,didFinishPickingMediaWithInfo info: [UIImagePickerController.InfoKey:Any]) {
            finish(info[.originalImage] as? UIImage)
        }
        func imagePickerControllerDidCancel(_ picker: UIImagePickerController) { finish(nil) }
    }
    func makeCoordinator() -> Coordinator { Coordinator(finish) }
    func makeUIViewController(context: Context) -> UIImagePickerController {
        let controller = UIImagePickerController()
        controller.sourceType = .camera
        controller.cameraCaptureMode = .photo
        controller.delegate = context.coordinator
        return controller
    }
    func updateUIViewController(_ controller: UIImagePickerController,context: Context) {}
}
#endif
