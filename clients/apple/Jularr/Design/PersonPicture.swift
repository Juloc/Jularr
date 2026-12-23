import SwiftUI

/// The round picture of a person; without one, the first letters of the name.
struct PersonPicture: View {
    let person: CastMember
    let size: CGFloat

    var body: some View {
        if let url = person.imageURL {
            RemoteImage(url: url)
                .frame(width: size, height: size)
                .clipShape(Circle())
        } else {
            Text(verbatim: person.name.split(separator: " ").compactMap(\.first).map(String.init).joined())
                .font(.system(size: size * 0.32, weight: .medium))
                .foregroundStyle(.secondary)
                .frame(width: size, height: size)
                .background(Color(.tertiarySystemFill), in: Circle())
                .accessibilityHidden(true)
        }
    }
}
