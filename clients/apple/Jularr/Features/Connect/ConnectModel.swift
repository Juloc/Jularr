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
    private var searchTask: Task<Void, Never>?
    private var showsAddressPage = false
    private var isActive = true
    /// The system's question about the home network makes the first search fail, so coming back searches once more.
    private var searchesOnReturn = false
    /// Refused while the app was not active: the question may still be open.
    private var isUndecided = false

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

    func searchAgain() {
        searchesOnReturn = true
        startSearch()
    }

    func sceneChanged(active: Bool) {
        let returned = active && !isActive
        isActive = active
        guard returned, showsAddressPage else { return }
        switch nearby {
        case .found: return
        // The person may come back from the Settings.
        case .denied: startSearch()
        case .searching, .nothing:
            guard searchesOnReturn || isUndecided else { return }
            searchesOnReturn = false
            startSearch()
        }
    }

    private func startSearch() {
        searchTask?.cancel()
        nearby = .searching
        isUndecided = false
        searchTask = Task {
            var servers: [FoundServer] = []
            var isDenied = false
            for await event in search.events() {
                if Task.isCancelled { return }
                switch event {
                case .found(let server):
                    if !servers.contains(where: { $0.origin == server.origin }) { servers.append(server) }
                    nearby = .found(servers)
                case .denied: isDenied = true
                }
            }
            if Task.isCancelled || !servers.isEmpty { return }
            if !isDenied {
                nearby = .nothing
            } else if isActive {
                nearby = .denied
            } else {
                isUndecided = true
            }
        }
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
        connect([found.origin])
    }

    private func connect(_ candidates: [ServerOrigin]) {
        address = .connecting
        let gateway = gateway
        connectTask = Task {
            var problem = ConnectProblem.noServer
            for origin in candidates {
                do {
                    try await gateway.checkServer(origin)
                    if Task.isCancelled { return }
                    let outside = await PublicAddress.of(origin) { try await gateway.publicURL($0) }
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
