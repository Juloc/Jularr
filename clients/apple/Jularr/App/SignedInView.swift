import SwiftUI

/// The titles and pictures of the account that is open.
struct AccountSession {
    let model: AppModel
    let pictures: ImageStore
}

struct SignedInView: View {
    let account: Account
    let open: (Account) -> AccountSession
    @Environment(ConnectModel.self) private var connect
    @Environment(\.scenePhase) private var scenePhase
    @State private var session: AccountSession?

    var body: some View {
        Group {
            if let session {
                MainTabs()
                    .environment(session.model)
                    .environment(\.imageStore, session.pictures)
            } else {
                Color(.systemBackground)
            }
        }
        .task {
            guard session == nil else { return }
            let opened = open(account)
            opened.model.onUnauthorized = { [weak connect, account] in
                guard let connect, let token = connect.store.token(for: account.id)?.value else { return }
                connect.tokenRefused(account, token: token)
            }
            session = opened
        }
        .onChange(of: scenePhase) {
            if scenePhase == .active, let session { Task { await session.model.refreshIfStale() } }
        }
    }
}
