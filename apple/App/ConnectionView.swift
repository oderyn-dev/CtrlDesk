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
                    Button("닫기") { dismiss() }.accessibilityIdentifier("connection-close")
                }
                if let host = model.onlineHost {
                    HStack {
                        Label(host,systemImage:"desktopcomputer").font(.headline)
                        Spacer()
                        Button("연결 해제",role:.destructive) { removing = true }.disabled(model.busy || model.handoffsBusy).accessibilityIdentifier("disconnect")
                    }
                    Divider()
                    Text("PC로 보낼 텍스트").font(.headline)
                    TextEditor(text:$model.outgoing)
                        .frame(minHeight:80).padding(5).overlay(RoundedRectangle(cornerRadius:6).stroke(.secondary.opacity(0.45)))
                        .accessibilityLabel("PC로 보낼 텍스트").accessibilityIdentifier("outgoing-text")
                    HStack {
                        Text("\(model.outgoing.utf16.count)/4000").font(.caption).foregroundStyle(.secondary)
                        Spacer()
                        Button { Task { await model.sendText() } } label: { Label("PC로 보내기",systemImage:"paperplane") }
                            .buttonStyle(.borderedProminent).disabled(model.handoffsBusy || !DeskHandoff.validText(model.outgoing)).accessibilityIdentifier("send-text")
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
                if !model.message.isEmpty { Text(model.message).font(.caption).foregroundStyle(.secondary) }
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
                    model.pairingText = payload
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
            Text("저장한 일정과 전송 대기 \(model.cache.pending.count)건을 이 기기에서 지웁니다. PC의 기기 연결에서도 접근 권한을 해제할 수 있습니다.")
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
