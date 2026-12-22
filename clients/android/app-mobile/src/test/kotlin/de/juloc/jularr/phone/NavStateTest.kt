package de.juloc.jularr.phone

import de.juloc.jularr.phone.nav.NavState
import de.juloc.jularr.phone.nav.Route
import de.juloc.jularr.phone.nav.SettingsSection
import de.juloc.jularr.phone.nav.Tab
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class NavStateTest {
    @Test
    fun eachTabKeepsItsOwnStack() {
        val state = NavState().push(Route.Settings).select(Tab.SEARCH)
        assertNull(state.top)
        assertEquals(Route.Settings, state.select(Tab.HOME).top)
    }

    @Test
    fun choosingTheShownTabAgainGoesToItsOwnPage() {
        assertNull(NavState().push(Route.Settings).select(Tab.HOME).top)
    }

    @Test
    fun backLeadsDownThenToStartThenOut() {
        val state = NavState().select(Tab.LIBRARY).push(Route.Settings)
        val page = state.back()!!
        assertEquals(Tab.LIBRARY, page.tab)
        assertNull(page.top)
        val start = page.back()!!
        assertEquals(Tab.HOME, start.tab)
        assertNull(start.back())
    }

    @Test
    fun theStateSurvivesBeingSaved() {
        val state = NavState().push(Route.Settings).select(Tab.WATCHLIST)
        assertEquals(state, NavState.restore(state.save()))
        assertEquals(NavState(), NavState.restore(listOf("nonsense", "HOME:nothing")))
    }

    @Test
    fun titleAndPersonPagesKeepTheirIds() {
        val state = NavState().push(Route.Details(12)).push(Route.Person(34, 1))
        assertEquals(state, NavState.restore(state.save()))
        assertEquals(Route.Details(5), Route.decode("details:5"))
        assertEquals(Route.Person(5, 0), Route.decode("person:5:0"))
        listOf("details", "details:x", "details:0", "person:5", "settings:1").forEach { assertNull(it, Route.decode(it)) }
    }

    @Test
    fun everySettingsPageComesBack() {
        SettingsSection.entries.forEach {
            assertEquals(Route.Section(it), Route.decode(Route.Section(it).encode()))
        }
        listOf("section", "section:NOPE", "section:APPEARANCE:1").forEach { assertNull(it, Route.decode(it)) }
    }
}
