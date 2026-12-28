import SwiftUI

/// The account's sign-ins. Another one can be signed out, after asking.
struct DevicesPage: View {
    @Environment(AppModel.self) private var model
    @State private var sessions: [DeviceSession]?
    @State private var failure: APIError?
    @State private var asked: DeviceSession?
    @State private var notice: String?

    var body: some View {
        Group {
            if let sessions {
                list(sessions)
            } else if let failure {
                EmptyPage(text: failure == .forbidden ? Texts.notAllowed : Texts.devicesUnreachable, image: "wifi.exclamationmark",
                          action: Texts.tryAgain) { Task { await load() } }
            } else {
                ProgressView()
            }
        }
        .navigationTitle(Texts.devices)
        .task { await load() }
        .alert(asked.map { Texts.signOutDevice(name($0)) } ?? "",
               isPresented: Binding(get: { asked != nil }, set: { if !$0 { asked = nil } }), presenting: asked) { session in
            Button(Texts.signOut, role: .destructive) { Task { await end(session) } }
                .accessibilityIdentifier("session-end-confirm")
            Button(Texts.cancel, role: .cancel) {}
        }
        .alert(notice ?? "", isPresented: Binding(get: { notice != nil }, set: { if !$0 { notice = nil } })) {
            Button(Texts.ok, role: .cancel) {}
        }
    }

    private func list(_ sessions: [DeviceSession]) -> some View {
        Form {
            if let current = sessions.first(where: \.isCurrent) {
                Section {
                    row(current, detail: Texts.thisDevice)
                }
            }
            Section(Texts.otherDevices) {
                let others = sessions.others
                if others.isEmpty {
                    Text(Texts.noOtherDevices).foregroundStyle(.secondary)
                }
                ForEach(others) { session in
                    HStack {
                        row(session, detail: Texts.signedInSince(session.createdAt))
                        Spacer()
                        Button(Texts.signOut, role: .destructive) { asked = session }
                            .buttonStyle(.borderless)
                            .accessibilityIdentifier("session-end-\(session.id)")
                    }
                    .swipeActions {
                        Button(Texts.signOut, role: .destructive) { asked = session }
                    }
                }
            }
        }
        .refreshable { await load() }
    }

    private func row(_ session: DeviceSession, detail: String) -> some View {
        Label {
            VStack(alignment: .leading, spacing: 2) {
                Text(verbatim: name(session))
                Text(verbatim: detail).font(.footnote).foregroundStyle(.secondary)
            }
        } icon: {
            Image(systemName: image(session))
        }
    }

    private func name(_ session: DeviceSession) -> String {
        session.deviceName ?? session.platform ?? Texts.browser
    }

    private func image(_ session: DeviceSession) -> String {
        switch session.platform {
        case "AndroidTV"?: "tv"
        case nil: "globe"
        case "iOS"?: session.deviceName?.hasPrefix("iPad") == true ? "ipad" : "iphone"
        default: "iphone"
        }
    }

    private func load() async {
        failure = nil
        do {
            sessions = try await model.source.settings.sessions()
        } catch is CancellationError {
        } catch {
            let error = error as? APIError ?? .invalidResponse
            if error == .unauthorized { model.onUnauthorized() }
            failure = error
        }
    }

    private func end(_ session: DeviceSession) async {
        do {
            try await model.source.settings.endSession(session.id)
            await load()
        } catch is CancellationError {
        } catch {
            if error as? APIError == .unauthorized { return model.onUnauthorized() }
            notice = Texts.actionFailed
        }
    }
}
