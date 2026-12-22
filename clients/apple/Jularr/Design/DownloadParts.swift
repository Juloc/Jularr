import SwiftUI

/// The ring like in the App Store: Apple's capacity gauge with a stop square.
struct LoadRing: View {
    let percent: Int

    var body: some View {
        Gauge(value: Double(percent), in: 0...100) {
            Text(Texts.loading)
        } currentValueLabel: {
            Image(systemName: "stop.fill").font(.footnote)
        }
        .gaugeStyle(.accessoryCircularCapacity)
        .tint(Theme.accent)
        .accessibilityValue("\(percent) %")
    }
}

/// What lies on a cover while the title is not there.
struct CardStateBadge: View {
    let state: TitleState

    var body: some View {
        switch state {
        case .available:
            EmptyView()
        case .missing:
            corner("icloud.and.arrow.down", label: Texts.missing)
        case .notGerman:
            corner("character.bubble", label: Texts.notGerman)
        case .nowhere:
            corner("questionmark.circle", label: Texts.nowhere)
        case .searching:
            ProgressView()
                .controlSize(.large)
                .padding(12)
                .background(.regularMaterial, in: Circle())
                .frame(maxWidth: .infinity, maxHeight: .infinity)
        case .downloading(let percent):
            LoadRing(percent: percent)
                .padding(6)
                .background(.regularMaterial, in: Circle())
                .frame(maxWidth: .infinity, maxHeight: .infinity)
        }
    }

    private func corner(_ symbol: String, label: String) -> some View {
        Image(systemName: symbol)
            .font(.footnote.weight(.semibold))
            .frame(width: 30, height: 30)
            .background(.regularMaterial, in: Circle())
            .padding(6)
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topTrailing)
            .accessibilityLabel(label)
    }
}

/// The main button's place on a title page. At most one prominent button per page lives here.
struct MainAction: View {
    let title: Title
    @Environment(AppModel.self) private var model

    var body: some View {
        switch title.state {
        case .available:
            prominent(title.resume == nil ? Texts.play : Texts.resume, symbol: "play.fill") { model.playing = title }
        case .missing:
            prominent(Texts.load, symbol: "icloud.and.arrow.down") { model.load(title) }
        case .searching:
            HStack(spacing: 12) {
                ProgressView()
                Text(Texts.searching)
                Spacer()
                cancelButton
            }
        case .downloading(let percent):
            HStack(spacing: 12) {
                ProgressView(value: Double(percent), total: 100) {
                    Text(Texts.loading)
                } currentValueLabel: {
                    Text(verbatim: "\(percent) %")
                }
                cancelButton
            }
        case .notGerman:
            VStack(alignment: .leading, spacing: 10) {
                Label(Texts.notGerman, systemImage: "character.bubble")
                Menu {
                    Button(Texts.english) { model.load(title) }
                    Button(Texts.japanese) { model.load(title) }
                } label: {
                    Label(Texts.otherLanguage, systemImage: "globe").frame(maxWidth: .infinity)
                }
                .buttonStyle(.glass)
                .controlSize(.large)
            }
        case .nowhere:
            VStack(alignment: .leading, spacing: 10) {
                Label(Texts.nowhere, systemImage: "questionmark.circle")
                Button {} label: {
                    Label(Texts.notify, systemImage: "bell").frame(maxWidth: .infinity)
                }
                .buttonStyle(.glass)
                .controlSize(.large)
            }
        }
    }

    private func prominent(_ text: String, symbol: String, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Label(text, systemImage: symbol).frame(maxWidth: .infinity)
        }
        .buttonStyle(.glassProminent)
        .controlSize(.large)
    }

    private var cancelButton: some View {
        Button(Texts.cancel, systemImage: "xmark") { model.cancel(title) }
            .labelStyle(.iconOnly)
            .buttonStyle(.glass)
            .buttonBorderShape(.circle)
            .controlSize(.large)
    }
}
