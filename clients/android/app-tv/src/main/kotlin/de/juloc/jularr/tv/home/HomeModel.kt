package de.juloc.jularr.tv.home

import androidx.compose.runtime.Immutable
import de.juloc.jularr.tv.TvCardMark
import de.juloc.jularr.tv.TvContentFilter
import de.juloc.jularr.tv.TvLanguages
import de.juloc.jularr.tv.TvV1LegacyUiModels
import de.juloc.jularr.tv.request.TvRequest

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

internal sealed interface HomeTitle {
    data class Server(val text: String) : HomeTitle
    data class Known(val kind: Kind) : HomeTitle {
        enum class Kind { CONTINUE, REQUESTED, SERIES, MOVIES, RECENT, TOP_TEN, FOR_YOU }
    }
    data class Feed(val ranking: Int, val format: HomeFormat) : HomeTitle
}

/** What opens when a card is chosen. A Work id is never a media asset id. */
internal sealed interface HomeTarget {
    data class Work(val workId: Long, val seasonNumber: Int? = null) : HomeTarget
    data class Resume(val workId: Long, val mediaAssetId: Long, val title: String) : HomeTarget
}

/** Where a viewer stopped, for the line under a continue card; the words come from resources when it is shown. */
@Immutable
internal data class HomeResume(val season: String?, val episode: String?, val minutesLeft: Long?)

@Immutable
internal data class HomeCard(
    val key: String,
    val title: String,
    val imageUrl: String?,
    val backdropUrl: String?,
    val overview: String?,
    val year: Int?,
    val rating: Double?,
    val format: HomeFormat,
    val inLibrary: Boolean,
    val target: HomeTarget,
    val progress: Float? = null,
    val resume: HomeResume? = null,
    val audioLanguages: List<String> = emptyList(),
    val subtitleLanguages: List<String> = emptyList(),
    /** Derived from the languages and the viewer's preference whenever Home is built; never stored. */
    val mark: TvCardMark = TvCardMark.None,
    /** The profile's request for a title that was asked for. */
    val request: TvRequest? = null,
)

internal enum class HomeRowStyle { WIDE, POSTER, TOP_TEN }

@Immutable
internal data class HomeRow(
    val key: String,
    val title: HomeTitle,
    val style: HomeRowStyle,
    val cards: List<HomeCard>,
    val paged: Boolean = false,
)

internal data class HomeServerRow(val kind: String, val title: String, val scopeSlug: String?, val feedTypeId: Int?)

/** Which rows exist and in what order: the server's own, or the three shelves an older server knows. */
internal sealed interface HomeLayout {
    data class Server(val rows: List<HomeServerRow>) : HomeLayout
    data class Shelves(val order: List<Int>) : HomeLayout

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

/** One type's part of the profile's own "for you" row. */
@Immutable
internal data class HomeTasteShelf(val scopeSlug: String, val cards: List<HomeCard>)

/** Everything Home is built from. Nothing shows before [layout] is known, so rows never appear above rows already shown. */
@Immutable
internal data class HomeData(
    val layout: HomeLayout? = null,
    val library: List<HomeCard> = emptyList(),
    val continueItems: List<HomeCard> = emptyList(),
    val feeds: List<HomeFeed> = emptyList(),
    val taste: List<HomeTasteShelf> = emptyList(),
    /** The profile's requests, already marked; never stored. */
    val requested: List<HomeCard> = emptyList(),
    /** What the viewer wants to hear and read; the marks on posters depend on it. */
    val languages: TvLanguages? = null,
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
    data object Unreachable : HomeError
}

@Immutable
internal data class HomeUiState(
    val filter: TvContentFilter = TvContentFilter.ALL,
    /** The titles the hero turns through, chosen once; they do not follow the focus. */
    val heroes: List<HomeCard> = emptyList(),
    val canRemember: Boolean = false,
    val canRequest: Boolean = false,
    /** Per title (work id): whether it is on the watchlist, once known. */
    val remembered: Map<Long, Boolean> = emptyMap(),
    val rows: List<HomeRow> = emptyList(),
    val loading: Boolean = true,
    val libraryEmpty: Boolean = true,
    val canLoadMore: Boolean = false,
    val error: HomeError? = null,
)
