package de.juloc.jularr.tv.home

import androidx.compose.runtime.Immutable
import de.juloc.jularr.tv.TvContentFilter
import de.juloc.jularr.tv.TvV1LegacyUiModels

internal enum class HomeFormat {
    SERIES, ANIME, MOVIE, ANIME_MOVIE;

    companion object {
        fun of(mediaTypeId: Int, mediaSubtypeId: Int?): HomeFormat = when {
            mediaTypeId == TvV1LegacyUiModels.MOVIE && mediaSubtypeId == TvV1LegacyUiModels.ANIME -> ANIME_MOVIE
            mediaTypeId == TvV1LegacyUiModels.MOVIE -> MOVIE
            mediaSubtypeId == TvV1LegacyUiModels.ANIME -> ANIME
            else -> SERIES
        }
    }

    val isMovie: Boolean get() = this == MOVIE || this == ANIME_MOVIE
}

internal fun TvContentFilter.includes(format: HomeFormat): Boolean = includes(format.name)

/** One short line under the title in the spotlight; the words come from resources when it is shown. */
internal sealed interface HomeFact {
    data class Text(val value: String) : HomeFact
    data class Season(val number: String) : HomeFact
    data class Episode(val number: String) : HomeFact
    data class MinutesLeft(val minutes: Long) : HomeFact
    data object InLibrary : HomeFact
}

internal sealed interface HomeTitle {
    data class Server(val text: String) : HomeTitle
    data class Known(val kind: Kind) : HomeTitle {
        enum class Kind { CONTINUE, SERIES, MOVIES, RECENT }
    }
    data class Feed(val ranking: Int, val format: HomeFormat) : HomeTitle
}

/** What opens when a card is chosen. A Work id is never a media asset id. */
internal sealed interface HomeTarget {
    data class Work(val workId: Long, val seasonNumber: Int? = null) : HomeTarget
    data class Resume(val workId: Long, val mediaAssetId: Long, val title: String) : HomeTarget
}

@Immutable
internal data class HomeSpotlight(
    val title: String,
    val imageUrl: String?,
    val facts: List<HomeFact>,
    val overview: String?,
)

@Immutable
internal data class HomeCard(
    val key: String,
    val title: String,
    val imageUrl: String?,
    val format: HomeFormat,
    val spotlight: HomeSpotlight,
    val target: HomeTarget,
    val progress: Float? = null,
)

@Immutable
internal data class HomeRow(
    val key: String,
    val title: HomeTitle,
    val wide: Boolean,
    val cards: List<HomeCard>,
    val paged: Boolean = false,
)

internal data class HomeServerRow(val kind: String, val title: String, val scopeSlug: String?, val feedTypeId: Int?)

/** Which rows exist and in what order: the server's own, or the three shelves an older server knows. */
internal sealed interface HomeLayout {
    data class Server(val rows: List<HomeServerRow>) : HomeLayout
    data class Shelves(val order: List<Int>) : HomeLayout

    val wantsFeeds: Boolean
        get() = when (this) {
            is Server -> rows.any { it.kind == "discover" }
            is Shelves -> SHELF_DISCOVER in order
        }

    companion object {
        const val SHELF_CONTINUE = 1
        const val SHELF_RECENT = 4
        const val SHELF_DISCOVER = 5
        val DefaultShelves = Shelves(listOf(SHELF_CONTINUE, SHELF_RECENT, SHELF_DISCOVER))
    }
}

@Immutable
internal data class HomeFeed(
    val key: String,
    val scopeSlug: String,
    val feedTypeId: Int,
    val format: HomeFormat,
    val cards: List<HomeCard>,
)

/** Everything Home is built from. Nothing shows before [layout] is known, so rows never appear above rows already shown. */
@Immutable
internal data class HomeData(
    val layout: HomeLayout? = null,
    val library: List<HomeCard> = emptyList(),
    val continueItems: List<HomeCard> = emptyList(),
    val feeds: List<HomeFeed> = emptyList(),
) {
    /**
     * A partial answer only adds or replaces feeds by key; only the final answer drops feeds the server no longer has.
     * A feed whose provider did not answer ([failed]) stays as it was known.
     */
    fun withFeeds(incoming: List<HomeFeed>, final: Boolean, failed: Set<String> = emptySet()): HomeData {
        if (final) return copy(feeds = incoming + feeds.filter { old -> old.key in failed && incoming.none { it.key == old.key } })
        val byKey = incoming.associateBy { it.key }
        val known = feeds.map { byKey[it.key] ?: it }
        return copy(feeds = known + incoming.filter { new -> feeds.none { it.key == new.key } })
    }
}

internal sealed interface HomeError {
    data object Unauthorized : HomeError
    data object NotAllowed : HomeError
    data class Api(val code: String, val status: Int, val more: Boolean = false) : HomeError
    data class Other(val message: String?, val more: Boolean = false) : HomeError
}

@Immutable
internal data class HomeUiState(
    val filter: TvContentFilter = TvContentFilter.ALL,
    val rows: List<HomeRow> = emptyList(),
    val loading: Boolean = true,
    val libraryEmpty: Boolean = true,
    val canLoadMore: Boolean = false,
    val error: HomeError? = null,
)
