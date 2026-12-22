package de.juloc.jularr.tv.grid

import androidx.compose.runtime.Immutable
import de.juloc.jularr.tv.home.HomeCard

internal enum class GridError { Unauthorized, Unreachable, NotAllowed }

internal class GridException(val error: GridError, cause: Throwable? = null) : Exception(error.name, cause)

/** One title of a list page, and whether the profile remembered it. */
internal data class GridItem(val card: HomeCard, val remembered: Boolean)

internal data class GridPage(val items: List<GridItem>, val hasMore: Boolean)

@Immutable
internal data class GridUiState<F>(
    val filter: F,
    val cards: List<HomeCard> = emptyList(),
    /** What a filter menu of this page offers, for the current filter. */
    val options: List<String> = emptyList(),
    val remembered: Map<Long, Boolean> = emptyMap(),
    val canRemember: Boolean = false,
    /** A request is on its way; the cards shown are the last ones and stay until it answers. */
    val loading: Boolean = true,
    val loaded: Boolean = false,
    val error: GridError? = null,
    val canLoadMore: Boolean = false,
)

/** Where a list page gets its answers. */
internal interface GridSource<F> {
    val canRemember: Boolean

    /** Throws [GridException]. */
    suspend fun page(filter: F, page: Int): GridPage

    suspend fun options(filter: F): List<String> = emptyList()

    /** The new state, or null when the server did not take it. */
    suspend fun setRemembered(workId: Long, remembered: Boolean): Boolean?
}
