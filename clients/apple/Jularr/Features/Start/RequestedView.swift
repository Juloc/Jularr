import SwiftUI

struct RequestedView: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        List(model.titles(model.requestedIDs + ["panem"])) { title in
            Button { model.tap(.text, on: title) } label: { row(title) }
                .buttonStyle(.plain)
                .swipeActions {
                    if title.state != .available {
                        Button(Texts.cancel, systemImage: "xmark", role: .destructive) { model.cancel(title) }
                    }
                }
                .contextMenu { TitleMenu(title: title, inContinueWatching: false) }
        }
        .navigationTitle(Texts.requested)
    }

    private func row(_ title: Title) -> some View {
        RequestRow(posterURL: title.posterURL, name: title.name, detail: title.stateText ?? Texts.ready) {
            switch title.state {
            case .searching: ProgressView()
            case .downloading(let percent): LoadRing(percent: percent).scaleEffect(0.75)
            case .available: Image(systemName: "play.circle").font(.title2).foregroundStyle(.tint)
            default: Image(systemName: "chevron.right").foregroundStyle(.tertiary)
            }
        }
    }
}

struct RequestRow<Trailing: View>: View {
    let posterURL: URL?
    let name: String
    let detail: String
    @ViewBuilder var trailing: Trailing

    var body: some View {
        HStack(spacing: 12) {
            RemoteImage(url: posterURL)
                .frame(width: 40, height: 60)
                .clipShape(RoundedRectangle(cornerRadius: 6, style: .continuous))
            VStack(alignment: .leading, spacing: 2) {
                Text(name).lineLimit(2)
                Text(detail).font(.footnote).foregroundStyle(.secondary)
            }
            Spacer()
            trailing
        }
        .contentShape(Rectangle())
    }
}
