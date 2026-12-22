package de.juloc.jularr.tv.favorites

import de.juloc.jularr.tv.home.HomeCard
import de.juloc.jularr.tv.home.HomeFormat
import de.juloc.jularr.tv.home.HomeTarget
import org.junit.Assert.assertEquals
import org.junit.Test

class FavoritesLogicTest {
    private fun card(id: Long, here: Boolean) = HomeCard(
        key = "anime:$id", title = "T$id", imageUrl = null, backdropUrl = null, overview = null, year = null, rating = null,
        format = HomeFormat.MOVIE, inLibrary = here, target = HomeTarget.Work(id),
    )

    @Test fun theViewsSplitWhatIsHereFromWhatIsMissing() {
        val cards = listOf(card(1, true), card(2, false), card(3, true))
        assertEquals(cards, FavoritesLogic.visible(cards, FavoritesView.ALL))
        assertEquals(listOf("anime:1", "anime:3"), FavoritesLogic.visible(cards, FavoritesView.HERE).map { it.key })
        assertEquals(listOf("anime:2"), FavoritesLogic.visible(cards, FavoritesView.MISSING).map { it.key })
    }
}
