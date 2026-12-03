#if os(iOS)
import SwiftUI
import VisionKit

struct PairScanner: UIViewControllerRepresentable {
    var received: (String) -> Void
    var failed: () -> Void
    final class Coordinator: NSObject, DataScannerViewControllerDelegate {
        let received: (String) -> Void
        var finished = false
        init(received: @escaping (String) -> Void) { self.received = received }
        func dataScanner(_ dataScanner: DataScannerViewController, didAdd addedItems: [RecognizedItem], allItems: [RecognizedItem]) {
            guard !finished else { return }
            for item in addedItems {
                if case .barcode(let barcode) = item, let payload = barcode.payloadStringValue,
                   (try? PairLink(payload)) != nil || (try? ReconnectLink(payload)) != nil {
                    finished = true
                    dataScanner.stopScanning()
                    received(payload)
                    return
                }
            }
        }
    }
    func makeCoordinator() -> Coordinator { Coordinator(received:received) }
    func makeUIViewController(context: Context) -> DataScannerViewController {
        let scanner = DataScannerViewController(recognizedDataTypes:[.barcode(symbologies:[.qr])],qualityLevel:.balanced,
                                                recognizesMultipleItems:false,isHighFrameRateTrackingEnabled:false,
                                                isPinchToZoomEnabled:true,isGuidanceEnabled:true,isHighlightingEnabled:true)
        scanner.delegate = context.coordinator
        DispatchQueue.main.async {
            do { try scanner.startScanning() } catch { failed() }
        }
        return scanner
    }
    func updateUIViewController(_ uiViewController: DataScannerViewController,context: Context) {}
    static func dismantleUIViewController(_ uiViewController: DataScannerViewController,coordinator: Coordinator) {
        uiViewController.stopScanning()
    }
}
#endif
