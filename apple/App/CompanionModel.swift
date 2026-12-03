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
    @Published var handoffMessage = ""
    @Published var outgoing = "" {
        didSet { if outgoing != oldValue { sendID = UUID().uuidString.lowercased() } }
    }
    private var sendID = UUID().uuidString.lowercased()
    private var refreshAgain = false
    private var initialized = false

    var agenda: Agenda? { cache.agenda(for:selected) }
    var onlineHost: String? { credential?.endpoint.host }
    var parsedLink: PairLink? { try? PairLink(pairingText) }
    func start() {
        if !initialized {
            initialized = true
            do {
                let disk = try CacheDisk.shared()
                let state = try disk.read()
                if let saved = try Vault.read(), state.session == saved.session {
                    credential = saved
                    cache = state
                } else {
                    if state.session != nil { try disk.replace(session:nil) }
                    try Vault.remove()
                }
            } catch { message = error.localizedDescription }
        }
        Task { await refresh() }
    }
    func open(_ url: URL) {
        guard let parts = URLComponents(url:url,resolvingAgainstBaseURL:false), parts.scheme?.lowercased() == "ctrldesk" else { return }
        if parts.host == "pair", (try? PairLink(url.absoluteString)) != nil {
            pairingText = url.absoluteString
            connectionSheet = true
        } else if parts.host == "day", let day = parts.queryItems?.first(where: {$0.name == "date"})?.value, Days.date(day) != nil {
            select(day)
        } else if parts.host == "connect" { connectionSheet = true }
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
    func disconnect() {
        guard let current = credential else { return }
        do {
            let disk = try CacheDisk.shared()
            try disk.clearIfCurrent(current.session)
            clearSession()
            try Vault.remove()
        } catch { message = error.localizedDescription }
    }
    private func clearSession() {
        credential = nil
        cache = DeskCache()
        incomingCleared()
        refreshAgain = false
        message = ""
        WidgetCenter.shared.reloadAllTimelines()
    }
    private func incomingCleared() {
        handoffs = []
        outgoing = ""
        handoffMessage = ""
        pairingText = ""
    }
    private func handle(_ error: Error, session: UUID, handoff: Bool = false) {
        guard credential?.session == session else { return }
        if case DeskError.revoked = error { disconnect() }
        if handoff { handoffMessage = error.localizedDescription } else { message = error.localizedDescription }
    }
    func add(title: String, start: String, kind: String) -> Bool {
        let trimmed = title.trimmingCharacters(in:.whitespacesAndNewlines)
        guard Days.validTitle(trimmed), ["event","task"].contains(kind),
              start.isEmpty || Days.validTime(start) else { return false }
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
        guard let account = credential else { return }
        if busy { refreshAgain = true; return }
        busy = true
        repeat {
            refreshAgain = false
            let day = selected
            let api = DeviceAPI(account)
            do {
                let disk = try CacheDisk.shared()
                let current = try disk.read()
                guard current.session == account.session else { throw DeskError.revoked }
                var acknowledged = Set<UUID>()
                for op in current.pending where !op.conflict {
                    do { try await api.apply(op); acknowledged.insert(op.id) }
                    catch DeskError.conflict {
                        // A successful write followed by a lost GET may be retried with its original stamp.
                        if let task = op.task, let winner = try await api.agenda(for:day).tasks.first(where: {$0.id == task.id}), winner.done == task.done {
                            acknowledged.insert(op.id)
                        } else {
                            _ = try disk.modify(session:account.session) { state in
                                if let i = state.pending.firstIndex(where: {$0.id == op.id}) { state.pending[i].conflict = true }
                            }
                        }
                    }
                }
                let started = Date()
                let result = try await api.agenda(for:day)
                let newState = try disk.modify(session:account.session) {
                    $0.save(Page(started:started,agenda:result),month:Days.month(day),acknowledged:acknowledged)
                }
                guard credential?.session == account.session else { break }
                let today = Days.today()
                let widgetChanged = cache.agenda(for:today) != newState.agenda(for:today)
                cache = newState
                message = ""
                if widgetChanged { WidgetCenter.shared.reloadAllTimelines() }
            } catch {
                if credential?.session == account.session, let disk = try? CacheDisk.shared(), let saved = try? disk.read(), saved.session == account.session {
                    cache = saved
                }
                handle(error,session:account.session)
            }
        } while refreshAgain && credential?.session == account.session
        busy = false
    }
    func fetchHandoffs() async {
        guard let account = credential, !handoffsBusy else { return }
        handoffsBusy = true
        defer { handoffsBusy = false }
        do {
            let items = try await DeviceAPI(account).handoffs()
            guard credential?.session == account.session else { return }
            handoffs = items
            handoffMessage = ""
        } catch { handle(error,session:account.session,handoff:true) }
    }
    func sendText() async {
        guard let account = credential, !handoffsBusy else { return }
        handoffsBusy = true
        let id = sendID
        defer { handoffsBusy = false }
        do {
            try await DeviceAPI(account).send(text:outgoing,id:id)
            guard credential?.session == account.session else { return }
            if id == sendID { outgoing = "" }
            handoffMessage = "PC로 보냈습니다."
        } catch { handle(error,session:account.session,handoff:true) }
    }
    func dismiss(_ item: DeskHandoff) async {
        guard let account = credential, !handoffsBusy else { return }
        handoffsBusy = true
        defer { handoffsBusy = false }
        do {
            try await DeviceAPI(account).dismiss(item)
            guard credential?.session == account.session else { return }
            handoffs.removeAll { $0.id == item.id }
            handoffMessage = ""
        } catch { handle(error,session:account.session,handoff:true) }
    }
}
