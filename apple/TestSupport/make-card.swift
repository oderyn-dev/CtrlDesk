// Synthetic source for Vision and system Photos picker tests. All names and contact details are fictional.
import AppKit
import Foundation

let args = CommandLine.arguments
guard args.count >= 2,
      let canvas = NSBitmapImageRep(bitmapDataPlanes:nil,pixelsWide:1200,pixelsHigh:750,bitsPerSample:8,
                                    samplesPerPixel:4,hasAlpha:true,isPlanar:false,colorSpaceName:.deviceRGB,bytesPerRow:0,bitsPerPixel:0),
      let context = NSGraphicsContext(bitmapImageRep:canvas) else { exit(2) }
NSGraphicsContext.saveGraphicsState()
NSGraphicsContext.current = context
NSColor.white.setFill()
NSBezierPath(rect:NSRect(x:0,y:0,width:1200,height:750)).fill()
if !args.contains("--blank") {
    let lines = ["이름: 민가상", "회사: 가상설계", "직책: 설계팀장", "Phone: +1 202-555-0144", "Email: card@example.test"]
    for (index,text) in lines.enumerated() {
        let font = NSFont(name:"AppleSDGothicNeo-SemiBold",size:55) ?? NSFont.systemFont(ofSize:55,weight:.medium)
        (text as NSString).draw(at:NSPoint(x:84,y:CGFloat(610-index*113)),withAttributes:[.font:font,.foregroundColor:NSColor.black])
    }
}
NSGraphicsContext.restoreGraphicsState()
guard let png = canvas.representation(using:.png,properties:[:]) else { exit(3) }
try png.write(to:URL(fileURLWithPath:args[1]))
