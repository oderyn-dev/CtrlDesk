import Foundation
import Darwin
import Security

enum Vault {
    private static var lookup: [String:Any] {
        #if CTRLDESK_PORTABLE && os(macOS)
        // A Developer ID is optional for the local Mac preview. The login keychain holds its own item.
        return [kSecClass as String:kSecClassGenericPassword,
                kSecAttrService as String:"CtrlDesk.MacPreview.PairedPC.v1",
                kSecAttrAccount as String:"pairedPC"]
        #else
        var query: [String:Any] = [kSecClass as String:kSecClassGenericPassword,
                                   kSecAttrService as String:"CtrlDesk.PairedPC.v1",
                                   kSecAttrAccount as String:"pairedPC",
                                   kSecUseDataProtectionKeychain as String:true]
        if let group = Bundle.main.object(forInfoDictionaryKey:"CtrlDeskKeychainGroup") as? String, !group.isEmpty {
            query[kSecAttrAccessGroup as String] = group
        }
        return query
        #endif
    }
    static func read() throws -> Credential? {
        var query = lookup
        query[kSecReturnData as String] = true
        query[kSecMatchLimit as String] = kSecMatchLimitOne
        var result: CFTypeRef?
        let status = SecItemCopyMatching(query as CFDictionary,&result)
        if status == errSecItemNotFound { return nil }
        guard status == errSecSuccess, let data = result as? Data else { throw DeskError.storage }
        return try JSONDecoder().decode(Credential.self,from:data)
    }
    static func write(_ credential: Credential) throws {
        let value = try JSONEncoder().encode(credential)
        let update: [String:Any] = [kSecValueData as String:value]
        let status = SecItemUpdate(lookup as CFDictionary,update as CFDictionary)
        if status == errSecSuccess { return }
        guard status == errSecItemNotFound else { throw DeskError.storage }
        var item = lookup
        #if !CTRLDESK_PORTABLE
        item[kSecAttrAccessible as String] = kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly
        #endif
        item[kSecValueData as String] = value
        guard SecItemAdd(item as CFDictionary,nil) == errSecSuccess else { throw DeskError.storage }
    }
    static func remove() throws {
        let status = SecItemDelete(lookup as CFDictionary)
        guard status == errSecSuccess || status == errSecItemNotFound else { throw DeskError.storage }
    }
}

struct CacheDisk {
    let directory: URL
    static func shared() throws -> CacheDisk {
        #if CTRLDESK_PORTABLE && os(macOS)
        let base = try FileManager.default.url(for:.applicationSupportDirectory,in:.userDomainMask,
                                               appropriateFor:nil,create:true)
        return CacheDisk(directory:base.appendingPathComponent("CtrlDesk Mac Preview",isDirectory:true))
        #else
        guard let group = Bundle.main.object(forInfoDictionaryKey:"CtrlDeskAppGroup") as? String,
              let dir = FileManager.default.containerURL(forSecurityApplicationGroupIdentifier:group) else { throw DeskError.storage }
        return CacheDisk(directory:dir.appendingPathComponent("Library/Application Support/CtrlDesk",isDirectory:true))
        #endif
    }

    // The app and widget may run in separate processes. Acquire a new descriptor for each transaction.
    private func withLock<T>(exclusive: Bool, _ work: (URL) throws -> T) throws -> T {
        var dir = directory
        try FileManager.default.createDirectory(at:dir,withIntermediateDirectories:true,
                                                attributes:[.posixPermissions:0o700])
        var metadata = URLResourceValues()
        metadata.isExcludedFromBackup = true
        try dir.setResourceValues(metadata)
        let lock = dir.appendingPathComponent("calendar.lock").path
        let descriptor = open(lock,O_RDWR | O_CREAT | O_CLOEXEC,0o600)
        guard descriptor >= 0 else { throw DeskError.storage }
        defer { close(descriptor) }
        while flock(descriptor,exclusive ? LOCK_EX : LOCK_SH) != 0 {
            if errno != EINTR { throw DeskError.storage }
        }
        defer { flock(descriptor,LOCK_UN) }
        return try work(dir.appendingPathComponent("work-calendar.json"))
    }
    private func load(_ url: URL) throws -> DeskCache {
        if !FileManager.default.fileExists(atPath:url.path) { return DeskCache() }
        return try JSONDecoder().decode(DeskCache.self,from:Data(contentsOf:url))
    }
    private func store(_ state: DeskCache, to url: URL) throws {
        let bytes = try JSONEncoder().encode(state)
        #if os(iOS)
        try bytes.write(to:url,options:[.atomic,.completeFileProtectionUntilFirstUserAuthentication])
        #else
        try bytes.write(to:url,options:.atomic)
        #endif
        try FileManager.default.setAttributes([.posixPermissions:0o600],ofItemAtPath:url.path)
    }
    func read() throws -> DeskCache { try withLock(exclusive:false) { try load($0) } }
    @discardableResult
    func modify(session: UUID, _ change: (inout DeskCache) throws -> Void) throws -> DeskCache {
        try withLock(exclusive:true) { url in
            var state = try load(url)
            guard state.session == session else { throw DeskError.unpaired }
            try change(&state)
            try store(state,to:url)
            return state
        }
    }
    func replace(session: UUID?) throws {
        try withLock(exclusive:true) { url in
            if let session { try store(DeskCache(session:session),to:url) }
            else if FileManager.default.fileExists(atPath:url.path) { try FileManager.default.removeItem(at:url) }
        }
    }
    func clearIfCurrent(_ session: UUID) throws {
        try withLock(exclusive:true) { url in
            if try load(url).session == session { try FileManager.default.removeItem(at:url) }
        }
    }
}
