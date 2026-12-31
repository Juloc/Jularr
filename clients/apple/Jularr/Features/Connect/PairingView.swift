import SwiftUI

struct PairingView: View {
    @Environment(ConnectModel.self) private var model
    @Environment(\.openURL) private var openURL

    var body: some View {
        SetupForm {
            SetupHeader(title: model.texts.pairTitle, subtitle: model.texts.pairHint)
            switch model.pairing {
            case .starting:
                Section {
                    HStack(spacing: 8) {
                        ProgressView()
                        Text(model.texts.gettingCode)
                    }
                    .frame(maxWidth: .infinity)
                    .listRowBackground(Color.clear)
                }
            case .waiting(let pairing):
                codeSection(pairing, isDimmed: false) { countdown(to: pairing.deadline) }
                SetupButton(title: model.texts.openBrowser) { openPairingPage(pairing.code) }
            case .expired(let pairing):
                codeSection(pairing, isDimmed: true) { ProblemText(text: model.texts.codeExpired) }
                SetupButton(title: model.texts.newCode) { model.newCode() }
            case .refused(let pairing):
                codeSection(pairing, isDimmed: true) { ProblemText(text: model.texts.codeRefused) }
                SetupButton(title: model.texts.newCode) { model.newCode() }
            case .failed(let problem):
                Section {
                    ProblemText(text: model.texts.message(for: problem))
                }
                SetupButton(title: model.texts.tryAgain, isProminent: false) { model.newCode() }
            }
        }
    }

    private func codeSection(_ pairing: Pairing, isDimmed: Bool, @ViewBuilder footer: () -> some View) -> some View {
        Section {
            Text(verbatim: pairing.code)
                .font(.system(.largeTitle, design: .rounded, weight: .bold))
                .monospacedDigit()
                .kerning(10)
                .foregroundStyle(isDimmed ? Color(.tertiaryLabel) : Color.primary)
                .frame(maxWidth: .infinity)
                .padding(.vertical, 14)
                .accessibilityLabel("\(model.texts.code) \(pairing.code.map { String($0) }.joined(separator: " "))")
                .accessibilityIdentifier("pairing-code")
        } footer: {
            footer()
                .frame(maxWidth: .infinity)
                .padding(.top, 6)
        }
    }

    private func countdown(to deadline: Date) -> some View {
        TimelineView(.periodic(from: .now, by: 5)) { context in
            HStack(spacing: 8) {
                ProgressView()
                Text(model.texts.validFor(minutes: max(1, Int((deadline.timeIntervalSince(context.date) / 60).rounded(.up)))))
            }
        }
    }

    /// The server's own pairing page with the code filled in; it signs in first if it has to.
    private func openPairingPage(_ code: String) {
        guard let server = model.server, let url = URL(string: "\(server.string)/settings/devices?code=\(code)") else { return }
        openURL(url)
    }
}
