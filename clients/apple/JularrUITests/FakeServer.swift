import Foundation
import Network
import Synchronization

/// A server just good enough to connect, pair and search, on a free port of this machine. Keeps what was asked.
final class FakeServer: @unchecked Sendable {
    private let listener: NWListener
    private let asked = Mutex<[String]>([])
    private let queue = DispatchQueue(label: "fake-server")

    var requests: [String] { asked.withLock { $0 } }
    var port: UInt16 { listener.port?.rawValue ?? 0 }

    /// How long the catalogs outside the library take.
    private let onlineDelay = Mutex(0.0)

    func delayOnline(by seconds: Double) { onlineDelay.withLock { $0 = seconds } }

    init() throws {
        listener = try NWListener(using: .tcp, on: .any)
        listener.newConnectionHandler = { [weak self] connection in
            guard let self else { return }
            connection.start(queue: queue)
            read(connection, Data())
        }
        let ready = DispatchSemaphore(value: 0)
        listener.stateUpdateHandler = { if case .ready = $0 { ready.signal() } }
        listener.start(queue: queue)
        _ = ready.wait(timeout: .now() + 10)
    }

    deinit { listener.cancel() }

    private func read(_ connection: NWConnection, _ before: Data) {
        connection.receive(minimumIncompleteLength: 1, maximumLength: 65_536) { [weak self] data, _, done, _ in
            guard let self else { return }
            let all = before + (data ?? Data())
            guard let end = all.range(of: Data("\r\n\r\n".utf8)) else {
                if !done { read(connection, all) }
                return
            }
            let head = String(decoding: all[..<end.lowerBound], as: UTF8.self)
            let length = head.lowercased().split(separator: "\r\n").first { $0.hasPrefix("content-length:") }
                .flatMap { Int($0.dropFirst(15).trimmingCharacters(in: .whitespaces)) } ?? 0
            if all.count - all.distance(from: all.startIndex, to: end.upperBound) < length {
                if !done { read(connection, all) }
                return
            }
            let line = head.split(separator: "\r\n").first.map(String.init) ?? ""
            let parts = line.split(separator: " ")
            let body = String(decoding: all[end.upperBound...], as: UTF8.self)
            let path = parts.count > 1 ? String(parts[1]) : ""
            asked.withLock { $0.append("\(parts.first ?? "") \(path) \(body)") }
            let place = path.components(separatedBy: "?")[0]
            let reply = answer(place, path)
            let isOnline = ["/api/v1/discover/search", "/api/v1/discover/catalog/search"].contains(place)
            queue.asyncAfter(deadline: .now() + (isOnline ? onlineDelay.withLock { $0 } : 0)) {
                connection.send(content: reply, completion: .contentProcessed { _ in connection.cancel() })
            }
        }
    }

    private func answer(_ path: String, _ whole: String) -> Data {
        let film = #"{"id":1,"mediaTypeId":1,"title":"Varnholm","availableUnits":1}"#
        let body: String? = switch path {
        case "/api/v1/localization/locales": #"[{"id":1,"locale":"en","name":"English"}]"#
        case "/api/v1/devices/pairings":
            #"{"pairingId":"11111111-2222-3333-4444-555555555555","code":"482913","expiresAt":"\#(ISO8601DateFormatter().string(from: .now.addingTimeInterval(500)))"}"#
        case "/api/v1/devices/pairings/11111111-2222-3333-4444-555555555555/claim": #"{"isPaired":true}"#
        case "/api/v1/profiles": #"{"items":[{"displayName":"Mira"}]}"#
        case "/api/v1/auth": #"{"accountId":1}"#
        case "/api/v1/localization/texts/current": #"{"locale":"de","texts":{}}"#
        case "/api/v1/library": whole.contains("var") ? #"{"items":[\#(film)]}"# : #"{"items":[]}"#
        case "/api/v1/discover/suggestions", "/api/v1/discover/search", "/api/v1/discover/catalog/search": "[]"
        default: nil
        }
        let content = body ?? "{}"
        let head = "HTTP/1.1 \(body == nil ? "404 Not Found" : "200 OK")\r\nContent-Type: application/json\r\n"
            + "Jularr-Device-Token: test-token\r\nConnection: close\r\nContent-Length: \(content.utf8.count)\r\n\r\n"
        return Data((head + content).utf8)
    }
}
