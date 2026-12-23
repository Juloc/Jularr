import Observation
import UIKit

/// The server's preview pictures: a few sheets kept, one tile cut out for a position.
@MainActor @Observable
final class PreviewSheets {
    private var sheets: [Int: UIImage] = [:]
    @ObservationIgnored private var order: [Int] = []

    func reset() {
        sheets = [:]
        order = []
    }

    func load(_ number: Int, of asset: Int64, from source: any PlaybackSource) async {
        guard sheets[number] == nil, let data = try? await source.sheet(asset, number), let image = UIImage(data: data),
              !Task.isCancelled, sheets[number] == nil else { return }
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
