import SwiftUI

/// The page behind a title: its own picture, blurred and dimmed, still while the page scrolls. With Reduce
/// Transparency it is the plain page colour.
struct PageBackdrop: View {
    let url: URL?
    /// Ends in the plain page colour further down.
    var runsOut = false
    @Environment(\.accessibilityReduceTransparency) private var plain
    @Environment(\.colorScheme) private var colorScheme
    @Environment(\.imageStore) private var store
    @State private var image: UIImage?

    var body: some View {
        Color(.systemBackground)
            .overlay {
                if !plain, let image {
                    Color.clear
                        .overlay { Image(uiImage: image).resizable().scaledToFill() }
                        .clipped()
                        .overlay(Color(.systemBackground).opacity(colorScheme == .dark ? 0.7 : 0.75))
                        .mask {
                            LinearGradient(stops: [.init(color: .black, location: 0.45),
                                                   .init(color: runsOut ? .clear : .black, location: 0.9)],
                                           startPoint: .top, endPoint: .bottom)
                        }
                }
            }
            .ignoresSafeArea()
            .accessibilityHidden(true)
            .task(id: url) {
                guard let url else { return }
                LoadCounter.shared.pending += 1
                image = await store.blurred(url)
                LoadCounter.shared.pending -= 1
            }
    }
}
