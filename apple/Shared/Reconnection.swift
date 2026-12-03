import Foundation

struct ReconnectLink: Equatable {
    let endpoint: Endpoint

    init(_ input: String) throws {
        let raw = input.trimmingCharacters(in: .whitespacesAndNewlines)
        guard raw.utf8.count <= 512, let link = URLComponents(string: raw),
              link.scheme?.lowercased() == "ctrldesk", link.host == "reconnect", link.path.isEmpty,
              link.user == nil, link.password == nil, link.fragment == nil, link.port == nil,
              let fields = link.queryItems, fields.count == 3,
              Set(fields.map(\.name)) == ["host", "port", "pin"],
              let host = fields.first(where: { $0.name == "host" })?.value,
              Self.isPrivateAddress(host),
              let rawPort = fields.first(where: { $0.name == "port" })?.value,
              let port = Int(rawPort), (1...65535).contains(port), String(port) == rawPort,
              let pin = fields.first(where: { $0.name == "pin" })?.value?.lowercased(),
              pin.utf8.count == 64, pin.utf8.allSatisfy({ (48...57).contains($0) || (97...102).contains($0) })
        else { throw DeskError.addressLink }
        endpoint = Endpoint(host: host, port: port, pin: pin)
    }

    private static func isPrivateAddress(_ value: String) -> Bool {
        let parts = value.split(separator: ".", omittingEmptySubsequences: false)
        let bytes = parts.compactMap { part -> UInt8? in
            guard let byte = UInt8(part), String(byte) == String(part) else { return nil }
            return byte
        }
        guard parts.count == 4, bytes.count == 4 else { return false }
        return bytes[0] == 10 || (bytes[0] == 172 && (16...31).contains(bytes[1])) ||
               (bytes[0] == 192 && bytes[1] == 168)
    }

    func candidate(for current: Credential) throws -> Credential {
        guard endpoint.pin == current.endpoint.pin else { throw DeskError.otherPC }
        return Credential(session: current.session, endpoint: endpoint, token: current.token)
    }
}

extension DeviceAPI {
    static func verifiedAddress(_ link: ReconnectLink, current: Credential) async throws -> Credential {
        struct Proof: Decodable { let version: Int }
        let candidate = try link.candidate(for: current)
        let bytes = try await DeviceAPI(candidate).request("GET", "/v1/device", expectedStatus: 200)
        guard try JSONDecoder().decode(Proof.self, from: bytes).version == 1 else { throw DeskError.format }
        return candidate
    }
}

// One local composition per registration. The ID also covers delivery with an ambiguous response.
struct HandoffDraft: Codable, Equatable {
    let session: UUID
    var id = UUID().uuidString.lowercased()
    var text = ""
    var firstAttempt: Date?
    var retriedAfterMove = false

    func canRetryAfterMove(at now: Date) -> Bool {
        guard let firstAttempt else { return false }
        let age = now.timeIntervalSince(firstAttempt)
        return !retriedAfterMove && age >= 0 && age < 23 * 3600
    }
}
