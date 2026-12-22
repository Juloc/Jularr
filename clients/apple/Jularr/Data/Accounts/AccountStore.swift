import Foundation
import Observation

struct Account: Identifiable, Codable, Equatable, Sendable {
    let id: UUID
    let server: ServerOrigin
    var name: String
    var isSignedOut = false

    /// The server has no profile pictures: the first letter on a colour that stays with the name.
    var initial: String { name.first.map { String($0).uppercased() } ?? "?" }

    func colorIndex(of count: Int) -> Int {
        name.unicodeScalars.reduce(0) { ($0 + Int($1.value)) % count }
    }
}

/// The accounts on this device. Names and servers are ordinary settings; tokens are only in the secret store.
@MainActor @Observable
final class AccountStore {
    private struct Saved: Codable { var accounts: [Account]; var activeID: UUID? }
    private static let key = "accounts"

    private(set) var accounts: [Account] = []
    private(set) var activeID: UUID?
    private let secrets: any SecretStoring
    private let defaults: UserDefaults?

    init(secrets: any SecretStoring, defaults: UserDefaults?) {
        self.secrets = secrets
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

    /// The same name on the same server is the same account, signed in again.
    @discardableResult
    func add(server: ServerOrigin, name: String, token: String) throws -> Account {
        let index = accounts.firstIndex { $0.server == server && $0.name == name }
        let account = Account(id: index.map { accounts[$0].id } ?? UUID(), server: server, name: name)
        try secrets.write(token, for: account.id.uuidString)
        if let index { accounts[index] = account } else { accounts.append(account) }
        activeID = account.id
        save()
        return account
    }

    /// The token of an account; renewals go back into the secret store.
    func token(for id: UUID) -> SessionToken? {
        let key = id.uuidString
        guard let stored = try? secrets.read(key) else { return nil }
        let secrets = secrets
        return SessionToken(stored) { renewed in
            // Not for an account signed out meanwhile.
            if (try? secrets.read(key)) != nil { try? secrets.write(renewed, for: key) }
        }
    }

    func activate(_ id: UUID) {
        activeID = id
        save()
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
        accounts[index].isSignedOut = true
        save()
    }

    func remove(_ id: UUID) {
        try? secrets.delete(id.uuidString)
        accounts.removeAll { $0.id == id }
        if activeID == id { activeID = accounts.first?.id }
        save()
    }

    private func save() {
        if let data = try? JSONEncoder().encode(Saved(accounts: accounts, activeID: activeID)) {
            defaults?.set(data, forKey: Self.key)
        }
    }
}
