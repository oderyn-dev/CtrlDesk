import Foundation
import Security
import CryptoKit

private final class PinnedSession: NSObject, URLSessionDelegate, URLSessionTaskDelegate, @unchecked Sendable {
    let endpoint: Endpoint
    private let rejectionLock = NSLock()
    private var rejected = false
    var rejectedCertificate: Bool { rejectionLock.withLock { rejected } }
    private func rejectCertificate() { rejectionLock.withLock { rejected = true } }
    init(_ endpoint: Endpoint) { self.endpoint = endpoint }
    func urlSession(_ session: URLSession, didReceive challenge: URLAuthenticationChallenge,
                    completionHandler: @escaping (URLSession.AuthChallengeDisposition, URLCredential?) -> Void) {
        let space = challenge.protectionSpace
        let trim = CharacterSet(charactersIn: "[]")
        guard space.authenticationMethod == NSURLAuthenticationMethodServerTrust,
              space.host.trimmingCharacters(in: trim).lowercased() == endpoint.host.trimmingCharacters(in: trim).lowercased(),
              space.port == endpoint.port, let trust = space.serverTrust,
              let chain = SecTrustCopyCertificateChain(trust) as? [SecCertificate], let leaf = chain.first,
              Self.fingerprint(SecCertificateCopyData(leaf) as Data) == endpoint.pin else {
            rejectCertificate()
            completionHandler(.cancelAuthenticationChallenge,nil); return
        }
        // The QR code identifies the exact local certificate even when DHCP changes its IP address.
        guard SecTrustSetPolicies(trust, SecPolicyCreateBasicX509()) == errSecSuccess,
              SecTrustSetAnchorCertificates(trust, [leaf] as CFArray) == errSecSuccess,
              SecTrustSetAnchorCertificatesOnly(trust, true) == errSecSuccess,
              SecTrustEvaluateWithError(trust, nil) else {
            rejectCertificate()
            completionHandler(.cancelAuthenticationChallenge,nil); return
        }
        completionHandler(.useCredential, URLCredential(trust: trust))
    }
    static func fingerprint(_ der: Data) -> String {
        SHA256.hash(data: der).map { String(format:"%02x",$0) }.joined()
    }
    func urlSession(_ session: URLSession, task: URLSessionTask,
                    willPerformHTTPRedirection response: HTTPURLResponse,
                    newRequest request: URLRequest, completionHandler: @escaping (URLRequest?) -> Void) {
        completionHandler(nil)
    }
}

struct DeviceAPI {
    let endpoint: Endpoint
    let token: String?
    func request(_ method: String, _ path: String, body: Data? = nil,
                         query: [URLQueryItem] = [], expectedStatus: Int? = nil) async throws -> Data {
        var request = URLRequest(url: try endpoint.url(path:path,query:query),timeoutInterval:12)
        request.httpMethod = method
        request.setValue("application/json", forHTTPHeaderField:"Accept")
        if let token { request.setValue("Bearer " + token, forHTTPHeaderField:"Authorization") }
        if let body { request.httpBody = body; request.setValue("application/json",forHTTPHeaderField:"Content-Type") }
        let config = URLSessionConfiguration.ephemeral
        config.urlCache = nil
        config.urlCredentialStorage = nil
        config.httpCookieStorage = nil
        config.httpShouldSetCookies = false
        config.tlsMinimumSupportedProtocolVersion = .TLSv12
        config.timeoutIntervalForResource = 20
        let delegate = PinnedSession(endpoint)
        let session = URLSession(configuration:config,delegate:delegate,delegateQueue:nil)
        defer { session.invalidateAndCancel() }
        let data: Data, response: URLResponse
        do { (data,response) = try await session.data(for:request) }
        catch let error as URLError {
            if delegate.rejectedCertificate { throw DeskError.certificate }
            switch error.code {
            case .serverCertificateUntrusted,.serverCertificateNotYetValid,.serverCertificateHasBadDate,
                 .serverCertificateHasUnknownRoot,.userCancelledAuthentication,.secureConnectionFailed: throw DeskError.certificate
            default: throw DeskError.unavailable
            }
        }
        guard let http = response as? HTTPURLResponse else { throw DeskError.unavailable }
        switch http.statusCode {
        case 200..<300:
            guard expectedStatus.map({ $0 == http.statusCode }) ?? true, data.count < 8_388_608 else { throw DeskError.format }
            return data
        case 400: throw DeskError.invalidInput
        case 401,403,410: throw token == nil ? DeskError.expired : DeskError.revoked
        case 404 where method == "PUT" && path.hasPrefix("/v1/tasks/"): throw DeskError.conflict
        case 409: throw DeskError.conflict
        case 429: throw DeskError.inboxFull
        default: throw DeskError.unavailable
        }
    }
    static func pair(_ link: PairLink, name: String) async throws -> Credential {
        struct Reply: Decodable { let token: String }
        let api = DeviceAPI(endpoint:link.endpoint,token:nil)
        let body = try JSONEncoder().encode(["code":link.code,"name":String(name.prefix(60))])
        let data = try await api.request("POST","/v1/pair",body:body)
        let reply = try JSONDecoder().decode(Reply.self,from:data)
        guard !reply.token.isEmpty, reply.token.utf8.count <= 2048,
              !reply.token.unicodeScalars.contains(where: { CharacterSet.controlCharacters.contains($0) }) else { throw DeskError.format }
        return Credential(session:UUID(),endpoint:link.endpoint,token:reply.token)
    }
    init(_ credential: Credential) { endpoint = credential.endpoint; token = credential.token }
    private init(endpoint: Endpoint, token: String?) { self.endpoint = endpoint; self.token = token }

    func agenda(for day: String) async throws -> Agenda {
        let days = Days.grid(day)
        let q = [URLQueryItem(name:"from",value:days.first!),URLQueryItem(name:"to",value:days.last!)]
        let data = try await request("GET","/v1/agenda",query:q)
        let value = try JSONDecoder().decode(Agenda.self,from:data)
        try value.validate(from:days.first!,to:days.last!)
        return value
    }

    func apply(_ operation: Pending) async throws {
        struct Applied: Decodable { let ok: Bool }
        struct ToggleBody: Encodable { let done: Bool; let stamp: String }
        let bytes: Data
        if let entry = operation.entry {
            bytes = try await request("POST","/v1/entries",body:JSONEncoder().encode(entry))
        } else if let task = operation.task {
            guard !task.id.isEmpty, task.id != ".", task.id != "..", !task.id.contains("/"),
                  !task.id.contains("?"), !task.id.contains("#") else { throw DeskError.format }
            bytes = try await request("PUT","/v1/tasks/" + task.id,body:JSONEncoder().encode(ToggleBody(done:task.done,stamp:task.stamp)))
        } else { throw DeskError.format }
        guard try JSONDecoder().decode(Applied.self,from:bytes).ok else { throw DeskError.format }
    }
}
