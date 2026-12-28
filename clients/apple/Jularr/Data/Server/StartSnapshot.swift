import Foundation

/// The last start page of one account, so it is still there without the server.
struct StartSnapshot: Sendable {
    let directory: URL

    private var file: URL { directory.appending(path: "start.json") }

    func read() -> StartData? {
        (try? Data(contentsOf: file)).flatMap { try? JSONDecoder().decode(StartData.self, from: $0) }
    }

    func write(_ data: StartData) {
        guard let encoded = try? JSONEncoder().encode(data) else { return }
        try? FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        try? encoded.write(to: file, options: .atomic)
    }
}
