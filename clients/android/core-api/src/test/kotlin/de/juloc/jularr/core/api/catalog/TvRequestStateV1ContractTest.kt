package de.juloc.jularr.core.api.catalog

import com.sun.net.httpserver.HttpExchange
import com.sun.net.httpserver.HttpServer
import de.juloc.jularr.core.api.DeviceTokenStore
import kotlinx.coroutines.runBlocking
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.net.InetSocketAddress

class TvRequestStateV1ContractTest {
    @Test
    fun readsStateAndListAndSendsTheChangesWhereTheServerTakesThem() {
        val calls = mutableListOf<String>()
        val server = HttpServer.create(InetSocketAddress("127.0.0.1", 0), 0)
        server.createContext("/api/v1") { exchange ->
            val path = exchange.requestURI.toString()
            val body = exchange.requestBody.bufferedReader().use { it.readText() }
            synchronized(calls) { calls += "${exchange.requestMethod} $path $body".trim() }
            when {
                path == "/api/v1/works/7/request-state" -> exchange.reply(
                    200, """{"id":3,"workId":7,"requestStateTypeId":5,"progressPercent":null,"searchLanguage":"de","foundLanguages":["en","ja"],"isKeptSearching":false}""",
                )
                path == "/api/v1/works/8/request-state" -> exchange.reply(404, """{"error":"not_found"}""")
                path.startsWith("/api/v1/requests?") -> exchange.reply(
                    200,
                    """{"items":[{"id":3,"workId":7,"canonicalTitle":"T","acquisitionRequestStatusTypeId":3,"createdAt":"2026-12-20T10:00:00Z",
                        "latestStepAt":null,"mediaTypeId":1,"mediaSubtypeId":null,"posterUrl":"/p.jpg"}],"page":1,"pageSize":25}""",
                )
                else -> exchange.reply(200, """{"success":true}""")
            }
        }
        server.start()
        try {
            val client = HttpTvCatalogV1Client("http://127.0.0.1:${server.address.port}", DeviceTokenStore("token"))
            runBlocking {
                val state = client.requestState(7)!!
                assertEquals(5, state.requestStateTypeId)
                assertNull(state.progressPercent)
                assertEquals(listOf("en", "ja"), state.foundLanguages)
                assertNull(client.requestState(8))
                assertEquals("2026-12-20T10:00:00Z", client.ownRequests().single().changedAt)
                assertTrue(client.updateRequest(3, language = "en"))
                assertTrue(client.updateRequest(3, keepSearching = true))
                assertTrue(client.withdrawRequest(3))
            }
            val sent = calls.filter { it.startsWith("PUT") }
            assertEquals("en", JSONObject(sent[0].substringAfter("/api/v1/requests/3 ")).getString("language"))
            assertTrue(JSONObject(sent[1].substringAfter("/api/v1/requests/3 ")).getBoolean("keepSearching"))
            assertTrue(sent[2].startsWith("PUT /api/v1/requests/3/withdraw"))
        } finally {
            server.stop(0)
        }
    }

    private fun HttpExchange.reply(status: Int, body: String) {
        val bytes = body.toByteArray()
        sendResponseHeaders(status, bytes.size.toLong())
        responseBody.use { it.write(bytes) }
    }
}
