import SwiftUI

struct LibraryView: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        @Bindable var model = model
        let filter = model.libraryFilter
        TitleListPage(list: model.library, titles: model.library.titles, unreachable: Texts.libraryUnreachable,
                      place: .library) {
            KindPicker(kind: Binding(get: { filter.kind }, set: { model.setLibraryFilter(filter.with(kind: $0)) }))
            chips(filter)
        } empty: {
            if filter.isNarrowing {
                EmptyPage(text: Texts.nothingForFilter, image: "line.3.horizontal.decrease", action: Texts.resetFilters) {
                    model.setLibraryFilter(filter.cleared)
                }
            } else {
                EmptyPage(text: Texts.nothingThere, image: "books.vertical")
            }
        }
        .navigationTitle(Texts.library)
        .toolbar {
            ToolbarItem(placement: .topBarTrailing) {
                Button(Texts.filterTitle, systemImage: "line.3.horizontal.decrease") { model.showsFilter = true }
            }
        }
        .accountMenu()
        .sheet(isPresented: $model.showsFilter) { FilterSheet() }
    }

    /// What narrows the list besides the type, each gone with one tap.
    @ViewBuilder private func chips(_ filter: LibraryFilter) -> some View {
        if filter.genre != nil || filter.language != nil || filter.seen != .all {
            ScrollView(.horizontal) {
                HStack(spacing: 8) {
                    if let genre = filter.genre {
                        chip(genre) { $0.genre = nil }
                    }
                    if filter.seen != .all {
                        chip(filter.seen == .watched ? Texts.watched : Texts.unwatched) { $0.seen = .all }
                    }
                    if let language = filter.language {
                        chip(Texts.languageName(language.code)) { $0.language = nil }
                    }
                }
                .padding(.horizontal, 20)
            }
            .scrollIndicators(.hidden)
            .scrollClipDisabled()
        }
    }

    private func chip(_ name: String, remove: @escaping (inout LibraryFilter) -> Void) -> some View {
        Button {
            var next = model.libraryFilter
            remove(&next)
            model.setLibraryFilter(next)
        } label: {
            HStack(spacing: 6) {
                Text(name)
                Image(systemName: "xmark").font(.caption2.weight(.bold))
            }
        }
        .buttonStyle(.glass)
        .accessibilityLabel(Texts.removeFilter(name))
    }
}
