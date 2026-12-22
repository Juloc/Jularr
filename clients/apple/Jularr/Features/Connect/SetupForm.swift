import SwiftUI

/// The system's grouped form, kept narrow and a little below the top: the frame of the connect pages.
struct SetupForm<Content: View>: View {
    @ViewBuilder var content: Content

    var body: some View {
        GeometryReader { proxy in
            Form { content }
                .scrollContentBackground(.hidden)
                .scrollDismissesKeyboard(.interactively)
                .contentMargins(.top, proxy.size.height * 0.06, for: .scrollContent)
                .frame(maxWidth: 560)
                .frame(maxWidth: .infinity)
        }
        .background(Color(.systemGroupedBackground))
        .navigationBarTitleDisplayMode(.inline)
    }
}

struct SetupHeader: View {
    var showsMark = false
    let title: String
    var subtitle: String?

    var body: some View {
        Section {
            VStack(spacing: 14) {
                if showsMark {
                    Image("JularrMark")
                        .resizable()
                        .scaledToFit()
                        .frame(height: 96)
                        .foregroundStyle(Color(red: 0x8B / 255, green: 0x7B / 255, blue: 0xFF / 255))
                        .accessibilityHidden(true)
                }
                Text(title)
                    .font(.largeTitle.bold())
                    .accessibilityAddTraits(.isHeader)
                if let subtitle {
                    Text(subtitle).foregroundStyle(.secondary)
                }
            }
            .multilineTextAlignment(.center)
            .frame(maxWidth: .infinity)
            .listRowBackground(Color.clear)
        }
    }
}

/// The one prominent button of a page.
struct SetupButton: View {
    let title: String
    var isBusy = false
    let action: () -> Void

    var body: some View {
        Section {
            Button(action: action) {
                HStack(spacing: 8) {
                    if isBusy { ProgressView() }
                    Text(title)
                }
                .frame(maxWidth: .infinity)
            }
            .buttonStyle(.glassProminent)
            .controlSize(.large)
            .listRowBackground(Color.clear)
            .listRowInsets(EdgeInsets())
        }
    }
}

struct ProblemText: View {
    let text: String

    var body: some View {
        Label(text, systemImage: "exclamationmark.triangle")
            .foregroundStyle(.red)
    }
}
