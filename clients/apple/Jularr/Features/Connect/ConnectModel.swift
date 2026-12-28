import Foundation
import Observation

enum ConnectRoute: Hashable { case address, pairing }

enum ConnectProblem: Equatable {
    case invalidAddress, insecureRemote, noServer, insecure, busy, tooOld, pairingOff, notSaved, serverError

    init(_ error: APIError) {
        self = switch error {
        case .unreachable, .invalidResponse, .notFound: .noServer
        case .insecure, .noTLS: .insecure
        case .busy: .busy
        default: .serverError
        }
    }

    /// What a refused start of a pairing means.
    static func pairingStart(_ error: APIError) -> ConnectProblem {
        switch error {
        case .notFound: .tooOld
        case .forbidden: .pairingOff
        default: ConnectProblem(error)
        }
    }
}

enum PairingState: Equatable {
    case starting
    case waiting(Pairing)
    case expired(Pairing)
    case refused(Pairing)
    case failed(ConnectProblem)

    var pairing: Pairing? {
        switch self {
        case .waiting(let pairing), .expired(let pairing), .refused(let pairing): pairing
        case .starting, .failed: nil
        }
    }
}

/// Server address, pairing and the accounts of this device.
@MainActor @Observable
final class ConnectModel {
    enum Address: Equatable { case editing, connecting, failed(ConnectProblem) }

    /// What the search in the home network has to show.
    enum Nearby: Equatable { case searching, found([FoundServer]), nothing, denied }

    private static let textsKey = "server-texts"

    let store: AccountStore
    let deviceName: String
    private let gateway: any ServerGateway
    private let search: any ServerSearch
    private let defaults: UserDefaults?

    var texts = ConnectTexts() {
        didSet { Texts.use(texts.server) }
    }
    var input = ""
    var address = Address.editing
    var pairing = PairingState.starting
    private(set) var nearby = Nearby.searching
    var server: ServerOrigin?
    var openID: UUID?
    var askSignOut: Account?
    var signedOutNotice: Account?
    var isForeground = true
    var path: [ConnectRoute] = [] {
        didSet {
            if !path.contains(.pairing) { pairingTask?.cancel() }
            if path.isEmpty, address == .connecting {
                connectTask?.cancel()
                address = .editing
            }
        }
    }

    private(set) var connectTask: Task<Void, Never>?
    private var pairingTask: Task<Void, Never>?
    private(set) var searchTask: Task<Void, Never>?
    private var showsAddressPage = false
    private var isActive = true

    init(store: AccountStore, gateway: any ServerGateway, search: any ServerSearch, defaults: UserDefaults?,
         deviceName: String) {
        self.store = store
        self.gateway = gateway
        self.search = search
        self.defaults = defaults
        self.deviceName = deviceName
        texts.server = defaults?.dictionary(forKey: Self.textsKey) as? [String: String] ?? [:]
        // Observers do not run here.
        Texts.use(texts.server)
        // With one account there is nothing to choose.
        if store.accounts.count == 1, let only = store.accounts.first, !only.isSignedOut { openID = only.id }
    }

    var openAccount: Account? { store.accounts.first { $0.id == openID && !$0.isSignedOut } }

    func resume() {
        if let openAccount { refresh(openAccount) }
    }

    func addAccount() {
        input = ""
        address = .editing
        path.append(.address)
    }

    func addressPageAppeared() {
        showsAddressPage = true
        searchAgain()
    }

    func addressPageLeft() {
        showsAddressPage = false
        searchTask?.cancel()
    }

    /// Coming back searches once more while nothing is found: the person may have answered the system's question
    /// about the home network, or changed it in the Settings.
    func sceneChanged(active: Bool) {
        let returned = active && !isActive
        isActive = active
        if case .found = nearby { return }
        if returned && showsAddressPage { searchAgain() }
    }

    func searchAgain() {
        searchTask?.cancel()
        nearby = .searching
        let search = search
        searchTask = Task {
            // The lookups of the public addresses run beside the search and are cancelled with it.
            await withDiscardingTaskGroup { lookups in
                var isDenied = false
                for await event in search.events() {
                    if Task.isCancelled { return }
                    switch event {
                    case .found(let server):
                        var servers: [FoundServer] = if case .found(let known) = nearby { known } else { [] }
                        if servers.contains(where: { $0.origin == server.origin }) { break }
                        servers.append(server)
                        nearby = .found(servers)
                        lookups.addTask { await self.lookUpPublicAddress(of: server.origin) }
                    case .denied:
                        isDenied = true
                        // While not active the system's question may still be open; the return decides.
                        if isActive { nearby = .denied }
                    case .allowed:
                        isDenied = false
                        nearby = .searching
                    }
                }
                if !Task.isCancelled && nearby == .searching && !isDenied { nearby = .nothing }
            }
        }
    }

    private func lookUpPublicAddress(of home: ServerOrigin) async {
        let gateway = gateway
        let address = await PublicAddress.of(home) { try await gateway.publicURL($0) }
        guard let address, !Task.isCancelled, case .found(var servers) = nearby,
              let index = servers.firstIndex(where: { $0.origin == home }) else { return }
        servers[index].publicAddress = address
        nearby = .found(servers)
    }

