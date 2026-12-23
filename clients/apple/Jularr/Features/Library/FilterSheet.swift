import SwiftUI

/// Order and narrowing of the library; every choice works at once.
struct FilterSheet: View {
    @Environment(AppModel.self) private var model
    @Environment(\.dismiss) private var dismiss
    @State private var options = FilterOptions()

    var body: some View {
        NavigationStack {
            Form {
                Section(Texts.sort) {
                    Picker(Texts.sort, selection: binding(\.sort)) {
                        Text(Texts.sortAdded).tag(LibrarySort.added)
                        Text(Texts.sortTitle).tag(LibrarySort.title)
                        Text(Texts.sortYear).tag(LibrarySort.year)
                    }
                    .pickerStyle(.inline)
                    .labelsHidden()
                }
                Section(Texts.seenHeader) {
                    Picker(Texts.seenHeader, selection: binding(\.seen)) {
                        Text(Texts.seenAll).tag(SeenFilter.all)
                        Text(Texts.unwatched).tag(SeenFilter.unwatched)
                        Text(Texts.watched).tag(SeenFilter.watched)
                    }
                    .pickerStyle(.segmented)
                }
                Section {
                    Picker(Texts.genre, selection: binding(\.genre)) {
                        Text(Texts.anyGenre).tag(String?.none)
                        ForEach(genres, id: \.self) { Text(verbatim: $0).tag(String?.some($0)) }
                    }
                    Picker(Texts.audio, selection: binding(\.language)) {
                        Text(Texts.anyLanguage).tag(LanguageChoice?.none)
                        ForEach(languages, id: \.self) { Text(verbatim: Texts.languageName($0.code)).tag(LanguageChoice?.some($0)) }
                    }
                }
                if model.libraryFilter.isNarrowing {
                    Button(Texts.resetFilters) { model.setLibraryFilter(model.libraryFilter.cleared) }
                }
            }
            .navigationTitle(Texts.filterTitle)
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .confirmationAction) {
                    Button(Texts.done, systemImage: "checkmark") { dismiss() }
                }
            }
        }
        .presentationDetents([.large])
        // Without the server's lists the sheet still sorts.
        .task { options = (try? await model.source.libraryOptions(model.libraryFilter.kind)) ?? FilterOptions() }
    }

    /// The chosen value stays choosable while the lists are not there.
    private var genres: [String] {
        let chosen = model.libraryFilter.genre.map { options.genres.contains($0) ? [] : [$0] } ?? []
        return chosen + options.genres
    }

    private var languages: [LanguageChoice] {
        let chosen = model.libraryFilter.language.map { options.languages.contains($0) ? [] : [$0] } ?? []
        return chosen + options.languages
    }

    private func binding<Value: Sendable>(_ part: WritableKeyPath<LibraryFilter, Value> & Sendable) -> Binding<Value> {
        Binding(get: { model.libraryFilter[keyPath: part] }, set: {
            var next = model.libraryFilter
            next[keyPath: part] = $0
            model.setLibraryFilter(next)
        })
    }
}
