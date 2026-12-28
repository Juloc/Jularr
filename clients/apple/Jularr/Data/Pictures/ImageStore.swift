import CoreImage
import ImageIO
import UIKit

/// Loads, downsamples and keeps pictures, off the main thread. With a client the server's own pictures carry the token.
final class ImageStore: Sendable {
    /// The demo's pictures, which are drawn and need no token.
    static let shared = ImageStore()

    /// NSCache may be used from any thread.
    private nonisolated(unsafe) let cache = NSCache<NSString, UIImage>()
    private let client: APIClient?
    private let disk: PictureDiskCache?

    init(client: APIClient? = nil, disk: PictureDiskCache? = nil) {
        self.client = client
        self.disk = disk
        cache.totalCostLimit = 96 * 1_048_576
    }

    private func entry(_ url: URL, _ name: String) -> NSString { "\(name) \(url.absoluteString)" as NSString }

    func cached(_ url: URL, size: CGSize) -> UIImage? { cache.object(forKey: entry(url, "\(size.width)x\(size.height)")) }

    /// A picture big enough to fill `size` pixels, and no bigger.
    func load(_ url: URL, size: CGSize) async -> UIImage? {
        if let image = cached(url, size: size) { return image }
        if url.scheme == DemoArt.scheme {
            guard let image = DemoArt.draw(url, filling: size) else { return nil }
            keep(image, entry(url, "\(size.width)x\(size.height)"))
            return image
        }
        guard let data = await bytes(url), !Task.isCancelled, let image = Self.decode(data, filling: size) else { return nil }
        keep(image, entry(url, "\(size.width)x\(size.height)"))
        return image
    }

    /// A small, strongly blurred copy for the back of a page. Made once, so scrolling blurs nothing.
    func blurred(_ url: URL) async -> UIImage? {
        let key = entry(url, "blurred")
        if let image = cache.object(forKey: key) { return image }
        guard let source = await load(url, size: CGSize(width: 240, height: 135)), let image = Self.blur(source) else { return nil }
        keep(image, key)
        return image
    }

    private func keep(_ image: UIImage, _ key: NSString) {
        let pixels = image.cgImage.map { $0.bytesPerRow * $0.height } ?? 0
        cache.setObject(image, forKey: key, cost: pixels)
    }

    private func bytes(_ url: URL) async -> Data? {
        if let data = await disk?.data(for: url) { return data }
        for attempt in 1...3 {
            do {
                let data: Data
                if let client {
                    data = try await client.send(url.absoluteString, accept: "image/webp,image/jpeg").data
                } else {
                    data = try await URLSession.shared.data(from: url).0
                }
                await disk?.store(data, for: url)
                return data
            } catch APIError.notFound, APIError.unauthorized, APIError.forbidden {
                return nil
            } catch {
                if Task.isCancelled { return nil }
                try? await Task.sleep(for: .seconds(attempt))
            }
        }
        return nil
    }

    private static func decode(_ data: Data, filling target: CGSize) -> UIImage? {
        let lazy = [kCGImageSourceShouldCache: false] as CFDictionary
        guard let source = CGImageSourceCreateWithData(data as CFData, lazy),
              let properties = CGImageSourceCopyPropertiesAtIndex(source, 0, lazy) as? [CFString: Any],
              let width = properties[kCGImagePropertyPixelWidth] as? Double,
              let height = properties[kCGImagePropertyPixelHeight] as? Double, width > 0, height > 0 else { return nil }
        let scale = min(1, max(target.width / width, target.height / height))
        let options: [CFString: Any] = [
            kCGImageSourceCreateThumbnailFromImageAlways: true,
            kCGImageSourceCreateThumbnailWithTransform: true,
            kCGImageSourceShouldCacheImmediately: true,
            kCGImageSourceThumbnailMaxPixelSize: Int((max(width, height) * scale).rounded(.up))
        ]
        return CGImageSourceCreateThumbnailAtIndex(source, 0, options as CFDictionary).map { UIImage(cgImage: $0) }
    }

    private static func blur(_ image: UIImage) -> UIImage? {
        guard let source = CIImage(image: image), source.extent.width > 0 else { return nil }
        let scale = 120 / source.extent.width
        let small = source.transformed(by: CGAffineTransform(scaleX: scale, y: scale))
        let soft = small.clampedToExtent().applyingGaussianBlur(sigma: 8)
        guard let picture = CIContext().createCGImage(soft, from: small.extent) else { return nil }
        return UIImage(cgImage: picture)
    }
}
