package de.juloc.jularr.tv.favorites

import de.juloc.jularr.core.api.catalog.TvWorkCardV1
import de.juloc.jularr.tv.home.HomeCard
import de.juloc.jularr.tv.request.withRequest

/** The views of Favorites. The server's list has no such filter, so it is split here; [REQUESTED] is the profile's requests. */
internal enum class FavoritesView { ALL, HERE, MISSING, REQUESTED }

internal object FavoritesLogic {
    private const val AVAILABLE = 3

    /** Something of the title can be watched: a file of at least one of its units, or the server calls it available. */
    fun isHere(work: TvWorkCardV1): Boolean = work.availableUnits > 0 || work.mediaStateTypeId == AVAILABLE

    /** A remembered title that was asked for carries the same mark as in [requested]. */
    fun visible(cards: List<HomeCard>, view: FavoritesView, requested: List<HomeCard> = emptyList()): List<HomeCard> {
        val marked = cards.map { it.withRequest(requested) }
        return when (view) {
            FavoritesView.ALL -> marked
            FavoritesView.HERE -> marked.filter { it.inLibrary }
            FavoritesView.MISSING -> marked.filterNot { it.inLibrary }
            FavoritesView.REQUESTED -> requested
        }
    }
}
