import SwiftUI
import WidgetKit

@MainActor
final class CompanionModel: ObservableObject {
    @Published var selected = Days.today()
    @Published var cache = DeskCache()
    @Published var credential: Credential?
    @Published var message = ""
    @Published var busy = false
    @Published var connectionSheet = false
    @Published var pairingText = ""
    @Published var handoffs: [DeskHandoff] = []
    @Published var handoffsBusy = false
    @Published var sendingText = false
    @Published var handoffMessage = ""
    @Published private(set) var draft: HandoffDraft?
    @Published var changingAddress = false
    @Published var addressText = "" {
        didSet { if oldValue != addressText { addressProbe = nil; addressMessage = "" } }
    }
    @Published private(set) var addressProbe: UUID?
    @Published var addressMessage = ""
    private var retryWhenIdle = false
    private var refreshAgain = false
    private var initialized = false

    var agenda: Agenda? { cache.agenda(for:selected) }
    var onlineHost: String? { credential?.endpoint.host }
    var parsedLink: PairLink? { try? PairLink(pairingText) }
    var parsedAddress: ReconnectLink? { try? ReconnectLink(addressText) }
    var outgoing: String {
        get { draft?.text ?? "" }
        set {
            guard let account = credential, newValue != outgoing else { return }
            guard newValue.utf16.count <= 4000 else { handoffMessage = "메모는 4,000자까지 입력할 수 있습니다."; return }
            do {
                try saveDraft(HandoffDraft(session:account.session, text:newValue))
                handoffMessage = ""
            } catch { handoffMessage = error.localizedDescription }
        }
    }
    private func saveDraft(_ new: HandoffDraft) throws {
        try CacheDisk.shared().saveDraft(new)
        draft = new
    }
    func start() {
        if !initialized {
            do {
                let disk = try CacheDisk.shared()
                let state = try disk.read()
                if let saved = try Vault.read(), state.session == saved.session {
                    credential = saved
                    cache = state
                    draft = try disk.readDraft(session:saved.session)
                } else {
                    if state.session != nil { try disk.replace(session:nil) }
                    try Vault.remove()
                }
                initialized = true
            } catch { message = error.localizedDescription }
        }
        Task { await refresh() }
    }
    func open(_ url: URL) {
        guard let parts = URLComponents(url:url,resolvingAgainstBaseURL:false), parts.scheme?.lowercased() == "ctrldesk" else { return }
        if !initialized { start() }
        switch parts.host {
        case "pair" where (try? PairLink(url.absoluteString)) != nil:
            if credential == nil { pairingText = url.absoluteString }
            else { message = "이미 등록된 기기입니다. Windows에서 PC 주소 변경 링크를 만드세요." }
            connectionSheet = true
        case "reconnect":
            guard credential != nil else { message = DeskError.unpaired.localizedDescription; connectionSheet = true; return }
            beginAddressChange(url.absoluteString)
        case "day":
            guard let day = parts.queryItems?.first(where: { $0.name == "date" })?.value, Days.date(day) != nil else { return }
            cancelAddressChange()
            connectionSheet = false
            select(day)
        case "connect": connectionSheet = true
        default: break
        }
    }
    func select(_ day: String) {
        guard Days.date(day) != nil else { return }
        let different = Days.month(day) != Days.month(selected)
        selected = day
        if different { Task { await refresh() } }
    }
    func pair(name: String) async {
        guard !busy, credential == nil, let link = parsedLink else { return }
        busy = true
        do {
            let new = try await DeviceAPI.pair(link,name:name)
            let disk = try CacheDisk.shared()
            try Vault.write(new)
            do { try disk.replace(session:new.session) } catch { try? Vault.remove(); throw error }
            cache = try disk.read()
            credential = new
            pairingText = ""
            message = ""
            WidgetCenter.shared.reloadAllTimelines()
        } catch { message = error.localizedDescription }
        busy = false
        if credential != nil { await refresh(); await fetchHandoffs() }
    }
    func beginAddressChange(_ text: String = "") {
        addressProbe = nil
        changingAddress = true
        addressText = text
        addressMessage = ""
        connectionSheet = true
    }
    func cancelAddressChange() {
        addressProbe = nil
        changingAddress = false
        addressText = ""
        addressMessage = ""
    }
    func changeAddress() async {
        guard changingAddress, addressProbe == nil, let account = credential, let link = parsedAddress else { return }
        let attempt = UUID()
        addressProbe = attempt
        addressMessage = ""
        do {
            let verified = try await DeviceAPI.verifiedAddress(link,current:account)
            guard addressProbe == attempt, changingAddress, credential == account else { return }
            try CacheDisk.shared().move(account,to:verified)
            credential = verified
            cancelAddressChange()
            message = "PC 주소를 변경했습니다."
            WidgetCenter.shared.reloadAllTimelines()
            if draft?.canRetryAfterMove(at:Date()) == true {
                if sendingText { retryWhenIdle = true } else { Task { await sendText(automatic:true) } }
            }
            Task { await refresh() }
            Task { await fetchHandoffs() }
        } catch {
            guard addressProbe == attempt, credential == account else { return }
            addressProbe = nil
            if case DeskError.revoked = error {
                addressMessage = "새 주소에서 기존 등록을 확인할 수 없습니다. 기존 주소와 저장한 자료를 유지합니다."
            } else { addressMessage = error.localizedDescription }
        }
    }
    func disconnect() {
        guard let current = credential else { return }
        do {
            let disk = try CacheDisk.shared()
            if try disk.retire(current) { clearSession() }
            else if try Vault.read() == nil { clearSession() }
        } catch { message = error.localizedDescription }
    }
    private func clearSession() {
        credential = nil
        cache = DeskCache()
        handoffs = []
        draft = nil
        handoffMessage = ""
        pairingText = ""
        cancelAddressChange()
        retryWhenIdle = false
        refreshAgain = false
        message = ""
        WidgetCenter.shared.reloadAllTimelines()
    }
    private func handle(_ error: Error, account: Credential, handoff: Bool = false) {
        guard credential == account else { return }
        if case DeskError.staleEndpoint = error {
            if let current = try? Vault.read(), current.session == account.session {
                credential = current
            } else if (try? CacheDisk.shared().read().session) != account.session {
                clearSession()
                message = DeskError.revoked.localizedDescription
            }
            return
        }
        // Only the exact, previously verified endpoint can retire the current registration.
        if case DeskError.revoked = error { disconnect(); message = error.localizedDescription; return }
        if handoff { handoffMessage = error.localizedDescription } else { message = error.localizedDescription }
    }

