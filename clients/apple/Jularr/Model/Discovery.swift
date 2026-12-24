import Foundation

/// A server that answered the search in the home network.
struct FoundServer: Hashable, Identifiable, Sendable {
    let origin: ServerOrigin
    let name: String
    /// Set once the server there has named the same address itself.
    var publicAddress: ServerOrigin?

    var id: ServerOrigin { origin }
}

/// Whom the search asks and which answers it takes. IPv4 addresses are numbers here, the first part highest.
enum Discovery {
    static let port = 37812
    static let request = Data("JULARR_DISCOVER_V1".utf8)
    static let largestReply = 2048

    static func text(_ address: UInt32) -> String {
        [24, 16, 8, 0].map { String((address >> $0) & 0xFF) }.joined(separator: ".")
    }

    /// The neighbours of a home network address, at most those of the /24 around it.
    static func targets(address: UInt32, mask: UInt32) -> [UInt32] {
        let isHome = address >> 24 == 10 || address >> 20 == 0xAC1 || address >> 16 == 0xC0A8
        guard isHome else { return [] }
        let narrow = mask | 0xFFFF_FF00
        let network = address & narrow
        let broadcast = network | ~narrow
        guard broadcast - network > 1 else { return [] }
        return (network + 1..<broadcast).filter { $0 != address }
    }

    private struct Reply: Decodable {
        let service: String
        let port: Int
        let https: Bool?
        let name: String?
    }

    /// Nil for everything that is not the answer of a Jularr that was asked.
    static func server(reply: Data, from sender: UInt32, port: Int, asked: Set<UInt32>) -> FoundServer? {
        guard asked.contains(sender), port == Self.port, reply.count <= largestReply,
              let answer = try? JSONDecoder().decode(Reply.self, from: reply),
              answer.service == "jularr", (1...65535).contains(answer.port) else { return nil }
        let origin = ServerOrigin(scheme: answer.https == true ? "https" : "http", host: text(sender), port: answer.port)
        return FoundServer(origin: origin, name: name(answer.name))
    }

    private static func name(_ raw: String?) -> String {
        let printable = String(String.UnicodeScalarView((raw ?? "").unicodeScalars.filter { !CharacterSet.controlCharacters.contains($0) }))
        let name = printable.trimmingCharacters(in: .whitespacesAndNewlines)
        return name.isEmpty || name.count > 64 ? "Jularr" : name
    }
}
