package de.juloc.jularr.core.app.home

import de.juloc.jularr.core.app.media.ContentFilter
import de.juloc.jularr.core.app.media.includes

/** Turns what is known into the rows Home shows: same data and filters always give the same rows. */
object HomeRows {
    const val FEED_TRENDING = 1
    const val RECENT_COUNT = 20
    const val FOR_YOU_COUNT = 20
    const val TOP_TEN_COUNT = 10
    const val TOP_TEN_MIN = 5
    const val HERO_COUNT = 6
    const val HERO_FOR_YOU = 4

    fun build(data: HomeData, filter: ContentFilter): List<HomeRow> {
        val layout = data.layout ?: return emptyList()
        val keep = { card: HomeCard -> filter.includes(card.format) }
        val library = data.library.filter(keep)
        val (movies, series) = library.partition { it.format.isMovie }
        val feeds = data.feeds.map { feed -> feed.copy(cards = feed.cards.filter(keep)) }.filter { filter.includes(it.format) }
        fun known(kind: HomeTitle.Known.Kind) = HomeTitle.Known(kind)
        fun titleOf(row: HomeServerRow, kind: HomeTitle.Known.Kind) = row.title?.let(HomeTitle::Server) ?: known(kind)

        val own = buildList {
            layout.rows.firstOrNull { it.kind == "continue" }?.let {
                add(HomeRow("continue", titleOf(it, HomeTitle.Known.Kind.CONTINUE), HomeRowStyle.WIDE, data.continueItems.filter(keep)))
            }
            add(HomeRow("requested", known(HomeTitle.Known.Kind.REQUESTED), HomeRowStyle.POSTER, data.requested.filter(keep)))
            add(HomeRow("top-ten", known(HomeTitle.Known.Kind.TOP_TEN), HomeRowStyle.TOP_TEN, topTen(feeds).takeIf { it.size >= TOP_TEN_MIN }.orEmpty()))
            add(HomeRow("for-you", known(HomeTitle.Known.Kind.FOR_YOU), HomeRowStyle.POSTER, forYou(data.taste, keep)))
        }
        val rest = layout.rows.mapNotNull { row ->
            when (row.kind) {
                "recent" -> HomeRow("recent", titleOf(row, HomeTitle.Known.Kind.RECENT), HomeRowStyle.POSTER, library.take(RECENT_COUNT))
                "series" -> HomeRow("series", titleOf(row, HomeTitle.Known.Kind.SERIES), HomeRowStyle.POSTER, series, paged = true)
                "movies" -> HomeRow("movies", titleOf(row, HomeTitle.Known.Kind.MOVIES), HomeRowStyle.POSTER, movies, paged = true)
                "discover" -> feeds.firstOrNull { it.scopeSlug == row.scopeSlug && it.feedTypeId == row.feedTypeId }?.let {
                    HomeRow("discover:${it.key}", HomeTitle.Server(row.title.orEmpty()), HomeRowStyle.POSTER, it.cards)
                }
                else -> null
            }
        }
        return (own + rest).filter { it.cards.isNotEmpty() }
    }

    /** The titles the hero turns through: for-you titles first, then trending ones, without doubles. */
    fun heroes(data: HomeData, filter: ContentFilter): List<HomeCard> {
        val keep = { card: HomeCard -> filter.includes(card.format) }
        val feeds = data.feeds.filter { filter.includes(it.format) }.map { feed -> feed.copy(cards = feed.cards.filter(keep)) }
        return pickHeroes(forYou(data.taste, keep), topTen(feeds))
    }

    /** Heroes chosen before stay, so the page never jumps under a finger; only their marks and requests follow. */
    fun keepHeroes(chosen: List<HomeCard>, data: HomeData): List<HomeCard> {
        val mark = data.marker()
        return chosen.map { mark(it).withRequest(data.requested) }
    }

    /** Only titles with a backdrop and an overview fit; if none does, the first title there is stands alone. */
    fun pickHeroes(forYou: List<HomeCard>, trending: List<HomeCard>): List<HomeCard> {
        fun fits(card: HomeCard) = card.backdropUrl != null && !card.overview.isNullOrBlank()
        val mine = forYou.filter(::fits).take(HERO_FOR_YOU)
        val picked = (mine + trending.filter(::fits)).distinctBy { it.workId }.take(HERO_COUNT)
        return picked.ifEmpty { (forYou + trending).take(1) }
    }

    /** Films and series of the trending lists in turn, without doubles. */
    fun topTen(feeds: List<HomeFeed>): List<HomeCard> {
        val (movies, others) = feeds.filter { it.feedTypeId == FEED_TRENDING }.partition { it.format.isMovie }
        return interleave(listOf(movies.flatMap { it.cards }, others.flatMap { it.cards }))
            .distinctBy { it.workId }
            .take(TOP_TEN_COUNT)
    }

    fun forYou(taste: List<HomeTasteShelf>, keep: (HomeCard) -> Boolean): List<HomeCard> =
        interleave(taste.map { shelf -> shelf.cards.filter(keep) }).distinctBy { it.workId }.take(FOR_YOU_COUNT)

    fun <T> interleave(lists: List<List<T>>): List<T> = buildList {
        val longest = lists.maxOfOrNull { it.size } ?: 0
        for (index in 0 until longest) lists.forEach { list -> list.getOrNull(index)?.let(::add) }
    }
}
