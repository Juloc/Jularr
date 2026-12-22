package de.juloc.jularr.tv.search

import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.DeviceTokenStore
import de.juloc.jularr.core.api.catalog.HttpTvCatalogV1Client
import de.juloc.jularr.core.api.catalog.TvCatalogV1Client
import de.juloc.jularr.core.api.catalog.TvCatalogV1Filters
import de.juloc.jularr.core.api.catalog.TvDiscoverFilterQueryV1
import de.juloc.jularr.core.api.catalog.TvDiscoverFilteredV1
import de.juloc.jularr.core.api.catalog.TvPageV1
import de.juloc.jularr.core.api.catalog.TvWorkCardV1
import de.juloc.jularr.core.model.InstanceCapabilities
import de.juloc.jularr.tv.TvContentFilter
import de.juloc.jularr.tv.TvV1ClientFlow
import de.juloc.jularr.tv.home.workCard
import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Test

/** The catalogs outside do not answer here: nothing listens at the client's address. */
class SearchRepositoryTest {
    private val granted = InstanceCapabilities(permissions = listOf("profile.media.read"), modules = listOf("Library"))
    private val offline = HttpTvCatalogV1Client("http://127.0.0.1:1", DeviceTokenStore("test-token"))
    private val asked = mutableListOf<Pair<TvCatalogV1Filters, String?>>()

    private val library = object : TvCatalogV1Client by offline {
        override suspend fun libraryFiltered(
            page: Int, pageSize: Int, filters: TvCatalogV1Filters, query: String?, sortTypeId: Int?,
        ): TvPageV1<TvWorkCardV1> {
            asked += filters to query
            return TvPageV1(listOf(workCard(701, mediaType = 1)), page, pageSize)
        }
    }

    private fun search(client: TvCatalogV1Client, query: String, filters: SearchFilters) =
        runBlocking { SearchRepository(client, TvV1ClientFlow(client, granted), granted).page(query, filters, 1, emptyMap()) }

    @Test fun anEmptySearchShowsTheOwnTitlesWhileNoCatalogAnswers() {
        val page = search(library, "", SearchFilters())
        assertEquals(1, page.cards.size)
        assertTrue(page.onlyOwn)
    }

    @Test fun aTypeIsAskedOfTheLibraryItself() {
        val page = search(library, "a", SearchFilters(type = TvContentFilter.MOVIES))
        assertTrue(page.onlyOwn)
        val filters = asked.single { it.second == "a" }.first
        assertEquals(listOf(1), filters.mediaTypeIds)
        assertTrue(filters.mediaSubtypeIds.isEmpty())
    }

    @Test fun aGenreTheLibraryCannotAnswerStaysAnError() {
        assertThrows(SearchException::class.java) { search(library, "", SearchFilters(genre = 1)) }
    }

    @Test fun aSignedOutAccountIsNotHiddenByOwnTitles() {
        val signedOut = object : TvCatalogV1Client by library {
            override suspend fun discoverFiltered(query: TvDiscoverFilterQueryV1): TvDiscoverFilteredV1 =
                throw AppApiException(401, "unauthorized", "key", null, "unauthorized")
        }
        val failure = assertThrows(SearchException::class.java) { search(signedOut, "", SearchFilters()) }
        assertEquals(SearchError.Unauthorized, failure.error)
    }
}
