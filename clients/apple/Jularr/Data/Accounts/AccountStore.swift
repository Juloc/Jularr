import Foundation
import Observation

struct Account: Identifiable, Codable, Equatable, Sendable {
    let id: UUID
    let server: ServerOrigin
    /// The server's account id; nil while it could not be read. Names are not an identity.
    var remoteID: Int64?
    var name: String
    var signedInAt = Date.now
    var isSignedOut = false

    /// The server has no profile pictures: the first letter on a colour that stays with the name.
    var initial: String { name.first.map { String($0).uppercased() } ?? "?" }
}

extension [Account] {
    /// A colour number for each entry: from the server's account id, else from the entry's own id, and never the
    /// same as the entry before.
    func colorIndices(of count: Int) -> [Int] {
        var indices: [Int] = []
        for account in self {
            let seed = account.remoteID.map { Int($0.magnitude % UInt64(count)) }
                ?? Int(account.id.uuid.15) % count
            indices.append(seed == indices.last && count > 1 ? (seed + 1) % count : seed)
        }
        return indices
    }
}

/// The accounts on this device. Names and servers are ordinary settings; tokens are only in the secret store.
@MainActor @Observable
final class AccountStore {
    private struct Saved: Codable { var accounts: [Account]; var activeID: UUID? }
    private static let key = "accounts"

    private(set) var accounts: [Account] = []
    private(set) var activeID: UUID?
    /// One per account, so a renewal reaches everybody who holds it.
    @ObservationIgnored private var tokens: [UUID: SessionToken] = [:]
    private let secrets: any SecretStoring
    private let defaults: UserDefaults?
    /// Lets go of what was kept for an account.
    private let onRemove: @Sendable (UUID) -> Void

    init(secrets: any SecretStoring, defaults: UserDefaults?, onRemove: @escaping @Sendable (UUID) -> Void = { _ in }) {
        self.secrets = secrets
        self.onRemove = onRemove
        self.defaults = defaults
        if let data = defaults?.data(forKey: Self.key), let saved = try? JSONDecoder().decode(Saved.self, from: data) {
            accounts = saved.accounts
            activeID = saved.activeID
        }
        // A restored backup brings the names but not the tokens.
        for index in accounts.indices where !accounts[index].isSignedOut {
            do {
                if try secrets.read(accounts[index].id.uuidString) == nil { accounts[index].isSignedOut = true }
            } catch {
                // A Keychain that cannot be read now says nothing about the account.
            }
        }
    }

    var active: Account? { accounts.first { $0.id == activeID } }

    /// The same account id on the same server is that account, signed in again. Without an id it is always a new entry.
    @discardableResult
    func add(server: ServerOrigin, remoteID: Int64?, name: String?, token: String) throws -> Account {
        let index = remoteID.flatMap { remoteID in accounts.firstIndex { $0.server == server && $0.remoteID == remoteID } }
        let account = Account(id: index.map { accounts[$0].id } ?? UUID(), server: server, remoteID: remoteID,
                              name: name ?? index.map { accounts[$0].name } ?? server.host)
        try secrets.write(token, for: account.id.uuidString)
        tokens[account.id] = nil
        if let index { accounts[index] = account } else { accounts.append(account) }
        activeID = account.id
        save()
        return account
    }

    /// The token of an account; renewals go back into the secret store.
    func token(for id: UUID) -> SessionToken? {
        if let known = tokens[id] { return known }
        let key = id.uuidString
        guard let stored = try? secrets.read(key) else { return nil }
        let secrets = secrets
        let token = SessionToken(stored) { previous, renewed in
            // Not over a newer sign-in, and not for an account signed out meanwhile.
            if (try? secrets.read(key)) == previous { try? secrets.write(renewed, for: key) }
        }
        tokens[id] = token
        return token
    }

    func activate(_ id: UUID) {
        activeID = id
        save()
    }

    /// Fills in an id that could not be read before. Two entries of one account become one: the newer sign-in stays.
    /// Answers with the entry that is left.
    @discardableResult
    func identify(_ id: UUID, remoteID: Int64) -> UUID {
        guard let index = accounts.firstIndex(where: { $0.id == id }) else { return id }
        accounts[index].remoteID = remoteID
        let server = accounts[index].server
        let same = accounts.filter { $0.server == server && $0.remoteID == remoteID }
        let newest = same.max { $0.signedInAt < $1.signedInAt }?.id ?? id
        for older in same where older.id != newest {
            if activeID == older.id { activeID = newest }
            remove(older.id)
        }
        save()
        return newest
    }

    func rename(_ id: UUID, to name: String) {
        guard let index = accounts.firstIndex(where: { $0.id == id }), accounts[index].name != name else { return }
        accounts[index].name = name
        save()
    }

    /// The server refused this token. A newer one is left alone.
    func markSignedOut(_ id: UUID, refused: String) {
        guard let index = accounts.firstIndex(where: { $0.id == id }),
              (try? secrets.read(id.uuidString)) == refused else { return }
        try? secrets.delete(id.uuidString)
        tokens[id] = nil
        accounts[index].isSignedOut = true
        save()
    }

    func remove(_ id: UUID) {
        try? secrets.delete(id.uuidString)
        tokens[id] = nil
        accounts.removeAll { $0.id == id }
        if activeID == id { activeID = accounts.first?.id }
        save()
        onRemove(id)
    }

    private func save() {
        if let data = try? JSONEncoder().encode(Saved(accounts: accounts, activeID: activeID)) {
            defaults?.set(data, forKey: Self.key)
        }
    }
}
