import Foundation
import Darwin

struct BusinessCard: Identifiable, Codable, Equatable {
    var id = UUID()
    var name = ""
    var company = ""
    var role = ""
    var phone = ""
    var email = ""
    var photoID: UUID?
    var updated = Date()
    private var values: [String] { [name,company,role,phone,email] }
    var hasDetails: Bool { values.contains { !$0.trimmingCharacters(in:.whitespacesAndNewlines).isEmpty } }
    var title: String { [name,company,email,phone,role].first { !$0.isEmpty } ?? "명함 사진" }
    func matches(_ query: String) -> Bool {
        let query = query.trimmingCharacters(in:.whitespacesAndNewlines)
        if query.isEmpty { return true }
        if values.contains(where:{ $0.range(of:query,options:[.caseInsensitive,.diacriticInsensitive]) != nil }) { return true }
        let digits = query.filter(\.isNumber)
        return digits.count >= 3 && query.allSatisfy { $0.isNumber || " +()-.".contains($0) } && phone.filter(\.isNumber).contains(digits)
    }
    mutating func trim() {
        name = name.trimmingCharacters(in:.whitespacesAndNewlines)
        company = company.trimmingCharacters(in:.whitespacesAndNewlines)
        role = role.trimmingCharacters(in:.whitespacesAndNewlines)
        phone = phone.trimmingCharacters(in:.whitespacesAndNewlines)
        email = email.trimmingCharacters(in:.whitespacesAndNewlines)
    }
    mutating func fillEmptyFields(from other: BusinessCard) {
        for key in [\BusinessCard.name,\.company,\.role,\.phone,\.email] where self[keyPath:key].isEmpty {
            self[keyPath:key] = other[keyPath:key]
        }
    }
}

enum CardPhotoChange { case keep, remove, replace(Data) }
enum CardError: LocalizedError {
    case empty, image, missing
    var errorDescription: String? {
        switch self {
        case .empty: return "명함 사진이나 연락처 항목을 하나 이상 입력하세요."
        case .image: return "사진을 읽지 못했습니다. 다른 사진을 선택하거나 직접 입력하세요."
        case .missing: return "저장한 명함을 찾을 수 없습니다."
        }
    }
}

// This directory belongs only to the app. A calendar registration or WidgetKit has no access to it.
actor BusinessCardBook {
    static let local = BusinessCardBook(directory:FileManager.default.urls(for:.applicationSupportDirectory,in:.userDomainMask)[0]
                                        .appendingPathComponent("BusinessCards",isDirectory:true))
    let directory: URL
    init(directory: URL) { self.directory = directory }

    private func prepare(_ folder: URL) throws {
        var location = folder
        try FileManager.default.createDirectory(at:location,withIntermediateDirectories:true,attributes:[.posixPermissions:0o700])
        var settings = URLResourceValues()
        settings.isExcludedFromBackup = true
        try location.setResourceValues(settings)
    }
    private func write(_ bytes: Data, to url: URL) throws {
        let staged = url.deletingLastPathComponent().appendingPathComponent(".new-" + UUID().uuidString)
        defer { try? FileManager.default.removeItem(at:staged) }
        #if os(iOS)
        try bytes.write(to:staged,options:[.withoutOverwriting,.completeFileProtection])
        #else
        try bytes.write(to:staged,options:.withoutOverwriting)
        #endif
        try FileManager.default.setAttributes([.posixPermissions:0o600],ofItemAtPath:staged.path)
        guard Darwin.rename(staged.path,url.path) == 0 else { throw POSIXError(POSIXErrorCode(rawValue:errno) ?? .EIO) }
    }
    private func folder(_ id: UUID) -> URL { directory.appendingPathComponent(id.uuidString,isDirectory:true) }
    private func photo(_ id: UUID, in folder: URL) -> URL { folder.appendingPathComponent(id.uuidString+".jpg") }
    private func record(_ folder: URL) -> URL { folder.appendingPathComponent("card.json") }
    func all() throws -> [BusinessCard] {
        try prepare(directory)
        var records = [BusinessCard]()
        for folder in try FileManager.default.contentsOfDirectory(at:directory,includingPropertiesForKeys:nil,options:.skipsHiddenFiles) {
            guard let id = UUID(uuidString:folder.lastPathComponent) else { continue }
            let url = record(folder)
            if FileManager.default.fileExists(atPath:url.path) {
                let card = try JSONDecoder().decode(BusinessCard.self,from:Data(contentsOf:url))
                guard card.id == id else { throw CardError.missing }
                records.append(card)
                // A terminated write may leave the previous immutable photo beside the committed record.
                for file in try FileManager.default.contentsOfDirectory(at:folder,includingPropertiesForKeys:nil)
                    where file.pathExtension == "jpg" && file.deletingPathExtension().lastPathComponent != card.photoID?.uuidString {
                    try? FileManager.default.removeItem(at:file)
                }
            } else {
                // Writes are serialized by this actor. This unpublished folder belongs to an interrupted first save.
                try FileManager.default.removeItem(at:folder)
            }
        }
        return records.sorted { $0.updated > $1.updated }
    }
    func image(for card: BusinessCard) throws -> Data? {
        guard let id = card.photoID else { return nil }
        return try Data(contentsOf:photo(id,in:folder(card.id)))
    }
    @discardableResult
    func save(_ input: BusinessCard, photo change: CardPhotoChange = .keep) throws -> BusinessCard {
        try prepare(directory)
        var value = input
        value.trim()
        let location = folder(value.id), url = record(location)
        let prior: BusinessCard? = FileManager.default.fileExists(atPath:url.path) ?
            try JSONDecoder().decode(BusinessCard.self,from:Data(contentsOf:url)) : nil
        let priorPhoto = prior?.photoID
        value.photoID = priorPhoto
        var bytes: Data?
        switch change {
        case .keep: break
        case .remove: value.photoID = nil
        case .replace(let data):
            guard !data.isEmpty else { throw CardError.image }
            value.photoID = UUID()
            bytes = data
        }
        guard value.hasDetails || value.photoID != nil else { throw CardError.empty }
        value.updated = Date()
        try prepare(location)
        var newPhoto: URL?
        do {
            if let id = value.photoID, let bytes {
                let file = photo(id,in:location)
                try write(bytes,to:file)
                newPhoto = file
            }
            try write(JSONEncoder().encode(value),to:url)
        } catch {
            if let newPhoto { try? FileManager.default.removeItem(at:newPhoto) }
            if prior == nil { try? FileManager.default.removeItem(at:location) }
            throw error
        }
        if let priorPhoto, priorPhoto != value.photoID {
            try? FileManager.default.removeItem(at:photo(priorPhoto,in:location))
        }
        return value
    }
    func remove(_ id: UUID) throws {
        let location = folder(id)
        if FileManager.default.fileExists(atPath:location.path) { try FileManager.default.removeItem(at:location) }
    }
}
