import Foundation
import Network

enum SearchEvent: Equatable, Sendable {
    case found(FoundServer)
    /// The system keeps the app away from the home network.
    case denied
    /// No longer refused; the search starts over.
    case allowed
}

/// Looks for servers in the home network. The demo screens answer without a network.
protocol ServerSearch: Sendable {
    /// Every server as it answers; the stream ends with the search. Cancelling whoever reads it stops the search.
    func events() -> AsyncStream<SearchEvent>
}

/// Asks every neighbour on its own: broadcast and multicast would need an entitlement that Apple has to grant.
struct LiveServerSearch: ServerSearch {
    func events() -> AsyncStream<SearchEvent> {
        AsyncStream { continuation in
            let task = Task.detached {
                await Self.run(continuation)
                continuation.finish()
            }
            continuation.onTermination = { _ in task.cancel() }
        }
    }

    private static func run(_ events: AsyncStream<SearchEvent>.Continuation) async {
        let targets = await targets()
        guard let first = targets.first else { return }
        let descriptor = socket(AF_INET, SOCK_DGRAM, IPPROTO_UDP)
        guard descriptor >= 0 else { return }
        defer { close(descriptor) }
        _ = fcntl(descriptor, F_SETFL, fcntl(descriptor, F_GETFL) | O_NONBLOCK)

        let asked = Set(targets)
        var found = Set<ServerOrigin>()
        func collect() {
            while let (data, sender, port) = receive(descriptor) {
                if let server = Discovery.server(reply: data, from: sender, port: port, asked: asked), found.insert(server.origin).inserted {
                    events.yield(.found(server))
                }
            }
        }
        func ask() async throws {
            for target in targets {
                var tries = 0
                // A full send buffer empties in a moment; other errors belong to that one address.
                while !send(descriptor, to: target), errno == ENOBUFS, tries < 20 {
                    tries += 1
                    try await Task.sleep(for: .milliseconds(10))
                }
                collect()
            }
        }
        func listen(until end: ContinuousClock.Instant) async throws {
            while ContinuousClock.now < end {
                try await Task.sleep(for: .milliseconds(50))
                collect()
            }
        }
        func askTwice() async throws {
            try await ask()
            let asking = ContinuousClock.now
            // The server answers a sender only once a second.
            try await listen(until: asking + .milliseconds(1100))
            try await ask()
            try await listen(until: asking + .seconds(2))
        }

        do {
            try await askTwice()
            if found.isEmpty, try await waitForPermission(first, events) { try await askTwice() }
        } catch {
            // Cancelled: the page was left.
        }
    }

    /// The neighbours on Wi-Fi and cable; never over cellular or a VPN.
    private static func targets() async -> [UInt32] {
        var names = Set<String>()
        for await path in NWPathMonitor() {
            names = Set(path.availableInterfaces.filter { $0.type == .wifi || $0.type == .wiredEthernet }.map(\.name))
            break
        }
        var list: UnsafeMutablePointer<ifaddrs>?
        guard !names.isEmpty, getifaddrs(&list) == 0, let list else { return [] }
        defer { freeifaddrs(list) }

        var targets = Set<UInt32>()
        for entry in sequence(first: list, next: { $0.pointee.ifa_next }) {
            let interface = entry.pointee
            guard interface.ifa_flags & UInt32(IFF_UP) != 0, names.contains(String(cString: interface.ifa_name)),
                  let address = interface.ifa_addr, address.pointee.sa_family == sa_family_t(AF_INET),
                  let mask = interface.ifa_netmask else { continue }
            targets.formUnion(Discovery.targets(address: number(address), mask: number(mask)))
        }
        return targets.sorted()
    }

    private static func number(_ address: UnsafeMutablePointer<sockaddr>) -> UInt32 {
        UInt32(bigEndian: UnsafeRawPointer(address).loadUnaligned(as: sockaddr_in.self).sin_addr.s_addr)
    }

    private static func send(_ descriptor: Int32, to target: UInt32) -> Bool {
        var address = sockaddr_in()
        address.sin_len = UInt8(MemoryLayout<sockaddr_in>.size)
        address.sin_family = sa_family_t(AF_INET)
        address.sin_port = in_port_t(Discovery.port).bigEndian
        address.sin_addr.s_addr = target.bigEndian
        return Discovery.request.withUnsafeBytes { bytes in
            withUnsafePointer(to: &address) { pointer in
                pointer.withMemoryRebound(to: sockaddr.self, capacity: 1) {
                    sendto(descriptor, bytes.baseAddress, bytes.count, 0, $0, socklen_t(MemoryLayout<sockaddr_in>.size))
                }
            }
        } >= 0
    }

    /// The next waiting datagram, or nil.
    private static func receive(_ descriptor: Int32) -> (Data, UInt32, Int)? {
        // One more than allowed, so a longer one is seen as too long.
        var buffer = [UInt8](repeating: 0, count: Discovery.largestReply + 1)
        var sender = sockaddr_in()
        var length = socklen_t(MemoryLayout<sockaddr_in>.size)
        let count = buffer.withUnsafeMutableBytes { bytes in
            withUnsafeMutablePointer(to: &sender) { pointer in
                pointer.withMemoryRebound(to: sockaddr.self, capacity: 1) {
                    recvfrom(descriptor, bytes.baseAddress, bytes.count, 0, $0, &length)
                }
            }
        }
        guard count >= 0 else { return nil }
        return (Data(buffer[0..<count]), UInt32(bigEndian: sender.sin_addr.s_addr), Int(in_port_t(bigEndian: sender.sin_port)))
    }

    /// Returns at once while the system allows the home network. Else it reports the refusal and waits for the
    /// permission: the system's question may still be open, and it retries the connection when access is granted.
    private static func waitForPermission(_ neighbour: UInt32, _ events: AsyncStream<SearchEvent>.Continuation) async throws -> Bool {
        let connection = NWConnection(host: NWEndpoint.Host(Discovery.text(neighbour)),
                                      port: NWEndpoint.Port(integerLiteral: UInt16(Discovery.port)), using: .udp)
        defer { connection.cancel() }
        connection.start(queue: .global())
        try await Task.sleep(for: .milliseconds(500))
        guard connection.currentPath?.unsatisfiedReason == .localNetworkDenied else { return false }
        events.yield(.denied)
        while connection.state != .ready, connection.currentPath.map({ $0.unsatisfiedReason == .localNetworkDenied }) ?? true {
            try await Task.sleep(for: .milliseconds(500))
        }
        events.yield(.allowed)
        return true
    }
}
