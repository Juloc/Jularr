package de.juloc.jularr.tv.request

import de.juloc.jularr.core.api.DeviceTokenStore
import de.juloc.jularr.core.api.catalog.HttpTvCatalogV1Client
import de.juloc.jularr.core.api.catalog.TvCatalogV1Client
import de.juloc.jularr.core.api.catalog.TvOwnRequestV1
import de.juloc.jularr.core.api.catalog.TvRequestStateV1
import de.juloc.jularr.core.model.InstanceCapabilities
import de.juloc.jularr.tv.TvCardMark
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeout
import org.junit.Assert.assertEquals
import org.junit.Test
import java.time.Instant

class TvRequestsStoreTest {
    private val granted = InstanceCapabilities(permissions = listOf("profile.requests.read"), modules = listOf("Requests"))
    private var status = 3

    private fun own(work: Long, statusId: Int, changed: String = "2026-12-21T10:00:00Z") =
        TvOwnRequestV1(work, work, "T$work", statusId, 1, null, null, changed)

    private val api = object : TvCatalogV1Client by HttpTvCatalogV1Client("http://127.0.0.1:1", DeviceTokenStore("test-token")) {
        override suspend fun ownRequests(page: Int, pageSize: Int) = listOf(
            own(1, status), own(2, 1), own(3, 7), own(4, 6, "2026-11-01T10:00:00Z"),
        )

        override suspend fun requestState(workId: Long) = TvRequestStateV1(workId, workId, 3, 42, "de", emptyList(), false)
    }

    private val store = TvRequestsStore(api, granted) { Instant.parse("2026-12-22T10:00:00Z") }

    @Test
    fun listsOpenRequestsAndTellsWhenOneBecomesReady() = runBlocking {
        store.refresh()
        assertEquals(listOf("request:1", "request:2"), store.cards.value.map { it.key })
        assertEquals(TvCardMark.Downloading(42), store.cards.value[0].mark)
        assertEquals(TvCardMark.Requested, store.cards.value[1].mark)

        status = 6
        store.refresh()
        assertEquals("request:1", withTimeout(1_000) { store.ready.first() }.key)
        assertEquals(TvCardMark.Ready, store.cards.value[0].mark)
    }
}