    func add(title: String, start: String, kind: String) -> Bool {
        let trimmed = title.trimmingCharacters(in:.whitespacesAndNewlines)
        guard Days.validTitle(trimmed), ["event","task"].contains(kind), start.isEmpty || Days.validTime(start) else { return false }
        return enqueue(Pending(entry:EntryDraft(day:selected,title:trimmed,start:kind == "task" ? "" : start,kind:kind)))
    }
    func toggle(_ task: DeskTask) {
        _ = enqueue(Pending(task:TaskChange(id:task.id,title:task.title,stamp:task.stamp,done:!task.done)))
    }
    private func enqueue(_ operation: Pending) -> Bool {
        guard let session = credential?.session else { message = DeskError.unpaired.localizedDescription; return false }
        do {
            cache = try CacheDisk.shared().modify(session:session) { try $0.append(operation) }
            Task { await refresh() }
            return true
        } catch { message = error.localizedDescription; return false }
    }
    func discardConflict(_ operation: Pending) {
        guard let session = credential?.session, operation.conflict else { return }
        do { cache = try CacheDisk.shared().modify(session:session) { $0.pending.removeAll { $0.id == operation.id && $0.conflict } } }
        catch { message = error.localizedDescription }
    }
    func refresh() async {
        guard credential != nil else { return }
        if busy { refreshAgain = true; return }
        busy = true
        repeat {
            refreshAgain = false
            guard let account = credential else { break }
            let day = selected
            let api = DeviceAPI(account)
            do {
                let disk = try CacheDisk.shared()
                let current = try disk.read()
                guard current.session == account.session, try Vault.read() == account else { throw DeskError.staleEndpoint }
                var acknowledged = Set<UUID>()
                for op in current.pending where !op.conflict {
                    guard credential == account else { throw DeskError.staleEndpoint }
                    do { try await api.apply(op); acknowledged.insert(op.id) }
                    catch DeskError.conflict {
                        if let task = op.task, let winner = try await api.agenda(for:day).tasks.first(where: {$0.id == task.id}), winner.done == task.done {
                            acknowledged.insert(op.id)
                        } else {
                            try disk.modifyCurrent(account) { state in
                                if let i = state.pending.firstIndex(where: {$0.id == op.id}) { state.pending[i].conflict = true }
                            }
                        }
                    }
                }
                guard credential == account else { throw DeskError.staleEndpoint }
                let started = Date()
                let result = try await api.agenda(for:day)
                let newState = try disk.modifyCurrent(account) {
                    $0.save(Page(started:started,agenda:result),month:Days.month(day),acknowledged:acknowledged)
                }
                let today = Days.today()
                let widgetChanged = cache.agenda(for:today) != newState.agenda(for:today)
                cache = newState
                message = ""
                if widgetChanged { WidgetCenter.shared.reloadAllTimelines() }
            } catch {
                if credential == account, let saved = try? CacheDisk.shared().read(), saved.session == account.session { cache = saved }
                handle(error,account:account)
            }
        } while refreshAgain
        busy = false
    }
    func fetchHandoffs() async {
        guard let account = credential, !handoffsBusy else { return }
        handoffsBusy = true
        defer { handoffsBusy = false }
        do {
            let items = try await DeviceAPI(account).handoffs()
            guard credential == account else { return }
            handoffs = items
        } catch { handle(error,account:account,handoff:true) }
    }
    // Meeting excerpts have their own persisted delivery ID. The connection sheet's draft stays independent.
    func sendSelectedText(_ text: String, id: UUID, session: UUID, pc: String) async throws {
        guard let account = credential, account.session == session, account.endpoint.pin == pc else { throw DeskError.staleEndpoint }
        try await DeviceAPI(account).send(text: text, id: id.uuidString.lowercased())
        guard credential?.session == session else { throw DeskError.staleEndpoint }
    }

