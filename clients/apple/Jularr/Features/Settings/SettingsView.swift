import SwiftUI

enum SettingsRoute: Hashable { case look, playback, languages, subtitleStyle, devices, statistics, info }

/// Apple's form in a sheet, the same on iPhone and iPad.
struct SettingsView: View {
    @Environment(AppModel.self) private var model
    @Environment(ConnectModel.self) private var connect: ConnectModel?
    @Environment(\.dismiss) private var dismiss
    @Environment(\.showsLoadCount) private var showsLoadCount
    @State private var preferences: PreferencesModel?
    @State private var asksToSignOut = false

    var body: some View {
        @Bindable var model = model
        NavigationStack(path: $model.settingsPath) {
            Form {
                if let connect, let account = connect.openAccount {
                    accountSection(connect, account)
                }
                Section {
                    row(.look, Texts.appearance, "circle.lefthalf.filled")
                    row(.playback, Texts.playback, "play.circle")
                    row(.languages, Texts.languagesAndSubtitles, "captions.bubble")
                    row(.devices, Texts.devices, "iphone")
                    row(.statistics, Texts.statistics, "chart.bar")
                    row(.info, Texts.serverAndInfo, "server.rack")
                }
                if connect?.openAccount != nil {
                    Section {
                        Button(Texts.signOut, systemImage: "rectangle.portrait.and.arrow.right", role: .destructive) {
                            asksToSignOut = true
                        }
                        .accessibilityIdentifier("settings-sign-out")
                    }
                }
            }
            .navigationTitle(Texts.settings)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button(Texts.close, systemImage: "xmark") { dismiss() }
                        .accessibilityIdentifier("settings-close")
                }
            }
            .navigationDestination(for: SettingsRoute.self) { page($0) }
        }
        .overlay(alignment: .topLeading) { if showsLoadCount { ImageStatus() } }
        .alert(connect?.texts.signOutQuestion(device: connect?.deviceName ?? "") ?? "", isPresented: $asksToSignOut) {
            Button(Texts.signOut, role: .destructive) {
                guard let connect, let account = connect.openAccount else { return }
                dismiss()
                connect.signOut(account)
            }
            Button(Texts.cancel, role: .cancel) {}
        }
    }

    private func accountSection(_ connect: ConnectModel, _ account: Account) -> some View {
        Section {
            HStack(spacing: 14) {
                AccountAvatar(account: account, accounts: connect.store.accounts, size: 52)
                Text(verbatim: account.name).font(.title3.weight(.semibold))
            }
            Button(Texts.switchAccount, systemImage: "arrow.left.arrow.right") {
                dismiss()
                connect.switchAccount()
            }
        }
    }

    private func row(_ route: SettingsRoute, _ name: String, _ image: String) -> some View {
        NavigationLink(value: route) {
            Label(name, systemImage: image)
        }
        .accessibilityIdentifier("settings-\(route)")
    }

    @ViewBuilder private func page(_ route: SettingsRoute) -> some View {
        switch route {
        case .look: AppearancePage()
        case .playback: withPreferences { PlaybackSettingsPage(model: $0) }.navigationTitle(Texts.playback)
        case .languages: withPreferences { LanguageSettingsPage(model: $0) }.navigationTitle(Texts.languagesAndSubtitles)
        case .subtitleStyle: StoredSubtitleStylePage()
        case .devices: DevicesPage()
        case .statistics: StatisticsPage()
        case .info: ServerInfoPage(address: connect?.openAccount?.server.string)
        }
    }

    /// Playback and languages share the profile's choices, read once.
    private func withPreferences<Content: View>(@ViewBuilder _ content: @escaping (PreferencesModel) -> Content) -> some View {
        Group {
            if let preferences {
                content(preferences)
            } else {
                ProgressView()
            }
        }
        .task {
            if preferences == nil {
                let made = PreferencesModel(source: model.source.settings)
                made.onUnauthorized = { model.onUnauthorized() }
                preferences = made
            }
            await preferences?.loadIfNeeded()
        }
    }
}
