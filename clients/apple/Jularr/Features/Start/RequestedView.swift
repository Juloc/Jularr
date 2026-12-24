import SwiftUI

struct RequestedView: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        List(model.requestedList) { title in
            Button { model.tap(.text, on: title) } label: { row(title) }
                .buttonStyle(.plain)
                .swipeActions {
                    if title.state != .available {
                        Button(Texts.cancel, systemImage: "xmark", role: .destructive) { Task { await model.cancelLoad(title) } }
                    }
                }
                .contextMenu { TitleMenu(title: title, inContinueWatching: false) }
        }
        .navigationTitle(Texts.requested)
    }

    private func row(_ title: Title) -> some View {
        RequestRow(posterURL: title.posterURL, name: title.name,
                   detail: title.state == .available ? Texts.ready : title.progressText ?? title.yearAndKind) {
            switch title.state {
            case .searching, .downloading:
                if let ring = RingState(title.state) { DownloadRing(state: ring, size: 24) }
            case .requested: Image(systemName: "clock").foregroundStyle(.secondary)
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
                .clipShape(Theme.rowShape)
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
