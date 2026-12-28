import SwiftUI

/// The first letter of an account on its colour; the server has no profile pictures.
struct AccountAvatar: View {
    let account: Account
    /// All accounts of the device, so two neighbours never share a colour.
    let accounts: [Account]
    let size: CGFloat

    var body: some View {
        Circle()
            .fill(color.gradient)
            .frame(width: size, height: size)
            .overlay {
                Text(verbatim: account.initial)
                    .font(.system(size: size * 0.42, weight: .semibold, design: .rounded))
                    .foregroundStyle(.white)
                    .accessibilityHidden(true)
            }
    }

    private var color: Color {
        let colors: [Color] = [.indigo, .orange, .teal, .pink, .purple, .green]
        let indices = accounts.colorIndices(of: colors.count)
        return accounts.firstIndex(of: account).map { colors[indices[$0]] } ?? colors[0]
    }
}
