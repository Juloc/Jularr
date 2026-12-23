import Foundation

/// What the app learned about files while it runs.
@MainActor
final class PlaybackMemory {
    static let shared = PlaybackMemory()

    /// Files that did not play as they are.
    var converted: Set<String> = []
    /// Servers that sign no address for a file as it is.
    var cannotSignDirect: Set<String> = []
}

/// Opens and ends the server sessions of one player: one at a time, each ended exactly once. A start that answers
/// after it is no longer wanted ends its session and is not played.
@MainActor
final class PlaybackSessions {
    struct Opened: Sendable, Equatable {
        var plan: PlaybackPlan
        var url: URL
    }

    enum Report: Equatable { case sent, lost, failed }

    private let source: any PlaybackSource
    private let memory: PlaybackMemory
    private let pause: @Sendable (Duration) async throws -> Void
    private(set) var current: String?
    private var generation = 0
    private var positionMs: Int64 = 0
    private var durationMs: Int64?

    init(source: any PlaybackSource, memory: PlaybackMemory = .shared,
         pause: @escaping @Sendable (Duration) async throws -> Void = { try await Task.sleep(for: $0) }) {
        self.source = source
        self.memory = memory
        self.pause = pause
    }

    private func key(_ asset: Int64) -> String { "\(source.memoryKey)|\(asset)" }

    func isConverted(_ asset: Int64) -> Bool { memory.converted.contains(key(asset)) }

    func convert(_ asset: Int64) { memory.converted.insert(key(asset)) }

    /// Nil when a later open or close made this one stale.
    func open(_ asset: Int64, _ request: StartRequest,
              onWaiting: (_ attempt: Int, _ maximum: Int) -> Void = { _, _ in }) async throws -> Opened? {
        generation += 1
        let mine = generation
        await end()
        var request = request
        var hlsOnly = isConverted(asset) || memory.cannotSignDirect.contains(source.memoryKey)
        do {
            while mine == generation {
                if hlsOnly { request.containers = ["hls"] }
                guard let plan = try await start(asset, request, mine, onWaiting) else { return nil }
                current = plan.sessionID
                (positionMs, durationMs) = (plan.resumeMs, plan.durationMs)
                do {
                    let url = try await source.address(of: plan)
                    // A close meanwhile has ended the session already.
                    return mine == generation ? Opened(plan: plan, url: url) : nil
                } catch APIError.notFound where plan.isDirect && !hlsOnly {
                    memory.cannotSignDirect.insert(source.memoryKey)
                    if mine == generation { await end() }
                    hlsOnly = true
                }
            }
            return nil
        } catch {
            guard mine == generation else { return nil }
            await end()
            throw error
        }
    }

    /// The server answers storage_waking while it wakes a sleeping disk.
    private func start(_ asset: Int64, _ request: StartRequest, _ mine: Int,
                       _ onWaiting: (Int, Int) -> Void) async throws -> PlaybackPlan? {
        var attempt = 1
        while true {
            do {
                let plan = try await source.start(asset, request)
                // Stale: this session never becomes the current one, so it is ended here.
                if mine != generation {
                    try? await source.report(plan.sessionID, PlaybackProgress(
                        positionMs: plan.resumeMs, durationMs: plan.durationMs, isEnded: true, isCompleted: false))
                    return nil
                }
                return plan
            } catch APIError.server(_, "storage_waking"?) where attempt < PlaybackRules.storageAttempts {
                if mine != generation { return nil }
                onWaiting(attempt, PlaybackRules.storageAttempts)
                attempt += 1
                try await pause(PlaybackRules.storageWait)
                if mine != generation { return nil }
            }
        }
    }

    /// Where the viewer is, sent with the next report and with the end.
    func update(positionMs: Int64, durationMs: Int64?) {
        self.positionMs = max(0, positionMs)
        if let durationMs { self.durationMs = durationMs }
    }

    func report() async -> Report {
        guard let session = current else { return .sent }
        do {
            try await source.report(session, PlaybackProgress(positionMs: positionMs, durationMs: durationMs,
                                                              isEnded: false, isCompleted: false))
            return .sent
        } catch APIError.notFound, APIError.server(410, _) {
            return session == current ? .lost : .sent
        } catch {
            return .failed
        }
    }

    func end(completed: Bool = false) async {
        guard let session = current else { return }
        current = nil
        try? await source.report(session, PlaybackProgress(positionMs: positionMs, durationMs: durationMs,
                                                           isEnded: true, isCompleted: completed))
    }

    /// Ends the session and makes every start still on its way stale.
    func close(completed: Bool = false) async {
        generation += 1
        await end(completed: completed)
    }
}
