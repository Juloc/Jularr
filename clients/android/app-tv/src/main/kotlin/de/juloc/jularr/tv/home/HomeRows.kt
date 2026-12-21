package de.juloc.jularr.tv.home

import de.juloc.jularr.tv.FEED_TRENDING
import de.juloc.jularr.tv.TvContentFilter

/** Turns what is known into the rows Home shows: same data and filters always give the same rows. */
internal object HomeRows {
    const val RECENT_COUNT = 20
    const val FOR_YOU_COUNT = 20
    const val TOP_TEN_COUNT = 10
    const val TOP_TEN_MIN = 5
    const val HERO_POOL = 5
    private const val MS_PER_DAY = 86_400_000L

    fun build(data: HomeData, filter: TvContentFilter, libraryOnly: Boolean): List<HomeRow> {
        val layout = data.layout ?: return emptyList()
        val keep = Keep(filter, libraryOnly)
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

    /** The title for the top of Home, or null while nothing is known; [dayMillis] is any time of the day it is chosen for. */
    fun hero(data: HomeData, filter: TvContentFilter, libraryOnly: Boolean, dayMillis: Long): HomeHero? {
        val keep = Keep(filter, libraryOnly)
        val feeds = data.feeds.filter { filter.includes(it.format) }.map { feed -> feed.copy(cards = feed.cards.filter(keep)) }
        return pickHero(forYou(data.taste, keep), topTen(feeds), dayMillis / MS_PER_DAY)
    }

    /** The first fitting "for you" title in the library, varied by [day] among the first few; else the first of those, else the first trending one. */
    fun pickHero(forYou: List<HomeCard>, trending: List<HomeCard>, day: Long): HomeHero? {
        val fitting = forYou.filter { it.inLibrary && it.backdropUrl != null && !it.overview.isNullOrBlank() }.take(HERO_POOL)
        if (fitting.isNotEmpty()) return HomeHero(fitting[Math.floorMod(day, fitting.size.toLong()).toInt()], HomeHeroLabel.FOR_YOU_IN_LIBRARY)
        forYou.firstOrNull()?.let { return HomeHero(it, HomeHeroLabel.FOR_YOU) }
        return trending.firstOrNull()?.let { HomeHero(it, HomeHeroLabel.TRENDING) }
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

    private class Keep(private val filter: TvContentFilter, private val libraryOnly: Boolean) : (HomeCard) -> Boolean {
        override fun invoke(card: HomeCard) = filter.includes(card.format) && (!libraryOnly || card.inLibrary)
    }
}
