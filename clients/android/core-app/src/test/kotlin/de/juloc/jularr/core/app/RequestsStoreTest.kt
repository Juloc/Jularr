package de.juloc.jularr.core.app

import de.juloc.jularr.core.api.catalog.TvOwnRequestV1
import de.juloc.jularr.core.api.catalog.TvRequestStateV1
import de.juloc.jularr.core.app.media.Rights
import de.juloc.jularr.core.app.media.Watchlist
import de.juloc.jularr.core.app.request.RequestKind
import de.juloc.jularr.core.app.request.RequestsStore
import de.juloc.jularr.core.model.InstanceCapabilities
import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class RequestsStoreTest {
    private val granted = Rights(
        InstanceCapabilities(listOf("profile.requests.read", "profile.requests.update"), listOf("Requests")),
    )

    private class Server : FakeCatalog() {
        var state = 2
        var percent = 0
        var there = true

        override suspend fun ownRequests(page: Int, pageSize: Int) = if (!there) emptyList() else listOf(
            TvOwnRequestV1(8, 7, "Film", 3, 1, null, null, "2026-01-01T00:00:00Z"),
        )

        override suspend fun requestState(workId: Long) =
            if (there) TvRequestStateV1(8, workId, state, percent, "de", emptyList(), false) else null

        override suspend fun withdrawRequest(requestId: Long): Boolean {
            there = false
            return true
        }
    }

    @Test
    fun aRequestMovesAndCanBeTakenBack() = runBlocking {
        val server = Server()
        val store = RequestsStore(server, { granted })
        store.refresh()
        assertEquals(RequestKind.Searching, store.state.value.titles.single().request.kind)

        server.state = 3
        server.percent = 42
        store.read(7)
        assertEquals(42, store.state.value.byWork[7]?.percent)
        assertEquals(42, store.state.value.titles.single().request.percent)

        assertEquals(true, store.withdraw(7))
        assertNull(store.state.value.byWork[7])
        assertEquals(0, store.state.value.titles.size)
    }

    @Test
    fun aWatchlistChangeThatFailsIsPutBack() = runBlocking {
        val watchlist = Watchlist(object : FakeCatalog() {})
        watchlist.note(7, false)
        assertEquals(false, watchlist.toggle(7))
        assertEquals(false, watchlist.state.value[7])
    }
}
