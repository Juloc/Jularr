import SwiftUI

struct WatchlistView: View {
    enum Choice: Hashable { case all, here, requested, missing }

    @Environment(AppModel.self) private var model

    var body: some View {
        @Bindable var model = model
        TitleListPage(list: model.watchlist, titles: model.watchlistShown, unreachable: Texts.watchlistUnreachable,
                      place: model.watchlistView == .requested ? .favoriteRequests : .favorites) {
            Picker(Texts.filter, selection: $model.watchlistView) {
                Text(Texts.all).tag(Choice.all)
                Text(Texts.watchlistHere).tag(Choice.here)
                Text(Texts.requested).tag(Choice.requested)
                Text(Texts.watchlistMissing).tag(Choice.missing)
            }
            .pickerStyle(.segmented)
            .frame(maxWidth: 520)
            .padding(.horizontal, 20)
        } empty: {
            switch model.watchlistView {
            case .all: EmptyPage(text: Texts.watchlistEmpty, image: "heart")
            case .requested: EmptyPage(text: Texts.requestedEmpty, image: "icloud.and.arrow.down")
            case .here, .missing: EmptyPage(text: Texts.viewEmpty, image: "heart")
            }
        }
        .navigationTitle(Texts.watchlist)
        .accountMenu()
        // The request states of the titles come with the start page.
        .task { await model.loadIfNeeded() }
    }
}
