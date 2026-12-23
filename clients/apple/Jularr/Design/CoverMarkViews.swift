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
