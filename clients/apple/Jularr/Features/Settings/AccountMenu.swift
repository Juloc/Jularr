import SwiftUI

/// The account button of Start, Library, Watchlist and Search.
private struct AccountMenu: ViewModifier {
    @Environment(AppModel.self) private var model
    @Environment(ConnectModel.self) private var connect: ConnectModel?

    func body(content: Content) -> some View {
        content.toolbar {
            if let connect, let account = connect.openAccount {
                ToolbarItem(placement: .topBarTrailing) { menu(connect, account) }
            }
        }
    }

    private func menu(_ connect: ConnectModel, _ account: Account) -> some View {
        Menu {
            Section(account.name) {
                Button { model.showsSettings = true } label: {
                    Label(Texts.settings, systemImage: "gearshape")
                }
                .accessibilityIdentifier("menu-settings")
                Button { connect.switchAccount() } label: {
                    Label(Texts.switchAccount, systemImage: "arrow.left.arrow.right")
                }
                Button(role: .destructive) { connect.askSignOut = account } label: {
                    Label(Texts.signOut, systemImage: "rectangle.portrait.and.arrow.right")
                }
            }
        } label: {
            Label(Texts.account, systemImage: "person")
        }
        .accessibilityIdentifier("account-menu")
    }
}

extension View {
    func accountMenu() -> some View { modifier(AccountMenu()) }
}
