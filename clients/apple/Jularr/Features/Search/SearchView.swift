import SwiftUI
import UIKit

struct SearchView: View {
    @Environment(AppModel.self) private var model
    @Environment(\.horizontalSizeClass) private var sizeClass

    /// On an iPad held upright the system shrinks the field in the bar to a lone magnifier, so there it stands under
    /// the page's name.
    private static let fieldPlace: SearchFieldPlacement =
        UIDevice.current.userInterfaceIdiom == .pad ? .navigationBarDrawer(displayMode: .always) : .automatic

    /// There the page's name stays while one types; else the field jumps into the bar's right half.
    private static let whileTyping: SearchPresentationToolbarBehavior =
        UIDevice.current.userInterfaceIdiom == .pad ? .avoidHidingContent : .automatic

    var body: some View {
        let search = model.search
        ScrollView {
            LazyVStack(alignment: .leading, spacing: 16) {
                KindPicker(kind: Binding(get: { search.kind }, set: { search.setKind($0) }))
                switch search.phase {
                case .start: start
                case .suggesting: suggestions
                case .searching:
                    ProgressView().frame(maxWidth: .infinity).padding(.top, 48)
                case .results: results
                case .nothing:
                    EmptyPage(text: Texts.nothingFound, image: "magnifyingglass")
                case .failed(let error):
                    EmptyPage(text: error == .forbidden ? Texts.notAllowed : Texts.searchUnreachable, image: "wifi.exclamationmark",
                              action: Texts.tryAgain) { search.retry() }
                }
            }
            .padding(.vertical, 12)
        }
        .scrollDismissesKeyboard(.immediately)
        .navigationTitle(Texts.search)
        .accountMenu()
        .searchable(text: Binding(get: { search.query }, set: { search.type($0) }), placement: Self.fieldPlace,
                    prompt: Text(Texts.searchPrompt))
        .searchPresentationToolbarBehavior(Self.whileTyping)
        .onSubmit(of: .search) { search.submit() }
        .onChange(of: model.paths[.search]?.count ?? 0) { old, new in
            if new > old { search.record() }
        }
        // What is popular and the request states come with the start page.
        .task { await model.loadIfNeeded() }
        .task(id: covers.map(\.id)) { model.learn(about: covers) }
    }

    /// The titles whose covers are on the page.
    private var covers: [Title] {
        switch model.search.phase {
        case .start: model.popular(model.search.kind)
        case .results: model.search.results.all
        default: []
        }
    }

    /// Nothing typed: the last searches, then what is popular.
    @ViewBuilder private var start: some View {
        let recents = model.search.recents.texts
        let popular = model.popular(model.search.kind)
        if !recents.isEmpty {
            HStack {
                heading(Texts.recentSearches)
                Spacer()
                Button(Texts.clear) { model.search.clearRecents() }
                    .font(.subheadline)
                    .padding(.trailing, 20)
            }
            VStack(spacing: 0) {
                ForEach(recents, id: \.self) { recent($0) }
            }
        }
        if !popular.isEmpty {
            heading(Texts.popular)
            TitleGrid(titles: popular, place: .topTen)
        }
        if recents.isEmpty && popular.isEmpty {
            EmptyPage(text: Texts.searchPrompt, image: "magnifyingglass")
        }
    }

    private func recent(_ text: String) -> some View {
        HStack(spacing: 12) {
            Button { model.search.search(for: text) } label: {
                Label(text, systemImage: "clock")
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            Button(Texts.remove, systemImage: "xmark") { model.search.remove(recent: text) }
                .labelStyle(.iconOnly)
                .buttonStyle(.plain)
                .foregroundStyle(.secondary)
        }
        .frame(minHeight: 44)
        .padding(.horizontal, 20)
    }

    private var suggestions: some View {
        ForEach(model.search.suggestions) { SearchRow(title: model.shown($0)) }
    }

    @ViewBuilder private var results: some View {
        let found = model.search.results
        if !found.here.isEmpty {
            heading(Texts.inLibrary)
            TitleGrid(titles: found.here, place: .search)
        }
        if !found.missing.isEmpty {
            heading(Texts.notYetThere)
            TitleGrid(titles: found.missing, place: .search)
        }
        if found.next != nil {
            GridEnd(failed: model.search.moreFailed, turn: model.search.turn) { await model.search.loadMore() }
        }
        switch found.online {
        case .asking:
            ProgressView()
                .frame(maxWidth: .infinity)
                .accessibilityIdentifier("search-online")
        case .silent:
            Label(Texts.onlyOwn, systemImage: "wifi.slash")
                .font(.footnote)
                .foregroundStyle(.secondary)
                .padding(.horizontal, 20)
                .accessibilityIdentifier("search-only-own")
        case .answered: EmptyView()
        }
    }

    private func heading(_ text: String) -> some View {
        Text(text)
            .font(.title3.bold())
            .padding(.horizontal, 20)
            .accessibilityAddTraits(.isHeader)
    }
}

/// A suggestion: cover and text are two controls as on the cards.
private struct SearchRow: View {
    let title: Title
    @Environment(AppModel.self) private var model

    var body: some View {
        HStack(spacing: 12) {
            Button { model.tap(.cover, on: title) } label: {
                RemoteImage(url: title.posterURL)
                    .frame(width: 56, height: 84)
                    .clipShape(Theme.rowShape)
            }
            .buttonStyle(.plain)
            .accessibilityLabel("\(title.name), \(title.state == .available ? Texts.play : Texts.details)")
            Button { model.tap(.text, on: title) } label: {
                VStack(alignment: .leading, spacing: 2) {
                    Text(title.name).lineLimit(2)
                    Text(facts).font(.footnote).foregroundStyle(.secondary)
                }
                .multilineTextAlignment(.leading)
                .frame(maxWidth: .infinity, alignment: .leading)
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            // Nothing loads from here: a title that is not there opens its page.
            Button(title.state == .available ? Texts.play : Texts.details,
                   systemImage: title.state == .available ? "play.fill" : "icloud.and.arrow.down") {
                model.tap(.cover, on: title)
            }
            .labelStyle(.iconOnly)
            .buttonStyle(.glass)
            .buttonBorderShape(.circle)
        }
        .padding(.horizontal, 20)
        .contextMenu { TitleMenu(title: title, inContinueWatching: false) }
    }

    private var facts: String {
        let kind = switch title.kind {
        case .movie: Texts.oneMovie
        case .series: Texts.oneSeries
        case .anime: Texts.anime
        }
        return [kind, title.year.map(String.init), title.shortStateText].compactMap { $0 }.joined(separator: " · ")
    }
}
