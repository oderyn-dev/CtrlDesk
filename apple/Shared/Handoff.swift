import Foundation

struct DeskHandoff: Codable, Identifiable, Equatable {
    let id, text, createdUtc: String
    static func validText(_ text: String) -> Bool {
        let forbidden = CharacterSet.controlCharacters.subtracting(CharacterSet(charactersIn:"\r\n\t"))
        return !text.trimmingCharacters(in:.whitespacesAndNewlines).isEmpty && text.utf16.count <= 4000 &&
            !text.unicodeScalars.contains(where:forbidden.contains)
    }
}
extension DeviceAPI {
    func handoffs() async throws -> [DeskHandoff] {
        struct Inbox: Decodable { let items: [DeskHandoff] }
        let bytes = try await request("GET", "/v1/handoffs")
        let items = try JSONDecoder().decode(Inbox.self, from: bytes).items
        guard items.allSatisfy({ UUID(uuidString: $0.id) != nil && !$0.text.isEmpty && $0.text.count <= 4000 }) else {
            throw DeskError.format
        }
        return items.sorted { $0.createdUtc > $1.createdUtc }
    }
    func send(text: String, id: String) async throws {
        guard DeskHandoff.validText(text), UUID(uuidString: id) != nil else { throw DeskError.invalidInput }
        let bytes = try await request("POST", "/v1/handoffs", body: JSONEncoder().encode(["id":id, "text":text]))
        try checkHandoffResponse(bytes)
    }
    func dismiss(_ item: DeskHandoff) async throws {
        guard UUID(uuidString: item.id) != nil else { throw DeskError.format }
        let bytes = try await request("DELETE", "/v1/handoffs/" + item.id)
        try checkHandoffResponse(bytes)
    }
    private func checkHandoffResponse(_ bytes: Data) throws {
        struct Reply: Decodable { let ok: Bool }
        guard try JSONDecoder().decode(Reply.self, from: bytes).ok else { throw DeskError.format }
    }
}
