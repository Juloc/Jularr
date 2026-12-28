import SwiftUI

/// Counts the pictures and videos still on their way, so the picture tests can wait for them instead of sleeping.
@MainActor @Observable
final class LoadCounter {
    static let shared = LoadCounter()
    var pending = 0
}

extension EnvironmentValues {
    @Entry var imageStore: ImageStore = ImageStore.shared
    /// Set in the demo: a sheet hides the page under it from the picture tests, so it counts the loads itself.
    @Entry var showsLoadCount = false
}

/// A picture that fills the frame its parent gives it. Loading stops when it goes away.
struct RemoteImage: View {
    let url: URL?
    /// Shown when there is nothing at `url`.
    var fallback: URL?
    @Environment(\.imageStore) private var store
    @Environment(\.displayScale) private var displayScale
    @State private var image: UIImage?
    @State private var shown: URL?
    @State private var size = CGSize.zero

    private struct Wanted: Equatable {
        let url: URL?
        let pixels: CGSize
    }

    /// In steps, so a few points more do not load the picture again.
    private var wanted: Wanted {
        func step(_ points: CGFloat) -> CGFloat { (points * displayScale / 64).rounded(.up) * 64 }
        return Wanted(url: url, pixels: CGSize(width: step(size.width), height: step(size.height)))
    }

    var body: some View {
        Color(.secondarySystemBackground)
            .overlay {
                if let image, shown == url {
                    Image(uiImage: image).resizable().scaledToFill()
                }
            }
            .clipped()
            .contentShape(Rectangle())
            .accessibilityHidden(true)
            .onGeometryChange(for: CGSize.self) { $0.size } action: { size = $0 }
            .task(id: wanted) {
                let next = wanted
                guard let url = next.url, next.pixels.width > 0, next.pixels.height > 0 else { return }
                if let cached = store.cached(url, size: next.pixels) {
                    (image, shown) = (cached, url)
                    return
                }
                LoadCounter.shared.pending += 1
                var loaded = await store.load(url, size: next.pixels)
                if loaded == nil, let fallback, fallback != url, !Task.isCancelled {
                    loaded = await store.load(fallback, size: next.pixels)
                }
                LoadCounter.shared.pending -= 1
                if let loaded { (image, shown) = (loaded, url) }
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
