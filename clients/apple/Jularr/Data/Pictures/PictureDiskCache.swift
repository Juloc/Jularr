import CryptoKit
import Foundation

/// The pictures of one account on disk, limited in size. The ones not looked at longest go first.
actor PictureDiskCache {
    let directory: URL
    private let limit: Int
    private var size: Int?

    init(directory: URL, limit: Int = 150 * 1_048_576) {
        self.directory = directory
        self.limit = limit
    }

    private func location(for url: URL) -> URL {
        let name = SHA256.hash(data: Data(url.absoluteString.utf8)).map { String(format: "%02x", $0) }.joined()
        return directory.appending(path: name)
    }

    func data(for url: URL) -> Data? {
        let file = location(for: url)
        guard let data = try? Data(contentsOf: file) else { return nil }
        try? FileManager.default.setAttributes([.modificationDate: Date.now], ofItemAtPath: file.path(percentEncoded: false))
        return data
    }

    func store(_ data: Data, for url: URL) {
        guard data.count <= limit else { return }
        try? FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        let before = size ?? files().reduce(0) { $0 + $1.size }
        guard (try? data.write(to: location(for: url), options: .atomic)) != nil else { return }
        size = before + data.count
        if before + data.count > limit { trim() }
    }

    /// Down to four fifths, so not every new picture trims again.
    private func trim() {
        var list = files().sorted { $0.used < $1.used }
        var total = list.reduce(0) { $0 + $1.size }
        while total > limit / 5 * 4, !list.isEmpty {
            let oldest = list.removeFirst()
            try? FileManager.default.removeItem(at: oldest.url)
            total -= oldest.size
        }
        size = total
    }

    private func files() -> [(url: URL, size: Int, used: Date)] {
        let keys: [URLResourceKey] = [.fileSizeKey, .contentModificationDateKey]
        let urls = (try? FileManager.default.contentsOfDirectory(at: directory, includingPropertiesForKeys: keys)) ?? []
        return urls.map { url in
            let values = try? url.resourceValues(forKeys: Set(keys))
            return (url, values?.fileSize ?? 0, values?.contentModificationDate ?? .distantPast)
        }
    }
}
