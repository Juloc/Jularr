import SwiftUI
import UIKit

struct ServerAddressView: View {
    @Environment(ConnectModel.self) private var model
    @Environment(\.openURL) private var openURL

    var body: some View {
        @Bindable var model = model
        let isConnecting = model.address == .connecting
        SetupForm {
            SetupHeader(showsMark: true, title: model.texts.connectTitle)
            Section {
                nearby.disabled(isConnecting)
            } header: {
                Text(model.texts.homeNetwork)
            }
            Section {
                TextField(model.texts.serverAddress, text: $model.input, prompt: Text(verbatim: "https://jularr.example.com"))
                    .keyboardType(.URL)
                    .textContentType(.URL)
                    .textInputAutocapitalization(.never)
                    .autocorrectionDisabled()
                    .submitLabel(.go)
                    .onSubmit { model.connect() }
                    .disabled(isConnecting)
                    .accessibilityIdentifier("server-address")
            } header: {
                Text(model.texts.serverAddress)
            } footer: {
                if case .failed(let problem) = model.address {
                    ProblemText(text: model.texts.message(for: problem))
                }
            }
            SetupButton(title: isConnecting ? model.texts.connecting : model.texts.next, isBusy: isConnecting) { model.connect() }
                .disabled(isConnecting || model.input.trimmingCharacters(in: .whitespaces).isEmpty)
        }
        .onAppear { model.addressPageAppeared() }
        .onDisappear { model.addressPageLeft() }
    }

    /// `Color.primary` and not the hierarchical style, which in a button follows its tint.
    @ViewBuilder private var nearby: some View {
        switch model.nearby {
        case .searching:
            HStack(spacing: 10) {
                ProgressView()
                Text(model.texts.searching).foregroundStyle(.secondary)
            }
        case .found(let servers):
            ForEach(servers) { server in
                Button { model.connect(to: server) } label: {
                    HStack {
                        VStack(alignment: .leading, spacing: 2) {
                            Text(verbatim: server.name).foregroundStyle(Color.primary)
                            Text(verbatim: (server.publicAddress ?? server.origin).display)
                                .font(.footnote)
                                .foregroundStyle(Color.secondary)
                                .lineLimit(1)
                                .truncationMode(.middle)
                                .contentTransition(.opacity)
                                .animation(.default, value: server.publicAddress)
                        }
                        Spacer()
                        Image(systemName: "chevron.forward")
                            .font(.footnote.weight(.semibold))
                            .foregroundStyle(Color(.tertiaryLabel))
                            .accessibilityHidden(true)
                    }
                    .contentShape(Rectangle())
                }
            }
        case .nothing:
            Text(model.texts.noneFound).foregroundStyle(.secondary)
            row(model.texts.searchAgain) { model.searchAgain() }
        case .denied:
            Text(model.texts.searchDenied).foregroundStyle(.secondary)
            row(model.texts.openSettings) {
                if let settings = URL(string: UIApplication.openSettingsURLString) { openURL(settings) }
            }
        }
    }

    private func row(_ title: String, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Text(title)
                .foregroundStyle(Color.primary)
                .frame(maxWidth: .infinity, minHeight: 44, alignment: .leading)
                .contentShape(Rectangle())
        }
    }
}
