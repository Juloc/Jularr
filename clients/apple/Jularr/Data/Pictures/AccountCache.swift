import Foundation

/// Where one account keeps what may be thrown away, and how it is thrown away with the account.
enum AccountCache {
    static var root: URL { URL.cachesDirectory.appending(path: "Accounts") }

    static func directory(_ id: UUID, in root: URL = AccountCache.root) -> URL { root.appending(path: id.uuidString) }

    static func remove(_ id: UUID, in root: URL = AccountCache.root) {
        try? FileManager.default.removeItem(at: directory(id, in: root))
    }
}
