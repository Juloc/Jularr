import Observation
import UIKit

/// The server's preview pictures: a few sheets kept, one tile cut out for a position.
@MainActor @Observable
final class PreviewSheets {
    private var sheets: [Int: UIImage] = [:]
    @ObservationIgnored private var order: [Int] = []
    /// Sheets on their way, so the chapter pictures of one sheet ask once.
    @ObservationIgnored private var loading: [Int: Task<Data?, Never>] = [:]

    func reset() {
        sheets = [:]
        order = []
        loading = [:]
    }

    func load(_ number: Int, of asset: Int64, from source: any PlaybackSource) async {
        guard sheets[number] == nil else { return }
        let task = loading[number] ?? Task { try? await source.sheet(asset, number) }
        loading[number] = task
        let data = await task.value
        // Another file's answer is dropped.
        guard loading[number] == task || sheets[number] != nil else { return }
        loading[number] = nil
        guard let data, let image = UIImage(data: data), sheets[number] == nil else { return }
        sheets[number] = image
        order.append(number)
        if order.count > 3 { sheets[order.removeFirst()] = nil }
    }

    func picture(_ info: Trickplay, atMs position: Int64) -> UIImage? {
        guard let tile = info.tile(atMs: position), let sheet = sheets[tile.sheet]?.cgImage else { return nil }
        let frame = CGRect(x: tile.x, y: tile.y, width: info.tileWidth, height: info.tileHeight)
        return sheet.cropping(to: frame).map { UIImage(cgImage: $0) }
    }
}
