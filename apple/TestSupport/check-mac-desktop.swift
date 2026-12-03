import CoreGraphics
import Foundation

// WindowServer exposes window owner, layer and bounds without reading another app's title or content.
guard CommandLine.arguments.count == 2, let pid = Int(CommandLine.arguments[1]) else { exit(2) }
let expectedLayer = Int(CGWindowLevelForKey(.desktopIconWindow)) + 1
let deadline = Date().addingTimeInterval(12)
while Date() < deadline {
    if let all = CGWindowListCopyWindowInfo(.optionOnScreenOnly, kCGNullWindowID) as? [[String: Any]] {
        let own = all.filter { ($0[kCGWindowOwnerPID as String] as? NSNumber)?.intValue == pid }
        let main = own.contains { ($0[kCGWindowLayer as String] as? NSNumber)?.intValue == 0 }
        let month = own.contains { window in
            guard (window[kCGWindowLayer as String] as? NSNumber)?.intValue == expectedLayer,
                  let bounds = window[kCGWindowBounds as String] as? [String: NSNumber] else { return false }
            return (bounds["Width"]?.doubleValue ?? 0) >= 300 && (bounds["Height"]?.doubleValue ?? 0) >= 290
        }
        if main && month {
            print("Preview has an on-screen main window and a desktop calendar at WindowServer layer \(expectedLayer).")
            exit(0)
        }
    }
    Thread.sleep(forTimeInterval: 0.25)
}
FileHandle.standardError.write(Data("Preview did not register both its main and desktop-layer windows.\n".utf8))
exit(1)
