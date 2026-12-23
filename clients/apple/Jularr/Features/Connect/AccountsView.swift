import SwiftUI

struct AccountsView: View {
    @Environment(ConnectModel.self) private var model
    @Environment(\.horizontalSizeClass) private var sizeClass

    private var isWide: Bool { sizeClass == .regular }

    var body: some View {
        GeometryReader { proxy in
            ScrollView {
                VStack(spacing: 36) {
                    Text(model.texts.who)
                        .font(.largeTitle.bold())
                        .accessibilityAddTraits(.isHeader)
                    VStack(spacing: 28) {
                        ForEach(rows, id: \.first?.id) { row in
                            HStack(alignment: .top, spacing: isWide ? 48 : 32) {
                                ForEach(row) { account in
                                    AccountButton(account: account, color: color(of: account), size: isWide ? 148 : 112)
                                }
                            }
                        }
                    }
                    Button { model.addAccount() } label: {
                        Label(model.texts.addAccount, systemImage: "plus")
                    }
                    .buttonStyle(.glass)
                    .controlSize(.large)
                }
                .padding(24)
                .frame(maxWidth: .infinity, minHeight: proxy.size.height)
            }
        }
        .background(Color(.systemGroupedBackground))
    }

    private func color(of account: Account) -> Color {
        let colors: [Color] = [.indigo, .orange, .teal, .pink, .purple, .green]
        let indices = model.store.accounts.colorIndices(of: colors.count)
        return model.store.accounts.firstIndex(of: account).map { colors[indices[$0]] } ?? colors[0]
    }

    /// Centred rows: two on a phone, four with room.
    private var rows: [[Account]] {
        let accounts = model.store.accounts
        let width = isWide ? 4 : 2
        return stride(from: 0, to: accounts.count, by: width).map { Array(accounts[$0..<min($0 + width, accounts.count)]) }
    }
}

private struct AccountButton: View {
    @Environment(ConnectModel.self) private var model
    let account: Account
    let color: Color
    let size: CGFloat

    var body: some View {
        Button { model.open(account) } label: {
            VStack(spacing: 10) {
                Circle()
                    .fill(color.gradient)
                    .frame(width: size, height: size)
                    .overlay {
                        Text(verbatim: account.initial)
                            .font(.system(size: size * 0.42, weight: .semibold, design: .rounded))
                            .foregroundStyle(.white)
                            .accessibilityHidden(true)
                    }
                    .opacity(account.isSignedOut ? 0.45 : 1)
                Text(verbatim: account.name)
                    .font(.headline)
                    .lineLimit(1)
                if account.isSignedOut {
                    Text(model.texts.signedOut)
                        .font(.footnote)
                        .foregroundStyle(.secondary)
                }
            }
            .frame(width: size)
        }
        .buttonStyle(.plain)
        .accessibilityIdentifier("account-\(account.name)")
        .contextMenu {
            Button(role: .destructive) { model.askSignOut = account } label: {
                Label(model.texts.signOut, systemImage: "rectangle.portrait.and.arrow.right")
            }
        }
    }
}
