package de.juloc.jularr.tv.favorites

import de.juloc.jularr.core.api.catalog.TvWorkCardV1
import de.juloc.jularr.tv.home.HomeCard

/** The three views of Favorites. The server's list has no such filter, so it is split here. */
internal enum class FavoritesView { ALL, HERE, MISSING }

internal object FavoritesLogic {
    private const val AVAILABLE = 3

    /** Something of the title can be watched: a file of at least one of its units, or the server calls it available. */
    fun isHere(work: TvWorkCardV1): Boolean = work.availableUnits > 0 || work.mediaStateTypeId == AVAILABLE

    fun visible(cards: List<HomeCard>, view: FavoritesView): List<HomeCard> = when (view) {
        FavoritesView.ALL -> cards
        FavoritesView.HERE -> cards.filter { it.inLibrary }
        FavoritesView.MISSING -> cards.filterNot { it.inLibrary }
    }
}
