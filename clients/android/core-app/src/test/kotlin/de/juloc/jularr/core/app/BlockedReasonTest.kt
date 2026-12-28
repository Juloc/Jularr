package de.juloc.jularr.core.app

import de.juloc.jularr.core.api.catalog.TvRequestStateV1
import de.juloc.jularr.core.app.request.BlockedReason
import de.juloc.jularr.core.app.request.toRequest
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class BlockedReasonTest {
    private fun blocked(key: String?) =
        TvRequestStateV1(8, 7, 2, null, "de", emptyList(), false, key).toRequest()?.blocked

    @Test
    fun theReasonsTheServerNamesAreKnown() {
        assertEquals(BlockedReason.SearchPaused, blocked("search_paused"))
        assertEquals(BlockedReason.StorageFull, blocked("storage_full"))
        assertEquals(BlockedReason.StorageUnavailable, blocked("storage_unavailable"))
        assertEquals(BlockedReason.SourcesUnavailable, blocked("sources_unavailable"))
    }

    @Test
    fun noReasonOrAnUnknownOneSaysNothing() {
        assertNull(blocked(null))
        assertNull(blocked("something_new"))
    }
}
