import Foundation

/// A server reached at home is also reached from outside when its administrator set a public address. The app then
/// keeps that one, so it works at home and away. The rules of the Android app.
enum PublicAddress {
    /// The public address of the server at `home`, or nil to stay with `home`: none is set, it does not answer from
    /// here, or another server answers there. `publicURL` asks the server at an address for its public address.
    static func of(_ home: ServerOrigin, publicURL: @Sendable (ServerOrigin) async throws -> String?) async -> ServerOrigin? {
        guard ServerAddress.isLocal(home.host),
              let named = try? await publicURL(home), let address = usable(named), address != home,
              let confirmed = try? await publicURL(address), usable(confirmed) == address else { return nil }
        return address
    }

    /// Only an address, and never plain http to a public name: the token would leave the house unprotected.
    private static func usable(_ text: String) -> ServerOrigin? {
        guard let parts = URLComponents(string: text), parts.scheme != nil, parts.path.isEmpty || parts.path == "/",
              parts.query == nil, parts.fragment == nil else { return nil }
        return (try? ServerAddress.candidates(text))?.first
    }
}
