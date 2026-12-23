package de.juloc.jularr.core.app

import de.juloc.jularr.core.api.catalog.TvLibraryStateV1
import de.juloc.jularr.core.app.media.AvailabilityTag
import de.juloc.jularr.core.app.media.CoverFact
import de.juloc.jularr.core.app.media.CoverFacts
import de.juloc.jularr.core.app.media.CoverUnits
import de.juloc.jularr.core.app.media.TagPlace
import de.juloc.jularr.core.app.media.Watchlist
import de.juloc.jularr.core.app.media.availabilityTag
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

private class StatesCatalog(private val watchlisted: Boolean? = true) : FakeCatalog() {
    val questions = mutableListOf<List<Long>>()
    val sent = mutableListOf<Pair<Long, Boolean>>()
    var fails = false

    override suspend fun libraryStates(workIds: List<Long>): List<TvLibraryStateV1> {
        questions += workIds
        return workIds.map { TvLibraryStateV1(it, 2, 6, 12, watchlisted) }
    }

    override suspend fun setWatchlisted(workId: Long, isWatchlisted: Boolean): Boolean {
        sent += workId to isWatchlisted
        return !fails
    }
}

class CoverFactsTest {
    @Test
    fun tagSaysWhatIsThere() {
        fun tag(state: Int, have: Int = 6, of: Int = 12, place: TagPlace = TagPlace.BOTH) =
            availabilityTag(CoverUnits(state, have, of), place)
        listOf(1, 7, 8, 10).forEach { assertEquals(AvailabilityTag.Available, tag(it)) }
        listOf(2, 9, 11).forEach { assertEquals(AvailabilityTag.Count(6, 12), tag(it)) }
        listOf(3, 4, 5, 6, 12, 99).forEach { assertEquals(AvailabilityTag.None, tag(it)) }
        assertEquals(AvailabilityTag.Available, tag(2, 1, 1))
        assertEquals(AvailabilityTag.Count(12, 12), tag(2, 20))
        assertEquals(AvailabilityTag.None, tag(1, place = TagPlace.COUNT_ONLY))
        assertEquals(AvailabilityTag.None, tag(2, 1, 1, TagPlace.COUNT_ONLY))
        assertEquals(AvailabilityTag.Count(6, 12), tag(2, place = TagPlace.COUNT_ONLY))
        assertEquals(AvailabilityTag.None, tag(2, place = TagPlace.NONE))
        assertEquals(AvailabilityTag.None, availabilityTag(null, TagPlace.BOTH))
    }

    @Test
    fun asksOncePerPageAndNotAgainForKnownTitles() = runBlocking {
        val api = StatesCatalog()
        val watchlist = Watchlist(api)
        val facts = CoverFacts(api, watchlist, CoroutineScope(Dispatchers.Unconfined))
        facts.see(listOf(CoverFact(1), CoverFact(2), CoverFact(3, CoverUnits(1, 1, 1), false)))
        facts.see(listOf(CoverFact(2), CoverFact(4)))
        assertEquals(listOf(listOf(1L, 2L), listOf(4L)), api.questions)
        assertEquals(CoverUnits(2, 6, 12), facts.units.value[1])
        assertEquals(true, watchlist.state.value[1])
        assertEquals(false, watchlist.state.value[3])
        facts.refresh()
        assertEquals(listOf(1L, 2L, 3L, 4L), api.questions.last())
    }

    @Test
    fun aLongPageIsAskedInParts() {
        val api = StatesCatalog()
        CoverFacts(api, Watchlist(api), CoroutineScope(Dispatchers.Unconfined)).see((1L..501L).map { CoverFact(it) })
        assertEquals(listOf(200, 200, 101), api.questions.map { it.size })
    }

    @Test
    fun anOlderServerLeavesTheHeartUnknownAndATapOnlyAdds() = runBlocking {
        val api = StatesCatalog(watchlisted = null)
        val watchlist = Watchlist(api)
        CoverFacts(api, watchlist, CoroutineScope(Dispatchers.Unconfined)).see(listOf(CoverFact(5)))
        assertNull(watchlist.state.value[5])
        assertTrue(watchlist.tap(5))
        assertEquals(listOf(5L to true), api.sent)
        assertEquals(true, watchlist.state.value[5])
    }

    @Test
    fun aFailedTapTurnsBack() = runBlocking {
        val api = StatesCatalog().apply { fails = true }
        val watchlist = Watchlist(api)
        assertFalse(watchlist.tap(7))
        assertNull(watchlist.state.value[7])
        watchlist.note(7, true)
        assertFalse(watchlist.tap(7))
        assertEquals(true, watchlist.state.value[7])
        assertEquals(listOf(7L to true, 7L to false), api.sent)
    }

    @Test
    fun anOlderAnswerDoesNotUndoATap() = runBlocking {
        val api = StatesCatalog()
        val watchlist = Watchlist(api)
        val since = watchlist.stamp()
        watchlist.tap(8)
        watchlist.noteSince(8, false, since)
        assertEquals(true, watchlist.state.value[8])
    }
}
