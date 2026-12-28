import SwiftUI

/// "Verfügbar" or "6 / 12" in the top left corner of a cover.
struct CoverTagLabel: View {
    let tag: CoverTag
    /// Leaves the other corner to the heart.
    let besideHeart: Bool

    var body: some View {
        Text(verbatim: Texts.tag(tag))
            .font(.caption2.weight(.semibold))
            .lineLimit(1)
            .minimumScaleFactor(0.7)
            // A cover does not grow with the type.
            .dynamicTypeSize(...DynamicTypeSize.large)
            .foregroundStyle(ink)
            .padding(.horizontal, 5)
            .padding(.vertical, 2)
            .background(fill, in: Capsule())
            .padding(.leading, 6)
            .padding(.top, 6)
            .padding(.trailing, besideHeart ? 40 : 6)
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
    }

    private var fill: Color {
        tag == .available ? Theme.availableFill : Theme.partialFill
    }

    private var ink: Color {
        tag == .available ? Theme.availableInk : Theme.partialInk
    }
}

/// The heart in the top right corner of a cover, with a touch area larger than its disc.
struct CoverHeart: View {
    let title: Title
    @Environment(AppModel.self) private var model
    /// Only the viewer's taps are felt, not what a load brings.
    @State private var taps = 0

    var body: some View {
        let marked = model.favorite(of: title) == true
        Button {
            taps += 1
            Task { await model.toggleWatchlist(title) }
        } label: {
            disc(marked)
        }
        .buttonStyle(.plain)
        .animation(.snappy, value: marked)
        .sensoryFeedback(.impact(weight: .light), trigger: taps)
        .accessibilityLabel(Texts.toggleFavorite(marked))
        .accessibilityAddTraits(marked ? .isSelected : [])
        .accessibilityIdentifier("heart-\(title.id)")
    }

    private func disc(_ marked: Bool) -> some View {
        Image(systemName: marked ? "heart.fill" : "heart")
            .font(.footnote.weight(.semibold))
            .foregroundStyle(.primary)
            .contentTransition(.symbolEffect(.replace))
            .frame(width: 30, height: 30)
            .background(.regularMaterial, in: Circle())
            .padding(6)
            .frame(width: 44, height: 44, alignment: .topTrailing)
            .contentShape(Rectangle())
    }
}
