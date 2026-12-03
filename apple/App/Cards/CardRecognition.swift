import Foundation
import ImageIO
import UniformTypeIdentifiers
import Vision

enum CardRecognition {
    // ImageIO rotates pixels using EXIF when creating the thumbnail; the new JPEG contains no camera/location metadata.
    static func image(_ bytes: Data) throws -> Data {
        guard let source = CGImageSourceCreateWithData(bytes as CFData,nil),
              let pixels = CGImageSourceCreateThumbnailAtIndex(source,0,[
                kCGImageSourceCreateThumbnailFromImageAlways:true, kCGImageSourceCreateThumbnailWithTransform:true,
                kCGImageSourceThumbnailMaxPixelSize:2048, kCGImageSourceShouldCacheImmediately:true] as CFDictionary)
        else { throw CardError.image }
        let result = NSMutableData()
        guard let target = CGImageDestinationCreateWithData(result,UTType.jpeg.identifier as CFString,1,nil) else { throw CardError.image }
        CGImageDestinationAddImage(target,pixels,[kCGImageDestinationLossyCompressionQuality:0.86] as CFDictionary)
        guard CGImageDestinationFinalize(target) else { throw CardError.image }
        return result as Data
    }
    static func lines(in image: Data) throws -> [String] {
        let request = VNRecognizeTextRequest()
        request.recognitionLevel = .accurate
        request.usesLanguageCorrection = true
        let supported = try request.supportedRecognitionLanguages()
        let languages = ["ko","en"].compactMap { preferred in supported.first(where:{ $0.hasPrefix(preferred) }) }
        if !languages.isEmpty { request.recognitionLanguages = languages }
        try VNImageRequestHandler(data:image,options:[:]).perform([request])
        return (request.results ?? []).sorted {
            if abs($0.boundingBox.midY - $1.boundingBox.midY) > 0.018 { return $0.boundingBox.midY > $1.boundingBox.midY }
            return $0.boundingBox.minX < $1.boundingBox.minX
        }.compactMap { $0.topCandidates(1).first?.string.trimmingCharacters(in:.whitespacesAndNewlines) }
         .filter { !$0.isEmpty }
    }
    static func parse(_ lines: [String]) -> BusinessCard {
        var result = BusinessCard()
        func firstMatch(_ pattern: String, in text: String) -> String? {
            guard let range = text.range(of:pattern,options:[.regularExpression,.caseInsensitive]) else { return nil }
            return String(text[range]).trimmingCharacters(in:.whitespaces)
        }
        func labelled(_ labels: String) -> String? {
            for line in lines {
                if let range = line.range(of:"^(?:"+labels+")[\\s:：|.-]+",options:[.regularExpression,.caseInsensitive]) {
                    let part = String(line[range.upperBound...]).trimmingCharacters(in:.whitespaces)
                    if !part.isEmpty { return part }
                }
            }
            return nil
        }
        result.email = lines.compactMap { firstMatch(#"[A-Z0-9._%+\-]+@[A-Z0-9.\-]+\.[A-Z]{2,}"#,in:$0) }.first ?? ""
        let numbers = [labelled("mobile|phone|telephone|tel|전화|휴대폰|휴대전화|연락처|M")].compactMap { $0 } + lines
        result.phone = numbers.compactMap { firstMatch(#"\+?[0-9][0-9\s().\-]{5,}[0-9]"#,in:$0) }
            .first(where:{ (7...16).contains($0.filter(\.isNumber).count) }) ?? ""
        result.company = labelled("회사명|회사|소속|company|organization") ?? lines.first {
            firstMatch(#"㈜|\(주\)|주식회사|\b(inc|ltd|corp|co\.|company)\b"#,in:$0) != nil
        } ?? ""
        result.role = labelled("직책|직함|직위|직급|title|role|position") ?? lines.first {
            firstMatch(#"팀장|과장|부장|대리|차장|대표이사|\b(engineer|manager|director)\b"#,in:$0) != nil
        } ?? ""
        result.name = labelled("성명|이름|name") ?? lines.first {
            $0 != result.company && $0 != result.role &&
            ($0.range(of:#"^[가-힣]{2,4}$"#,options:.regularExpression) != nil ||
             $0.range(of:#"^[A-Z][a-z]{1,20}(?: [A-Z][a-z]{1,20}){1,2}$"#,options:.regularExpression) != nil)
        } ?? ""
        return result
    }
}
