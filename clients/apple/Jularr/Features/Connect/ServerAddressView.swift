import SwiftUI

struct ServerAddressView: View {
    @Environment(ConnectModel.self) private var model

    var body: some View {
        @Bindable var model = model
        let isConnecting = model.address == .connecting
        SetupForm {
            SetupHeader(showsMark: true, title: model.texts.connectTitle)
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
    }
}
