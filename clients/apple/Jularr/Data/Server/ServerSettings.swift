import Foundation

/// The settings on the account's server.
struct ServerSettings: SettingsSource {
    let client: APIClient

    private struct Page: Decodable { let items: [Session] }

    private struct Session: Decodable {
        let id: String
        let createdAt: Date
        let isCurrent: Bool
        let deviceName: String?
        let devicePlatform: String?
    }

    private struct Ended: Decodable { let endsCurrentSession: Bool }

    private struct Statistics: Decodable {
        struct Finished: Decodable {
            let mediaTypeId: Int
            let count: Int
        }

        struct Watched: Decodable {
            let workId: Int64
            let title: String
            let durationMs: Int64
        }

        let watchedMs: Int64
        let completed: [Finished]
        let topWorks: [Watched]
    }

    func preferences() async throws -> PlaybackPreferences {
        try await ServerPlayback(client: client).preferences()
    }

    func savePreferences(_ preferences: PlaybackPreferences) async throws {
        try await ServerPlayback(client: client).savePreferences(preferences)
    }

    func sessions() async throws -> [DeviceSession] {
        try await client.get(Page.self, "/api/v1/sessions?page=1&pageSize=100").items.map {
            DeviceSession(id: $0.id, createdAt: $0.createdAt, isCurrent: $0.isCurrent,
                          deviceName: $0.deviceName.flatMap { $0.isEmpty ? nil : $0 },
                          platform: $0.devicePlatform.flatMap { $0.isEmpty ? nil : $0 })
        }
    }

    func endSession(_ id: String) async throws {
        guard let session = UUID(uuidString: id) else { throw APIError.invalidResponse }
        let answer = try await client.send("/api/v1/sessions/\(session.uuidString.lowercased())", method: "DELETE").data
        _ = try client.decode(Ended.self, from: answer)
    }

    func statistics(_ range: StatisticsRange) async throws -> ViewingStatistics {
        let answer = try await client.get(Statistics.self, "/api/v1/statistics?days=\(range.rawValue)")
        return ViewingStatistics(
            watchedMs: answer.watchedMs,
            completed: answer.completed.map { .init(mediaTypeID: $0.mediaTypeId, count: $0.count) },
            top: answer.topWorks.map { .init(id: $0.workId, title: $0.title, durationMs: $0.durationMs) })
    }
}
