import SwiftUI

struct ServerInfoPage: View {
    let address: String?

    var body: some View {
        Form {
            if let address {
                Section {
                    LabeledContent(Texts.serverLabel) {
                        Text(verbatim: address).textSelection(.enabled)
                    }
                }
            }
            Section {
                LabeledContent(Texts.appVersion, value: Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "")
            }
        }
        .navigationTitle(Texts.serverAndInfo)
    }
}
