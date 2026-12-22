package de.juloc.jularr.tv.home

import de.juloc.jularr.tv.FEED_TRENDING
import de.juloc.jularr.tv.TvContentFilter

/** Turns what is known into the rows Home shows: same data and filters always give the same rows. */
internal object HomeRows {
    const val RECENT_COUNT = 20
    const val FOR_YOU_COUNT = 20
    const val TOP_TEN_COUNT = 10
    const val TOP_TEN_MIN = 5
    const val HERO_COUNT = 6
    const val HERO_FOR_YOU = 4

    fun build(data: HomeData, filter: TvContentFilter): List<HomeRow> {
        val layout = data.layout ?: return emptyList()
        val keep = Keep(filter)
        val library = data.library.filter(keep)
        val (movies, series) = library.partition { it.format.isMovie }
        val feeds = data.feeds.map { feed -> feed.copy(cards = feed.cards.filter(keep)) }.filter { filter.includes(it.format) }

        fun row(key: String, title: HomeTitle, style: HomeRowStyle, cards: List<HomeCard>, paged: Boolean = false) =
            HomeRow(key, title, style, cards, paged)

        val continueTitle: HomeTitle? = when (layout) {
            is HomeLayout.Server -> layout.rows.firstOrNull { it.kind == "continue" }?.let { HomeTitle.Server(it.title) }
            is HomeLayout.Shelves -> HomeTitle.Known(HomeTitle.Known.Kind.CONTINUE).takeIf { HomeLayout.SHELF_CONTINUE in layout.order }
        }
        val own = buildList {
            continueTitle?.let { add(row("v1-continue", it, HomeRowStyle.WIDE, data.continueItems.filter(keep))) }
            add(row("requested", HomeTitle.Known(HomeTitle.Known.Kind.REQUESTED), HomeRowStyle.POSTER, data.requested.filter(keep)))
            add(row("top-ten", HomeTitle.Known(HomeTitle.Known.Kind.TOP_TEN), HomeRowStyle.TOP_TEN, topTen(feeds).takeIf { it.size >= TOP_TEN_MIN }.orEmpty()))
            add(row("for-you", HomeTitle.Known(HomeTitle.Known.Kind.FOR_YOU), HomeRowStyle.POSTER, forYou(data.taste, keep)))
        }

        fun feedRow(feed: HomeFeed, title: HomeTitle) = row("discover:${feed.key}", title, HomeRowStyle.POSTER, feed.cards)
        val recent = row("recent", HomeTitle.Known(HomeTitle.Known.Kind.RECENT), HomeRowStyle.POSTER, library.take(RECENT_COUNT))
        val seriesRow = row("series", HomeTitle.Known(HomeTitle.Known.Kind.SERIES), HomeRowStyle.POSTER, series, paged = true)
        val moviesRow = row("movies", HomeTitle.Known(HomeTitle.Known.Kind.MOVIES), HomeRowStyle.POSTER, movies, paged = true)

        val rest = when (layout) {
            is HomeLayout.Server -> layout.rows.mapNotNull { server ->
                val title = HomeTitle.Server(server.title)
                when (server.kind) {
                    "recent" -> recent.copy(title = title)
                    "discover" -> feeds
                        .firstOrNull { it.scopeSlug == server.scopeSlug && it.feedTypeId == server.feedTypeId }
                        ?.let { feedRow(it, title) }
                    "series" -> seriesRow.copy(title = title)
                    "movies" -> moviesRow.copy(title = title)
                    else -> null
                }
            }
            is HomeLayout.Shelves -> buildList {
                layout.order.forEach { shelf ->
                    when (shelf) {
                        HomeLayout.SHELF_RECENT -> add(recent)
                        HomeLayout.SHELF_DISCOVER -> feeds.forEach { add(feedRow(it, HomeTitle.Feed(it.feedTypeId, it.format))) }
                    }
                }
                add(seriesRow)
                add(moviesRow)
            }
        }
        return (own + rest).filter { it.cards.isNotEmpty() }
    }

    /** The titles the hero turns through, or none while nothing is known: for-you titles first, then trending ones, without doubles. */
    fun heroes(data: HomeData, filter: TvContentFilter): List<HomeCard> {
        val keep = Keep(filter)
        val feeds = data.feeds.filter { filter.includes(it.format) }.map { feed -> feed.copy(cards = feed.cards.filter(keep)) }
        return pickHeroes(forYou(data.taste, keep), topTen(feeds))
    }

    /** Only titles with a backdrop and an overview fit; if none does, the first title there is stands alone. */
    fun pickHeroes(forYou: List<HomeCard>, trending: List<HomeCard>): List<HomeCard> {
        fun fits(card: HomeCard) = card.backdropUrl != null && !card.overview.isNullOrBlank()
        val mine = forYou.filter(::fits).take(HERO_FOR_YOU)
        val picked = (mine + trending.filter(::fits)).distinctBy { it.target }.take(HERO_COUNT)
        return picked.ifEmpty { (forYou + trending).take(1) }
    }

    /** Films and series of the trending lists in turn, without doubles. */
    fun topTen(feeds: List<HomeFeed>): List<HomeCard> {
        val trending = feeds.filter { it.feedTypeId == FEED_TRENDING }
        val (movies, others) = trending.partition { it.format.isMovie }
        return interleave(listOf(movies.flatMap { it.cards }, others.flatMap { it.cards }))
            .distinctBy { it.target }
            .take(TOP_TEN_COUNT)
    }

    fun forYou(taste: List<HomeTasteShelf>, keep: (HomeCard) -> Boolean): List<HomeCard> =
        interleave(taste.map { shelf -> shelf.cards.filter(keep) }).distinctBy { it.target }.take(FOR_YOU_COUNT)

    fun <T> interleave(lists: List<List<T>>): List<T> = buildList {
        val longest = lists.maxOfOrNull { it.size } ?: 0
        for (index in 0 until longest) lists.forEach { list -> list.getOrNull(index)?.let(::add) }
    }

    private class Keep(private val filter: TvContentFilter) : (HomeCard) -> Boolean {
        override fun invoke(card: HomeCard) = filter.includes(card.format)
    }
}
