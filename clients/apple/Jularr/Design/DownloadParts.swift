import SwiftUI

/// What the ring shows for a title on its way.
enum RingState: Equatable {
    /// Turning without a value: searching, or loading with no percent from the server.
    case turning
    /// Filled clockwise, 0 to 1.
    case filling(Double)

    init?(_ state: TitleState) {
        switch state {
        case .searching: self = .turning
        case .downloading(let percent): self = percent.map { .filling(Double($0) / 100) } ?? .turning
        default: return nil
        }
    }
}

/// The one small ring of a running download, the same on the button, on a cover and in a list: a thin ring around a
/// small dot, both filled clockwise, white in the dark and black in the light.
struct DownloadRing: View {
    let state: RingState
    var size: CGFloat = 22

    var body: some View {
        Group {
            switch state {
            case .turning:
                // Turned by the clock, not by an endless animation: that one keeps the app from ever coming to rest,
                // which the UI tests wait for.
                TimelineView(.periodic(from: .now, by: 1.0 / 30)) { time in
                    disc(0.25).rotationEffect(.degrees(time.date.timeIntervalSinceReferenceDate
                        .truncatingRemainder(dividingBy: 1) * 360))
                }
            case .filling(let share):
                disc(share).animation(.easeOut(duration: 0.3), value: share)
            }
        }
        // The approved draft's shape: the ring an eighth of the width, the dot a little under a third.
        .mask {
            ZStack {
                Circle().strokeBorder(lineWidth: size / 8)
                Circle().frame(width: size * 0.31, height: size * 0.31)
            }
        }
        .frame(width: size, height: size)
        .accessibilityElement()
        .accessibilityLabel(label)
    }

    /// The whole disc, pale, with the part that is done on it; the mask cuts ring and dot out of it.
    private func disc(_ share: Double) -> some View {
        ZStack {
            Circle().fill(Color.primary.opacity(0.27))
            Pie(share: share).fill(Color.primary)
        }
    }

    private var label: String {
        switch state {
        case .turning: Texts.loading
        case .filling(let share): "\(Int((share * 100).rounded())) %"
        }
    }
}

/// The part of a disc from twelve o'clock on, clockwise.
private struct Pie: Shape {
    var share: Double

    var animatableData: Double {
        get { share }
        set { share = newValue }
    }

    func path(in rect: CGRect) -> Path {
        let centre = CGPoint(x: rect.midX, y: rect.midY)
        var path = Path()
        path.move(to: centre)
        // Screen coordinates grow downwards, so this "not clockwise" runs clockwise for the eye.
        path.addArc(center: centre, radius: min(rect.width, rect.height) / 2, startAngle: .degrees(-90),
                    endAngle: .degrees(-90 + 360 * share), clockwise: false)
        path.closeSubpath()
        return path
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
        case .searching, .downloading:
            if let ring = RingState(state) {
                // No plate; a soft edge in the other colour keeps the ring readable on any picture.
                DownloadRing(state: ring, size: 36)
                    .shadow(color: Color(uiColor: .systemBackground), radius: 3)
                    .shadow(color: Color(uiColor: .systemBackground).opacity(0.7), radius: 6)
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            }
        }
    }

    private func corner(_ symbol: String, label: String) -> some View {
        Image(systemName: symbol)
            .font(.footnote.weight(.semibold))
            .frame(width: 30, height: 30)
            .background(.regularMaterial, in: Circle())
            .padding(6)
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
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
            busy(Texts.awaiting) { Image(systemName: "clock") }
        case .searching:
            busy(Texts.searching) { DownloadRing(state: .turning) }
        case .downloading(let percent):
            busy(title.shortStateText ?? Texts.loading) {
                DownloadRing(state: percent.map { .filling(Double($0) / 100) } ?? .turning)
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

    /// The main button's shape and size while the title is on its way, with the way to give up beside it.
    private func busy(_ text: String, @ViewBuilder _ mark: () -> some View) -> some View {
        HStack(spacing: 12) {
            Button {} label: {
                HStack(spacing: 10) {
                    mark()
                    Text(text).monospacedDigit()
                }
                .frame(maxWidth: .infinity)
                .accessibilityElement(children: .combine)
                .accessibilityIdentifier("loading-state")
            }
            .buttonStyle(.glass)
            .controlSize(.large)
            // It only says where the title stands.
            .allowsHitTesting(false)
            cancelButton
        }
    }

    private var cancelButton: some View {
        Button(Texts.cancel, systemImage: "xmark") { Task { await model.cancelLoad(title) } }
            .labelStyle(.iconOnly)
            .buttonStyle(.glass)
            .buttonBorderShape(.circle)
            .controlSize(.large)
    }
}
