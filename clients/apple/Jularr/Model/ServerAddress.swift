import Foundation

/// Scheme, host and port of a server: the only thing a device token is ever bound to.
struct ServerOrigin: Hashable, Codable, Sendable {
    let scheme: String
    /// Lower case; an IPv6 address without its brackets.
    let host: String
    /// Nil for the default port of the scheme.
    let port: Int?

    init(scheme: String, host: String, port: Int? = nil) {
        self.scheme = scheme.lowercased()
        self.host = host.lowercased()
        self.port = port == Self.defaultPort(scheme.lowercased()) ? nil : port
    }

    var string: String {
        let name = host.contains(":") ? "[\(host)]" : host
        return "\(scheme)://\(name)" + (port.map { ":\($0)" } ?? "")
    }

    /// For people to read: without the scheme and its default port.
    var display: String { String(string.dropFirst(scheme.count + 3)) }

    var isSecure: Bool { scheme == "https" }

    func matches(_ url: URL) -> Bool {
        guard let otherScheme = url.scheme?.lowercased(), let otherHost = url.host(percentEncoded: false)?.lowercased() else { return false }
        let bare = otherHost.trimmingCharacters(in: CharacterSet(charactersIn: "[]"))
        return otherScheme == scheme && bare == host && (url.port ?? Self.defaultPort(otherScheme)) == (port ?? Self.defaultPort(scheme))
    }

    private static func defaultPort(_ scheme: String) -> Int { scheme == "http" ? 80 : 443 }
}

enum AddressError: Error, Equatable {
    case empty, invalid
    /// Plain http to a server that is not in the home network.
    case insecureRemote
}

/// Turns what was typed into the origins to try.
enum ServerAddress {
    /// Best first. Without a typed scheme it is https; a local address may fall back to http.
    static func candidates(_ input: String) throws -> [ServerOrigin] {
        var text = input.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !text.isEmpty else { throw AddressError.empty }
        guard !text.contains(where: \.isWhitespace) else { throw AddressError.invalid }

        let hasScheme = text.contains("://")
        if !hasScheme {
            // A bare IPv6 address needs its brackets.
            if text.filter({ $0 == ":" }).count > 1 && !text.contains("[") { text = "[\(text)]" }
            text = "https://" + text
        }

        guard let parts = URLComponents(string: text), let scheme = parts.scheme?.lowercased(), scheme == "http" || scheme == "https",
              parts.user == nil, parts.password == nil, let raw = parts.host?.lowercased() else { throw AddressError.invalid }

        let host = raw.trimmingCharacters(in: CharacterSet(charactersIn: "[]"))
        guard isHostName(host) else { throw AddressError.invalid }
        if let port = parts.port, !(1...65535).contains(port) { throw AddressError.invalid }

        let origin = ServerOrigin(scheme: scheme, host: host, port: parts.port)
        if scheme == "http" && !isLocal(host) { throw AddressError.insecureRemote }
        if !hasScheme && isLocal(host) {
            return [origin, ServerOrigin(scheme: "http", host: host, port: parts.port)]
        }
        return [origin]
    }

    private static func isHostName(_ host: String) -> Bool {
        !host.isEmpty && !host.hasPrefix(".") && !host.contains("..") && host.allSatisfy { $0.isLetter || $0.isNumber || ".-_:".contains($0) }
    }

    /// Exactly what App Transport Security lets through with `NSAllowsLocalNetworking`, and of the IP addresses only private ones.
    static func isLocal(_ host: String) -> Bool {
        if host.contains(":") { return isLocalIPv6(host) }

        let parts = host.split(separator: ".", omittingEmptySubsequences: false)
        if parts.count == 4, parts.allSatisfy({ !$0.isEmpty && $0.allSatisfy(\.isNumber) }) {
            let numbers = parts.compactMap { part in part.count > 1 && part.hasPrefix("0") ? nil : UInt8(part) }
            guard numbers.count == 4 else { return false }
            return switch (numbers[0], numbers[1]) {
            case (10, _), (127, _), (192, 168), (169, 254): true
            case (172, 16...31): true
            default: false
            }
        }

        // Numbers in other spellings are addresses too, and not ones to trust.
        if host.allSatisfy({ $0.isNumber || $0 == "." }) || host.hasPrefix("0x") { return false }
        return !host.contains(".") || host.hasSuffix(".local")
    }

    private static func isLocalIPv6(_ host: String) -> Bool {
        if host == "::1" { return true }
        let first = host.prefix { $0 != ":" }
        guard first.count == 4 else { return false }
        return first.hasPrefix("fc") || first.hasPrefix("fd") || ["fe8", "fe9", "fea", "feb"].contains { first.hasPrefix($0) }
    }
}
