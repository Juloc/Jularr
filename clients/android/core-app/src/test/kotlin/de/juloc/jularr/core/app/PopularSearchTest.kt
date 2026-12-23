package de.juloc.jularr.core.app

import de.juloc.jularr.core.api.catalog.TvCatalogV1Filters
import de.juloc.jularr.core.api.catalog.TvDiscoverFilterQueryV1
import de.juloc.jularr.core.api.catalog.TvDiscoverFilteredV1
import de.juloc.jularr.core.api.catalog.TvDiscoverItemV1
import de.juloc.jularr.core.api.catalog.TvPageV1
import de.juloc.jularr.core.api.catalog.TvWorkCardV1
import de.juloc.jularr.core.app.media.Answer
import de.juloc.jularr.core.app.media.Rights
import de.juloc.jularr.core.app.search.SearchFilters
import de.juloc.jularr.core.app.search.SearchRepository
import de.juloc.jularr.core.app.search.SearchResults
import de.juloc.jularr.core.model.InstanceCapabilities
import kotlinx.coroutines.delay
import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Test

class PopularSearchTest {
    private val granted = Rights(InstanceCapabilities(listOf("profile.media.read"), listOf("Library")))

    private fun item(id: Long) = TvDiscoverItemV1(1, null, id, "T$id", 2022, null, null, null, 1, null, null, null)

    /** [waits] says how long each scope takes to answer. */
    private fun search(waits: Map<String, Long>, patienceMs: Long): Pair<List<List<Long>>, SearchResults> = runBlocking {
        val ids = mapOf("movies" to 1L, "series" to 2L, "anime" to 3L)
        val server = object : FakeCatalog() {
            override suspend fun libraryFiltered(
                page: Int, pageSize: Int, filters: TvCatalogV1Filters, query: String?, sortTypeId: Int?,
            ) = TvPageV1<TvWorkCardV1>(emptyList(), 1, pageSize)

            override suspend fun discoverFiltered(query: TvDiscoverFilterQueryV1): TvDiscoverFilteredV1 {
                delay(waits.getValue(query.scopeSlug))
                return TvDiscoverFilteredV1(listOf(item(ids.getValue(query.scopeSlug))), emptyList())
            }
        }
        val repository = SearchRepository(server, { granted }, { error("No languages.") }, patienceMs)
        val parts = mutableListOf<List<Long>>()
        val answer = repository.page("", SearchFilters(), 1, emptyMap()) { cards -> parts += cards.map { it.workId } }
        parts to (answer as Answer.Ok).value
    }

    @Test
    fun whatHasArrivedShowsAndLaterTypesFollowBehind() {
        val (parts, result) = search(mapOf("movies" to 200L, "series" to 1L, "anime" to 100L), patienceMs = 5_000)
        assertEquals(listOf(listOf(2L), listOf(2L, 3L), listOf(2L, 3L, 1L)), parts)
        assertEquals(listOf(2L, 3L, 1L), result.cards.map { it.workId })
    }

    @Test
    fun aTypeThatTakesTooLongIsLeftOut() {
        val (_, result) = search(mapOf("movies" to 1L, "series" to 60_000L, "anime" to 1L), patienceMs = 500)
        assertEquals(listOf(1L, 3L), result.cards.map { it.workId }.sorted())
    }
}
