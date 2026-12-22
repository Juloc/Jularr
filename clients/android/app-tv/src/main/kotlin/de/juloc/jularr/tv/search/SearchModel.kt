package de.juloc.jularr.tv.search

import androidx.compose.runtime.Immutable
import de.juloc.jularr.tv.TvContentFilter
import de.juloc.jularr.tv.home.HomeCard
import de.juloc.jularr.tv.home.HomeFormat

/** The three Discover scopes Search reads, named as the server names them. */
internal enum class SearchScope(val slug: String, val format: HomeFormat) {
    MOVIES("movies", HomeFormat.MOVIE),
    SERIES("series", HomeFormat.SERIES),
    ANIME("anime", HomeFormat.ANIME),
}

/** The server's sort ids (DiscoverSort). Popularity is the website's default. */
internal object SortId {
    const val TRENDING = 1
    const val POPULARITY = 2
    const val SCORE = 3
    const val FAVOURITES = 4
    const val ADDED = 5
    const val RELEASED = 6
    const val TITLE = 7
}

@Immutable
internal data class SearchFilters(
    val type: TvContentFilter = TvContentFilter.ALL,
    val genre: Int? = null,
    val year: Int? = null,
    val country: String? = null,
    /** Null is the website's default, popularity. */
    val sort: Int? = null,
) {
    val narrowed: Boolean get() = type != TvContentFilter.ALL || genre != null || year != null || country != null
    val effectiveSort: Int get() = sort ?: SortId.POPULARITY
    fun cleared(): SearchFilters = copy(type = TvContentFilter.ALL, genre = null, year = null, country = null)
}

/** What the filter of one type (or of all three) offers. */
@Immutable
internal data class SearchOptions(val genres: List<Int>, val countries: List<String>, val sorts: List<Int>) {
    companion object {
        val None = SearchOptions(emptyList(), emptyList(), emptyList())
    }
}

internal enum class SearchError { Unauthorized, Unreachable, NotAllowed }

internal class SearchException(val error: SearchError, cause: Throwable? = null) : Exception(error.name, cause)

@Immutable
internal data class SearchPage(
    val cards: List<HomeCard>,
    val hasMore: Boolean,
    /** No catalog outside answered: these are only the viewer's own titles. */
    val onlyOwn: Boolean = false,
)

@Immutable
internal data class SearchUiState(
    val query: String = "",
    val filters: SearchFilters = SearchFilters(),
    val options: SearchOptions = SearchOptions.None,
    val years: List<Int> = emptyList(),
    val cards: List<HomeCard> = emptyList(),
    /** A request is on its way; the cards shown are the last ones and stay until it answers. */
    val loading: Boolean = true,
    val loaded: Boolean = false,
    val error: SearchError? = null,
    val canLoadMore: Boolean = false,
    val onlyOwn: Boolean = false,
    val canRemember: Boolean = false,
    val remembered: Map<Long, Boolean> = emptyMap(),
)

/** Where Search gets its answers; the repository is the real one. */
internal interface SearchSource {
    val canRemember: Boolean
    suspend fun options(): Map<SearchScope, SearchOptions>

    /** Throws [SearchException]. */
    suspend fun page(query: String, filters: SearchFilters, page: Int, options: Map<SearchScope, SearchOptions>): SearchPage
    suspend fun rememberedState(workId: Long): Boolean?
    suspend fun setRemembered(workId: Long, remembered: Boolean): Boolean?
}
