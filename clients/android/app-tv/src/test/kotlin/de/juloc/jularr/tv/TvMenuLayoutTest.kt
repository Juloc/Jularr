package de.juloc.jularr.tv

import de.juloc.jularr.core.api.catalog.TvMenuEntryV1
import org.junit.Assert.assertEquals
import org.junit.Test

class TvMenuLayoutTest {
    @Test
    fun anOldServerKeepsTheAppsOwnMenu() {
        val layout = TvMenuLayout.choose(null)
        assertEquals(listOf(TvRoute.Search, TvRoute.Home, TvRoute.Library, TvRoute.Watchlist), layout.main)
        assertEquals(listOf(TvRoute.ProfileSelect, TvRoute.Settings), layout.footer)
    }

    @Test
    fun theServersOrderHolds_andUnknownKindsArePassedOver() {
        val layout = TvMenuLayout.choose(listOf(
            TvMenuEntryV1("home", "main"),
            TvMenuEntryV1("games", "main"),
            TvMenuEntryV1("search", "main"),
            TvMenuEntryV1("settings", "footer"),
            TvMenuEntryV1("watchlist", "sky"),
        ))
        assertEquals(listOf(TvRoute.Home, TvRoute.Search), layout.main)
        assertEquals(listOf(TvRoute.Settings), layout.footer)
    }

    @Test
    fun libraryStandsBeforeFavorites_thoughNoServerNamesItYet() {
        val layout = TvMenuLayout.choose(listOf(TvMenuEntryV1("home", "main"), TvMenuEntryV1("watchlist", "main")))
        assertEquals(listOf(TvRoute.Home, TvRoute.Library, TvRoute.Watchlist), layout.main)
    }

    @Test
    fun homeAndSettingsAlwaysStay_soTheTvIsNeverLockedOut() {
        val layout = TvMenuLayout.choose(listOf(TvMenuEntryV1("search", "main"), TvMenuEntryV1("search", "main")))
        assertEquals(listOf(TvRoute.Search, TvRoute.Home), layout.main)
        assertEquals(listOf(TvRoute.Settings), layout.footer)
    }
}
