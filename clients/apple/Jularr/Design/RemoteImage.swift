import CoreImage
import SwiftUI
import UIKit

/// Counts the pictures and videos still on their way, so the picture tests can wait for them instead of sleeping.
@MainActor @Observable
final class LoadCounter {
    static let shared = LoadCounter()
    var pending = 0
}

@MainActor
final class ImageStore {
    static let shared = ImageStore()
    private let cache = NSCache<NSURL, UIImage>()
    private let blurredCache = NSCache<NSURL, UIImage>()

    func cached(_ url: URL) -> UIImage? { cache.object(forKey: url as NSURL) }

    func load(_ url: URL) async -> UIImage? {
        if let image = cached(url) { return image }
        for attempt in 1...3 {
            if let (data, _) = try? await URLSession.shared.data(from: url), let image = UIImage(data: data) {
                cache.setObject(image, forKey: url as NSURL)
                return image
            }
            if Task.isCancelled { return nil }
            try? await Task.sleep(for: .seconds(attempt))
        }
        return nil
    }

    /// A small, strongly blurred copy for the back of a page. Made once, so scrolling blurs nothing.
    func blurred(_ url: URL) async -> UIImage? {
        if let image = blurredCache.object(forKey: url as NSURL) { return image }
        guard let source = await load(url) else { return nil }
        let image = await Task.detached { Self.blur(source) }.value
        if let image { blurredCache.setObject(image, forKey: url as NSURL) }
        return image
    }

    private nonisolated static func blur(_ image: UIImage) -> UIImage? {
        guard let source = CIImage(image: image), source.extent.width > 0 else { return nil }
        let scale = 120 / source.extent.width
        let small = source.transformed(by: CGAffineTransform(scaleX: scale, y: scale))
        let soft = small.clampedToExtent().applyingGaussianBlur(sigma: 8)
        guard let picture = CIContext().createCGImage(soft, from: small.extent) else { return nil }
        return UIImage(cgImage: picture)
    }
}

/// A picture that fills the frame its parent gives it.
struct RemoteImage: View {
    let url: URL?
    @State private var image: UIImage?

    var body: some View {
        Color(.secondarySystemBackground)
            .overlay {
                if let image {
                    Image(uiImage: image).resizable().scaledToFill()
                }
            }
            .clipped()
            .contentShape(Rectangle())
            .accessibilityHidden(true)
            .task(id: url) {
                guard let url else { return }
                if let cached = ImageStore.shared.cached(url) {
                    image = cached
                    return
                }
                LoadCounter.shared.pending += 1
                image = await ImageStore.shared.load(url)
                LoadCounter.shared.pending -= 1
            }
    }
}

/// Invisible; read by the picture tests only.
struct ImageStatus: View {
    var body: some View {
        Text(verbatim: "\(LoadCounter.shared.pending)")
            .font(.system(size: 2))
            .foregroundStyle(.clear)
            .accessibilityIdentifier("pending")
            .allowsHitTesting(false)
    }
}
