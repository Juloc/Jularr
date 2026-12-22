import Foundation

/// The last searches of one account, newest first. They lie in the account's folder and go with it.
struct RecentSearches: Sendable {
    static let limit = 10

    /// Nil keeps them in memory only.
    let file: URL?
    private(set) var texts: [String] = []

    init(directory: URL? = nil) {
        file = directory?.appending(path: "searches.json")
        texts = file.flatMap { try? Data(contentsOf: $0) }.flatMap { try? JSONDecoder().decode([String].self, from: $0) } ?? []
    }

    mutating func add(_ text: String) {
        let text = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !text.isEmpty else { return }
        texts.removeAll { $0.caseInsensitiveCompare(text) == .orderedSame }
        texts.insert(text, at: 0)
        texts = Array(texts.prefix(Self.limit))
        write()
    }

    mutating func remove(_ text: String) {
        texts.removeAll { $0 == text }
        write()
    }

    mutating func clear() {
        texts = []
        write()
    }

    private func write() {
        guard let file, let data = try? JSONEncoder().encode(texts) else { return }
        try? FileManager.default.createDirectory(at: file.deletingLastPathComponent(), withIntermediateDirectories: true)
        try? data.write(to: file, options: .atomic)
    }
}
