import SwiftUI
#if os(iOS)
import UIKit
import AVFoundation
import VisionKit
#else
import AppKit
#endif

struct ConnectionView: View {
    @ObservedObject var model: CompanionModel
    @Environment(\.dismiss) private var dismiss
    @Environment(\.scenePhase) private var phase
    @State private var removing = false
    @State private var copiedID: String?
    #if os(iOS)
    @State private var scanning = false
    @State private var scannerMessage = ""
    #endif
    var body: some View {
        ScrollView {
            VStack(alignment:.leading,spacing:16) {
                HStack {
                    Text("PC 연결").font(.title2.bold())
                    Spacer()
                    Button("닫기") { model.cancelAddressChange(); dismiss() }.accessibilityIdentifier("connection-close")
                }
                if let host = model.onlineHost {
                    HStack {
                        Label("\(host):\(String(model.credential?.endpoint.port ?? 0))",systemImage:"desktopcomputer").font(.headline).accessibilityIdentifier("current-pc-address")
                        Spacer()
                        if !model.changingAddress {
                            Button("주소 변경") { model.beginAddressChange() }.accessibilityIdentifier("change-pc-address")
                        }
                        Button("연결 해제",role:.destructive) { removing = true }.accessibilityIdentifier("disconnect")
                    }
                    Divider()
                    if model.changingAddress {
                        addressEditor
                    } else {
                    Text("PC로 보낼 텍스트").font(.headline)
                    TextEditor(text:$model.outgoing)
                        .frame(minHeight:80).padding(5).overlay(RoundedRectangle(cornerRadius:6).stroke(.secondary.opacity(0.45)))
                        .accessibilityLabel("PC로 보낼 텍스트").accessibilityIdentifier("outgoing-text")
                    HStack {
                        Text("\(model.outgoing.utf16.count)/4000").font(.caption).foregroundStyle(.secondary)
                        Spacer()
                        Button { Task { await model.sendText() } } label: { Label("PC로 보내기",systemImage:"paperplane") }
                            .buttonStyle(.borderedProminent).disabled(model.sendingText || !DeskHandoff.validText(model.outgoing)).accessibilityIdentifier("send-text")
                    }
                    if let draft = model.draft, !draft.text.isEmpty {
                        Text(draft.firstAttempt == nil ? "이 기기에 임시 저장됨" :
                            (draft.retriedAfterMove ? "전송 결과 확인 대기 · 직접 다시 보낼 수 있습니다." : "전송 결과 확인 대기 · 주소 변경 후 한 번 다시 보냅니다."))
                            .font(.caption).foregroundStyle(.secondary)
                    }
                    Divider()
                    HStack {
                        Text("PC에서 받은 글").font(.headline)
                        Spacer()
                        Button { Task { await model.fetchHandoffs() } } label: { Label("새로고침",systemImage:"arrow.clockwise") }.disabled(model.handoffsBusy)
                    }
                    if model.handoffs.isEmpty { Text(model.handoffsBusy ? "확인 중…" : "받은 글이 없습니다.").foregroundStyle(.secondary) }
                    ForEach(model.handoffs) { item in
                        VStack(alignment:.leading,spacing:6) {
                            Text(item.text).textSelection(.enabled)
                            HStack {
                                Button(copiedID == item.id ? "복사됨" : "복사") {
                                    #if os(iOS)
                                    UIPasteboard.general.setItems([["public.utf8-plain-text":item.text]], options:[.localOnly:true])
                                    #else
                                    NSPasteboard.general.clearContents()
                                    NSPasteboard.general.setString(item.text,forType:.string)
                                    #endif
                                    copiedID = item.id
                                }
                                Button("삭제",role:.destructive) { Task { await model.dismiss(item) } }.disabled(model.handoffsBusy)
                            }.font(.caption)
                        }
                        Divider()
                    }
                    if !model.handoffMessage.isEmpty { Text(model.handoffMessage).font(.caption).foregroundStyle(.secondary) }
                    }
                } else {
                    Text("Windows의 기기 연결에서 링크를 복사하세요. iPhone과 iPad는 카메라로 연결 QR을 스캔해도 됩니다.").foregroundStyle(.secondary)
                    SecureField("일회용 연결 링크",text:$model.pairingText).textFieldStyle(.roundedBorder).accessibilityIdentifier("pairing-link")
                    #if os(iOS)
                    if DataScannerViewController.isSupported {
                        Button { Task { await scan() } } label: { Label("Windows QR 스캔",systemImage:"qrcode.viewfinder") }
                    }
                    if !scannerMessage.isEmpty { Text(scannerMessage).font(.caption).foregroundStyle(.secondary) }
                    #endif
                    if let link = model.parsedLink {
                        Text("연결할 PC  \(link.endpoint.host) · \(String(link.endpoint.port))").font(.headline)
                        Text("인증서 지문  \(link.endpoint.pin.prefix(12))…\(link.endpoint.pin.suffix(8))").font(.caption.monospaced()).foregroundStyle(.secondary)
                    }
                    Button("이 PC에 연결") {
                        #if os(macOS)
                        let name = "Mac"
                        #else
                        let name = UIDevice.current.userInterfaceIdiom == .pad ? "iPad" : "iPhone"
                        #endif
                        Task { await model.pair(name:name) }
                    }.disabled(model.parsedLink == nil || model.busy).buttonStyle(.borderedProminent).accessibilityIdentifier("confirm-pc")
                }
                if !model.changingAddress && !model.message.isEmpty { Text(model.message).font(.caption).foregroundStyle(.secondary) }
            }.frame(maxWidth:.infinity,alignment:.leading).padding(20)
        }
        .frame(idealWidth:480,minHeight:320,idealHeight:520)
        .task(id:phase == .active ? model.credential?.session : nil) {
            guard phase == .active, model.credential != nil else { return }
            while !Task.isCancelled {
                await model.fetchHandoffs()
                do { try await Task.sleep(for:.seconds(20)) } catch { return }
            }
        }
        #if os(iOS)
        .sheet(isPresented:$scanning) {
            NavigationStack {
                PairScanner { payload in
                    if model.changingAddress { model.addressText = payload } else { model.pairingText = payload }
                    scanning = false
                } failed: {
                    scannerMessage = "카메라를 열 수 없습니다. Windows의 연결 링크를 붙여넣으세요."
                    scanning = false
                }
                .navigationTitle("Windows QR 스캔")
                .toolbar { ToolbarItem { Button("닫기") { scanning = false } } }
            }
        }
        #endif
        .confirmationDialog("이 기기에서 연결을 해제할까요?",isPresented:$removing) {
            Button("연결 해제",role:.destructive) { model.disconnect() }.accessibilityIdentifier("confirm-disconnect")
            Button("취소",role:.cancel) {}
        } message: {
            Text("저장한 일정, 전송 대기 \(model.cache.pending.count)건과 작성 중인 메모를 이 기기에서 지웁니다. PC의 기기 연결에서도 접근 권한을 해제할 수 있습니다.")
        }
    }
    private var addressEditor: some View {
        VStack(alignment:.leading, spacing:12) {
            Text("PC 주소 변경").font(.headline)
            Text("Windows 내 기기 연결에서 ‘기존 기기 주소 갱신’을 열어 링크를 복사하세요.").foregroundStyle(.secondary)
            TextField("주소 변경 링크", text:$model.addressText).textFieldStyle(.roundedBorder).accessibilityIdentifier("address-link")
                .autocorrectionDisabled()
                #if os(iOS)
                .textInputAutocapitalization(.never).keyboardType(.URL)
                #endif
            #if os(iOS)
            if DataScannerViewController.isSupported {
                Button { Task { await scan() } } label: { Label("주소 변경 QR 스캔", systemImage:"qrcode.viewfinder") }
            }
            if !scannerMessage.isEmpty { Text(scannerMessage).font(.caption).foregroundStyle(.secondary) }
            #endif
            let target = model.parsedAddress?.endpoint
            let matching = target != nil && target?.pin == model.credential?.endpoint.pin
            if let target {
                Text("새 PC 주소  \(target.host):\(String(target.port))").font(.subheadline.bold())
                Text(matching ? "등록한 PC의 인증서 지문과 일치합니다." : DeskError.otherPC.localizedDescription)
                    .font(.caption).foregroundStyle(.secondary)
            } else if !model.addressText.isEmpty {
                Text(DeskError.addressLink.localizedDescription).font(.caption).foregroundStyle(.secondary)
            }
            if let draft = model.draft, !draft.text.isEmpty {
                Text("저장된 메모 1건 · 일정·할 일 전송 대기 \(model.cache.pending.count)건").font(.caption).foregroundStyle(.secondary)
            } else if !model.cache.pending.isEmpty {
                Text("일정·할 일 전송 대기 \(model.cache.pending.count)건").font(.caption).foregroundStyle(.secondary)
            }
            HStack {
                Button(model.addressProbe == nil ? "확인하고 적용" : "PC 확인 중…") { Task { await model.changeAddress() } }
                    .buttonStyle(.borderedProminent).disabled(!matching || model.addressProbe != nil).accessibilityIdentifier("confirm-address")
                Button("취소") { model.cancelAddressChange() }.accessibilityIdentifier("cancel-address")
            }
            if !model.addressMessage.isEmpty { Text(model.addressMessage).font(.caption).foregroundStyle(.secondary) }
        }
    }
    #if os(iOS)
    @MainActor private func scan() async {
        scannerMessage = ""
        if await AVCaptureDevice.requestAccess(for:.video), DataScannerViewController.isAvailable {
            scanning = true
        } else {
            scannerMessage = "카메라 권한을 확인하거나 연결 링크를 붙여넣으세요."
        }
    }
    #endif
}
