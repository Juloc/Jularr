import SwiftUI
import UIKit

/// Where the app starts while there is no demo: connect, pair, choose who watches.
struct ConnectRootView: View {
    @State var model: ConnectModel
    @Environment(\.scenePhase) private var scenePhase

    var body: some View {
        NavigationStack(path: $model.path) {
            root
                .navigationDestination(for: ConnectRoute.self) { route in
                    switch route {
                    case .address: ServerAddressView()
                    case .pairing: PairingView()
                    }
                }
        }
        .environment(model)
        .onChange(of: scenePhase) { model.isForeground = scenePhase != .background }
        .task { model.resume() }
        .alert(model.texts.signOutQuestion(device: model.deviceName), isPresented: asksToSignOut, presenting: model.askSignOut) { account in
            Button(model.texts.signOut, role: .destructive) { model.signOut(account) }
            Button(model.texts.cancel, role: .cancel) {}
        }
        .alert(model.texts.isSignedOut(model.signedOutNotice?.name ?? ""), isPresented: noticesSignedOut, presenting: model.signedOutNotice) { account in
            Button(model.texts.pair) { model.pair(with: account.server) }
            Button(model.texts.cancel, role: .cancel) {}
        } message: { _ in
            Text(model.texts.pairAgain)
        }
    }

    @ViewBuilder private var root: some View {
        if let account = model.openAccount {
            ConnectedView(account: account)
        } else if model.store.accounts.isEmpty {
            ServerAddressView()
        } else {
            AccountsView()
        }
    }

    private var asksToSignOut: Binding<Bool> {
        Binding(get: { model.askSignOut != nil }, set: { if !$0 { model.askSignOut = nil } })
    }

    private var noticesSignedOut: Binding<Bool> {
        Binding(get: { model.signedOutNotice != nil }, set: { if !$0 { model.signedOutNotice = nil } })
    }
}

/// The app's own model: the Keychain, the settings and the network.
struct LiveConnectView: View {
    @State private var model = ConnectModel(
        store: AccountStore(secrets: KeychainStore(), defaults: .standard, onRemove: { AccountCache.remove($0) }),
        gateway: LiveGateway(),
        defaults: .standard,
        deviceName: UIDevice.current.model)

    var body: some View { ConnectRootView(model: model) }
}