    func connect() {
        guard address != .connecting else { return }
        do {
            connect(try ServerAddress.candidates(input))
        } catch {
            address = .failed(error as? AddressError == .insecureRemote ? .insecureRemote : .invalidAddress)
        }
    }

    func connect(to found: FoundServer) {
        guard address != .connecting else { return }
        connect([found.origin], confirmed: found.publicAddress)
    }

    /// `confirmed` is a public address the list already looked up: it goes first and is not asked for again.
    private func connect(_ candidates: [ServerOrigin], confirmed: ServerOrigin? = nil) {
        address = .connecting
        let gateway = gateway
        connectTask = Task {
            if let confirmed {
                let answers = (try? await gateway.checkServer(confirmed)) != nil
                if Task.isCancelled { return }
                if answers {
                    address = .editing
                    pair(with: confirmed)
                    return
                }
            }
            var problem = ConnectProblem.noServer
            for origin in candidates {
                do {
                    try await gateway.checkServer(origin)
                    if Task.isCancelled { return }
                    // A confirmed address that did not answer is not looked up again.
                    let outside = confirmed == nil ? await PublicAddress.of(origin) { try await gateway.publicURL($0) } : nil
                    if Task.isCancelled { return }
                    address = .editing
                    pair(with: outside ?? origin)
                    return
                } catch let error as APIError {
                    problem = ConnectProblem(error)
                    // Plain http (local addresses only) only when https cannot be spoken; a bad certificate ends it here.
                    if error != .unreachable && error != .noTLS { break }
                } catch {
                    return
                }
            }
            if !Task.isCancelled { address = .failed(problem) }
        }
    }

    func pair(with origin: ServerOrigin) {
        server = origin
        pairing = .starting
        if path.last != .pairing { path.append(.pairing) }
        newCode()
    }

    func newCode() {
        guard let server else { return }
        let previous = pairing.pairing?.id
        pairingTask?.cancel()
        pairing = .starting
        pairingTask = Task {
            do {
                let started = try await gateway.startPairing(server, deviceName: deviceName, replacing: previous)
                if Task.isCancelled { return }
                pairing = .waiting(started)
                var poller = PairingPoller(gateway: gateway)
                poller.mayAsk = { [weak self] in await self?.isForeground ?? false }
                let outcome = try await poller.wait(for: started, on: server)
                if Task.isCancelled { return }
                switch outcome {
                case .claimed(let token): await finish(server, token: token)
                case .expired: pairing = .expired(started)
                case .refused: pairing = .refused(started)
                case .failed(let error): pairing = .failed(ConnectProblem(error))
                }
            } catch let error as APIError {
                if !Task.isCancelled { pairing = .failed(.pairingStart(error)) }
            } catch {
                // Cancelled: the page was left.
            }
        }
    }

    private func finish(_ server: ServerOrigin, token: String) async {
        let session = SessionToken(token)
        let name = try? await gateway.profileName(server, token: session)
        let remoteID = try? await gateway.accountID(server, token: session)
        do {
            let account = try store.add(server: server, remoteID: remoteID, name: name, token: session.value)
            openID = account.id
            input = ""
            path = []
            refresh(account)
        } catch {
            pairing = .failed(.notSaved)
        }
    }

    func open(_ account: Account) {
        if account.isSignedOut {
            signedOutNotice = account
            return
        }
        store.activate(account.id)
        openID = account.id
        refresh(account)
    }

    func switchAccount() {
        openID = nil
    }

    /// The device forgets the account at once; the server is told as well as it can be reached.
    func signOut(_ account: Account) {
        let token = store.token(for: account.id)
        store.remove(account.id)
        if openID == account.id { openID = nil }
        guard let token else { return }
        Task { try? await gateway.signOut(account.server, token: token) }
    }

    /// The server no longer takes this token: the account is signed out and offered to pair again.
    func tokenRefused(_ account: Account, token: String) {
        store.markSignedOut(account.id, refused: token)
        if openID == account.id, openAccount == nil {
            openID = nil
            signedOutNotice = account
        }
    }

    /// Name and texts from the server, and the notice that a token no longer works.
    private func refresh(_ account: Account) {
        guard let token = store.token(for: account.id) else { return }
        Task {
            do {
                let name = try await gateway.profileName(account.server, token: token)
                store.rename(account.id, to: name)
                if account.remoteID == nil, let remoteID = try? await gateway.accountID(account.server, token: token) {
                    let kept = store.identify(account.id, remoteID: remoteID)
                    if openID == account.id { openID = kept }
                }
                let words = try await gateway.texts(account.server, token: token)
                texts.server = words
                defaults?.set(words, forKey: Self.textsKey)
            } catch APIError.unauthorized {
                tokenRefused(account, token: token.value)
            } catch {
                // Offline or busy: the account stays as it is.
            }
        }
    }
}
