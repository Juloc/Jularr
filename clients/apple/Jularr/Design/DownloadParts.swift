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
        .accessibilityValue("\(percent) %")
    }
}

extension View {
    /// The one round place in the middle of a cover.
    func onCover() -> some View {
        frame(width: 54, height: 54)
            .background(.regularMaterial, in: Circle())
            .frame(maxWidth: .infinity, maxHeight: .infinity)
    }

    /// Apple's gauge has one size; this shrinks it for cards and rows.
    func small() -> some View {
        scaleEffect(0.75).frame(width: 44, height: 44)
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
        case .requested:
            corner("clock", label: Texts.awaiting)
        case .notInLanguage(let language, _):
            corner("character.bubble", label: Texts.notIn(language))
        case .nowhere:
            corner("questionmark.circle", label: Texts.nowhere)
        case .searching:
            ProgressView()
                .onCover()
        case .downloading(let percent):
            if let percent {
                LoadRing(percent: percent)
                    .small()
                    .onCover()
            } else {
                ProgressView()
                    .onCover()
            }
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
    var requestable = true
    @Environment(AppModel.self) private var model

    var body: some View {
        switch title.state {
        case .available:
            prominent(title.resume == nil ? Texts.play : Texts.resume, symbol: "play.fill") { model.play(title) }
        case .missing:
            if requestable {
                prominent(Texts.load, symbol: "icloud.and.arrow.down") { Task { await model.load(title) } }
            } else {
                Label(Texts.missing, systemImage: "icloud.slash")
            }
        case .requested:
            HStack(spacing: 12) {
                Label(Texts.awaiting, systemImage: "clock")
                Spacer()
                cancelButton
            }
        case .searching:
            HStack(spacing: 12) {
                ProgressView()
                Text(Texts.searching)
                Spacer()
                cancelButton
            }
        case .downloading(let percent):
            HStack(spacing: 12) {
                if let percent {
                    ProgressView(value: Double(percent), total: 100) {
                        Text(Texts.loading)
                    } currentValueLabel: {
                        Text(verbatim: "\(percent) %")
                    }
                } else {
                    ProgressView()
                    Text(Texts.loading)
                    Spacer()
                }
                cancelButton
            }
        case .notInLanguage(let language, let offered):
            VStack(alignment: .leading, spacing: 10) {
                Label(Texts.notIn(language), systemImage: "character.bubble")
                Menu {
                    ForEach(offered, id: \.self) { code in
                        Button(Texts.loadIn(code)) { Task { await model.chooseLanguage(code, for: title) } }
                    }
                } label: {
                    Label(Texts.otherLanguage, systemImage: "globe").frame(maxWidth: .infinity)
                }
                .buttonStyle(.glass)
                .controlSize(.large)
            }
        case .nowhere:
            VStack(alignment: .leading, spacing: 10) {
                Label(Texts.nowhere, systemImage: "questionmark.circle")
                Button { Task { await model.notify(title) } } label: {
                    Label(Texts.notify, systemImage: "bell").frame(maxWidth: .infinity)
                }
                .buttonStyle(.glass)
                .controlSize(.large)
            }
        }
    }

    private func prominent(_ text: String, symbol: String, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Label(text, systemImage: symbol).foregroundStyle(Theme.onAccent).frame(maxWidth: .infinity)
        }
        .buttonStyle(.glassProminent)
        .tint(Theme.neutral)
        .controlSize(.large)
    }

    private var cancelButton: some View {
        Button(Texts.cancel, systemImage: "xmark") { Task { await model.cancelLoad(title) } }
            .labelStyle(.iconOnly)
            .buttonStyle(.glass)
            .buttonBorderShape(.circle)
            .controlSize(.large)
    }
}
