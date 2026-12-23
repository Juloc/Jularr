import Foundation
import Security
import Synchronization

/// Where device tokens are kept.
protocol SecretStoring: Sendable {
    func read(_ key: String) throws -> String?
    func write(_ value: String, for key: String) throws
    func delete(_ key: String) throws
}

struct KeychainError: Error, Equatable { let status: OSStatus }

/// Apple's Keychain: this device only, readable after the first unlock, never synchronised.
struct KeychainStore: SecretStoring {
    var service = "de.juloc.jularr.ios.device-token"

    private func query(_ key: String) -> [String: Any] {
        [kSecClass as String: kSecClassGenericPassword, kSecAttrService as String: service, kSecAttrAccount as String: key]
    }

    func read(_ key: String) throws -> String? {
        var query = query(key)
        query[kSecReturnData as String] = true
        query[kSecMatchLimit as String] = kSecMatchLimitOne
        var result: CFTypeRef?
        let status = SecItemCopyMatching(query as CFDictionary, &result)
        if status == errSecItemNotFound { return nil }
        guard status == errSecSuccess, let data = result as? Data else { throw KeychainError(status: status) }
        return String(data: data, encoding: .utf8)
    }

    func write(_ value: String, for key: String) throws {
        let values: [String: Any] = [
            kSecValueData as String: Data(value.utf8),
            kSecAttrAccessible as String: kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly
        ]
        var status = SecItemUpdate(query(key) as CFDictionary, values as CFDictionary)
        if status == errSecItemNotFound {
            status = SecItemAdd(query(key).merging(values) { $1 } as CFDictionary, nil)
        }
        guard status == errSecSuccess else { throw KeychainError(status: status) }
    }

    func delete(_ key: String) throws {
        let status = SecItemDelete(query(key) as CFDictionary)
        guard status == errSecSuccess || status == errSecItemNotFound else { throw KeychainError(status: status) }
    }
}

/// For the demo screens and the tests.
final class MemorySecrets: SecretStoring {
    private let values = Mutex<[String: String]>([:])

    func read(_ key: String) throws -> String? { values.withLock { $0[key] } }
    func write(_ value: String, for key: String) throws { values.withLock { $0[key] = value } }
    func delete(_ key: String) throws { values.withLock { $0[key] = nil } }
}
