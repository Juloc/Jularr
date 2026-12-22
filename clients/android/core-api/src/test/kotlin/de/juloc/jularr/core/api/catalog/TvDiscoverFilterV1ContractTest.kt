package de.juloc.jularr.core.api.catalog

import com.sun.net.httpserver.HttpExchange
import com.sun.net.httpserver.HttpServer
import de.juloc.jularr.core.api.DeviceTokenStore
import kotlinx.coroutines.runBlocking
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.net.InetSocketAddress
import java.util.concurrent.atomic.AtomicReference

class TvDiscoverFilterV1ContractTest {
    @Test fun filteredPageSendsOnlyTheChosenFiltersAndReadsBothKindsOfCards() {
        val server = HttpServer.create(InetSocketAddress("127.0.0.1", 0), 0)
        val body = AtomicReference<String>()
        val bearer = AtomicReference<String>()
        server.createContext("/api/v1/discover/filtered") { exchange ->
            body.set(exchange.requestBody.bufferedReader().use { it.readText() })
            bearer.set(exchange.requestHeaders.getFirst("Authorization"))
            exchange.respond(
                """{"items":[{"mediaTypeId":1,"tmdbId":5,"workId":9,"title":"Film","releaseYear":2020,"overview":null,
                "posterUrl":"/p.jpg","backdropUrl":null,"mediaStateTypeId":1,"plexUrl":null,"rating":7.5,"trailerKey":null}],
                "catalogItems":[{"namespace":"anilist","externalId":"1","title":"Anime","releaseYear":2019,"author":null,
                "workId":10,"posterUrl":null,"rating":null,"mediaStateTypeId":null,"seasonNumber":2}]}""",
            )
        }
        server.start()
        try {
            val api = HttpTvCatalogV1Client("http://127.0.0.1:${server.address.port}", DeviceTokenStore("paired"))
            val page = runBlocking {
                api.discoverFiltered(TvDiscoverFilterQueryV1("movies", 3, sortId = 3, genreIds = listOf(4), countryCode = "DE", yearFrom = 2020, yearTo = 2020))
            }
            assertEquals(9L, page.items.single().workId)
            assertEquals(2, page.catalogItems.single().seasonNumber)
            assertEquals("Bearer paired", bearer.get())
            val sent = JSONObject(body.get())
            assertEquals("movies", sent.getString("scopeSlug"))
            assertEquals(3, sent.getInt("page"))
            assertEquals(3, sent.getInt("discoverSortId"))
            assertEquals(4, sent.getJSONArray("genreIds").getInt(0))
            assertEquals("DE", sent.getString("countryCode"))
            assertEquals(2020, sent.getInt("yearFrom"))
            assertEquals(2020, sent.getInt("yearTo"))
        } finally {
            server.stop(0)
        }
    }

    @Test fun anUnchosenFilterIsLeftOutOfTheRequest() {
        val sent = TvDiscoverFilterQueryV1("series").toJson()
        assertEquals(setOf("scopeSlug", "page"), sent.keys().asSequence().toSet())
        assertFalse(sent.has("discoverSortId"))
    }

    @Test fun filterOptionsReadTheOfferedValuesAndAnOlderServerAnswersNull() {
        val server = HttpServer.create(InetSocketAddress("127.0.0.1", 0), 0)
        val body = AtomicReference<String>()
        server.createContext("/api/v1/discover/filter-options") { exchange ->
            body.set(exchange.requestBody.bufferedReader().use { it.readText() })
            if (JSONObject(body.get()).getString("scopeSlug") == "old") {
                exchange.sendResponseHeaders(404, -1)
                exchange.close()
            } else {
                exchange.respond(
                    """{"filters":[1,2],"genreIds":[1,4],"catalogFormatIds":[],"releaseStatusIds":[],"catalogSourceIds":[],
                    "countryCodes":["US","DE"],"languageCodes":[],"sorts":[2,3,6,7],"tags":[],"sites":[]}""",
                )
            }
        }
        server.start()
        try {
            val api = HttpTvCatalogV1Client("http://127.0.0.1:${server.address.port}", DeviceTokenStore("paired"))
            runBlocking {
                val options = api.discoverFilterOptions("movies")!!
                assertEquals(listOf(1, 4), options.genreIds)
                assertEquals(listOf("US", "DE"), options.countryCodes)
                assertEquals(listOf(2, 3, 6, 7), options.sortIds)
                assertTrue(options.languageCodes.isEmpty())
                assertFalse(JSONObject(body.get()).getBoolean("includesNames"))
                assertNull(api.discoverFilterOptions("old"))
            }
        } finally {
            server.stop(0)
        }
    }

    private fun HttpExchange.respond(json: String) {
        val bytes = json.toByteArray(Charsets.UTF_8)
        responseHeaders.add("Content-Type", "application/json")
        sendResponseHeaders(200, bytes.size.toLong())
        responseBody.use { it.write(bytes) }
    }
}
