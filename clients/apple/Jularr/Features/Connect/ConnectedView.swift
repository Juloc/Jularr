import SwiftUI

/// Signed in. The pages with the server's titles follow.
struct ConnectedView: View {
    @Environment(ConnectModel.self) private var model
    let account: Account

    var body: some View {
        ContentUnavailableView {
            Label(model.texts.signedInAs(account.name), systemImage: "checkmark.circle")
        } description: {
            Text(verbatim: "\(account.server.host)\n\(model.texts.homeSoon)")
        } actions: {
            Button(model.texts.switchAccount) { model.switchAccount() }
                .buttonStyle(.glass)
                .controlSize(.large)
        }
        .toolbar {
            ToolbarItem(placement: .topBarTrailing) {
                Menu {
                    Button { model.switchAccount() } label: {
                        Label(model.texts.switchAccount, systemImage: "arrow.left.arrow.right")
                    }
                    Button(role: .destructive) { model.askSignOut = account } label: {
                        Label(model.texts.signOut, systemImage: "rectangle.portrait.and.arrow.right")
                    }
                } label: {
                    Label(model.texts.account, systemImage: "person")
                }
            }
        }
    }
}
