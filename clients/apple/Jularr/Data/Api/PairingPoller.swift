import Foundation

enum PairingOutcome: Equatable, Sendable {
    case claimed(token: String)
    case expired
    /// The server ended the pairing before its time: refused on the pairing page, or the account may not sign in.
    case refused
    case failed(APIError)
}

/// Asks every five seconds whether the code was confirmed.
struct PairingPoller: Sendable {
    static let interval = Duration.seconds(5)

    let gateway: any ServerGateway
    var now: @Sendable () -> Date = { .now }
    var pause: @Sendable (Duration) async throws -> Void = { try await Task.sleep(for: $0) }
    /// False while the app is in the background: the answer with the token comes only once and must not get lost.
    var mayAsk: @Sendable () async -> Bool = { true }

    func wait(for pairing: Pairing, on origin: ServerOrigin) async throws -> PairingOutcome {
        while true {
            try await pause(Self.interval)
            if now() >= pairing.deadline { return .expired }
            if !(await mayAsk()) { continue }
            do {
                if let token = try await gateway.claim(origin, pairingID: pairing.id) { return .claimed(token: token) }
            } catch APIError.notFound {
                // The server does not say why; shortly before the end it is the end of the code.
                return now() < pairing.deadline.addingTimeInterval(-30) ? .refused : .expired
            } catch APIError.forbidden {
                return .refused
            } catch APIError.busy(let retryAfter) {
                try await pause(.seconds(min(max(retryAfter ?? 10, 1), 60)))
            } catch APIError.unreachable {
                continue
            } catch let error as APIError {
                return .failed(error)
            }
        }
    }
}
