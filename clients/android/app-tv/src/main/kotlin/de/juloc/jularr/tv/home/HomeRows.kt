package de.juloc.jularr.tv.home

import de.juloc.jularr.tv.TvContentFilter

/** Turns what is known into the rows Home shows: same data and filter always give the same rows. */
internal object HomeRows {
    const val RECENT_COUNT = 20

    fun build(data: HomeData, filter: TvContentFilter): List<HomeRow> {
        val layout = data.layout ?: return emptyList()
        val library = data.library.filter { filter.includes(it.format) }
        val (movies, series) = library.partition { it.format.isMovie }
        val feeds = data.feeds.filter { filter.includes(it.format) }
        val continueCards = data.continueItems.filter { filter.includes(it.format) }

        fun continueRow(title: HomeTitle) =
            HomeRow("v1-continue", title, wide = true, cards = continueCards)
        fun recentRow(title: HomeTitle) =
            HomeRow("recent", title, wide = false, cards = library.take(RECENT_COUNT))
        fun feedRow(feed: HomeFeed, title: HomeTitle) =
            HomeRow("discover:${feed.key}", title, wide = false, cards = feed.cards)
        fun seriesRow(title: HomeTitle) = HomeRow("series", title, wide = false, cards = series, paged = true)
        fun moviesRow(title: HomeTitle) = HomeRow("movies", title, wide = false, cards = movies, paged = true)

        val rows = when (layout) {
            is HomeLayout.Server -> layout.rows.mapNotNull { row ->
                val title = HomeTitle.Server(row.title)
                when (row.kind) {
                    "continue" -> continueRow(title)
                    "recent" -> recentRow(title)
                    "discover" -> feeds
                        .firstOrNull { it.scopeSlug == row.scopeSlug && it.feedTypeId == row.feedTypeId }
                        ?.let { feedRow(it, title) }
                    "series" -> seriesRow(title)
                    "movies" -> moviesRow(title)
                    else -> null
                }
            }
            is HomeLayout.Shelves -> buildList {
                layout.order.forEach { shelf ->
                    when (shelf) {
                        HomeLayout.SHELF_CONTINUE -> add(continueRow(HomeTitle.Known(HomeTitle.Known.Kind.CONTINUE)))
                        HomeLayout.SHELF_RECENT -> add(recentRow(HomeTitle.Known(HomeTitle.Known.Kind.RECENT)))
                        HomeLayout.SHELF_DISCOVER -> feeds.forEach { add(feedRow(it, HomeTitle.Feed(it.feedTypeId, it.format))) }
                    }
                }
                add(seriesRow(HomeTitle.Known(HomeTitle.Known.Kind.SERIES)))
                add(moviesRow(HomeTitle.Known(HomeTitle.Known.Kind.MOVIES)))
            }
        }
        return rows.filter { it.cards.isNotEmpty() }
    }
}