    func sendText(automatic: Bool = false) async {
        guard let account = credential, var pending = draft, pending.session == account.session,
              DeskHandoff.validText(pending.text), !sendingText else { return }
        let now = Date()
        if automatic && !pending.canRetryAfterMove(at:now) { return }
        if let first = pending.firstAttempt, now.timeIntervalSince(first) >= 23 * 3600 || now < first {
            handoffMessage = DeskError.retryExpired.localizedDescription; return
        }
        sendingText = true
        defer {
            sendingText = false
            if retryWhenIdle { retryWhenIdle = false; Task { await sendText(automatic:true) } }
        }
        do {
            if pending.firstAttempt == nil { pending.firstAttempt = now }
            if automatic { pending.retriedAfterMove = true }
            try saveDraft(pending)
            try await DeviceAPI(account).send(text:pending.text,id:pending.id)
            guard credential?.session == account.session, draft?.id == pending.id else { return }
            try saveDraft(HandoffDraft(session:account.session))
            handoffMessage = "PC로 보냈습니다."
        } catch { handle(error,account:account,handoff:true) }
    }
    func dismiss(_ item: DeskHandoff) async {
        guard let account = credential, !handoffsBusy else { return }
        handoffsBusy = true
        defer { handoffsBusy = false }
        do {
            try await DeviceAPI(account).dismiss(item)
            guard credential == account else { return }
            handoffs.removeAll { $0.id == item.id }
            handoffMessage = ""
        } catch { handle(error,account:account,handoff:true) }
    }
}
