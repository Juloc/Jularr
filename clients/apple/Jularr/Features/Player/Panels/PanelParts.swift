import SwiftUI

/// A sub-page inside a panel.
enum PanelPage: Hashable { case adjust, style, shift }

enum PanelStyle {
    /// A light layer on the glass instead of the system's solid row.
    static let row = Color.white.opacity(0.1)
}

extension View {
    /// Lets the panel's glass show through a list and its navigation.
    func panelList() -> some View {
        scrollContentBackground(.hidden)
            .containerBackground(.clear, for: .navigation)
    }
}

/// A row that is chosen with a tap; the chosen one has the checkmark.
struct ChoiceRow: View {
    let title: String
    var detail: String?
    let chosen: Bool
    let action: () -> Void

    var body: some View {
        Button(action: action) {
            HStack(spacing: 12) {
                Text(verbatim: title)
                Spacer(minLength: 0)
                if let detail { Text(verbatim: detail).foregroundStyle(.secondary) }
                Image(systemName: "checkmark").font(.body.weight(.semibold)).opacity(chosen ? 1 : 0)
                    .accessibilityHidden(true)
            }
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .accessibilityAddTraits(chosen ? .isSelected : [])
    }
}
