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

/// The main button of a page: the one prominent one, white in dark and black in light. Error states use clear glass.
struct SetupButton: View {
    let title: String
    var isBusy = false
    var isProminent = true
    let action: () -> Void

    var body: some View {
        Section {
            Group {
                if isProminent {
                    Button(action: action) { ProminentLabel(title: title, isBusy: isBusy) }
                        .buttonStyle(.glassProminent)
                        .tint(Theme.neutral)
                } else {
                    Button(action: action) { Text(title).frame(maxWidth: .infinity) }
                        .buttonStyle(.glass)
                }
            }
            .controlSize(.large)
            .listRowBackground(Color.clear)
            .listRowInsets(EdgeInsets())
        }
    }
}

/// Reads on the accent fill; a disabled button has no fill to read on.
private struct ProminentLabel: View {
    let title: String
    let isBusy: Bool
    @Environment(\.isEnabled) private var isEnabled

    var body: some View {
        HStack(spacing: 8) {
            // Small, so the button keeps its height; a large button would hand its size on to the spinner.
            if isBusy { ProgressView().controlSize(.small) }
            Text(title)
        }
        .foregroundStyle(isEnabled ? Theme.onAccent : Color.secondary)
        .frame(maxWidth: .infinity)
    }
}

struct ProblemText: View {
    let text: String

    var body: some View {
        Label(text, systemImage: "exclamationmark.triangle")
            .foregroundStyle(.red)
    }
}
