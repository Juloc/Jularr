package de.juloc.jularr.core.api.playback

import com.sun.net.httpserver.HttpServer
import de.juloc.jularr.core.api.DeviceTokenStore
import kotlinx.coroutines.runBlocking
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.net.InetSocketAddress

class TvLaunchV1ClientTest {
    private val launch = "4b2f6c8e-1d3a-4f5b-9c7d-2e8f0a1b3c5d"
    private val session = "e67ad1d5-0fb6-4082-bca4-3719404d3d1d"

    @Test fun takesOneLaunchThenNothing_AndLinksItsPlayback() = runBlocking {
        val server = HttpServer.create(InetSocketAddress("127.0.0.1", 0), 0)
        var asked = 0
        var linked: JSONObject? = null
        server.createContext("/api/v1/playback/launches") { exchange ->
            assertEquals("Bearer paired", exchange.requestHeaders.getFirst("Authorization"))
            val response = when (exchange.requestMethod + " " + exchange.requestURI.path) {
                "POST /api/v1/playback/launches/next" -> {
                    asked++
                    if (asked == 1) """{"id":"$launch","mediaAssetId":42}""" else """{"id":null,"mediaAssetId":null}"""
                }
                "PUT /api/v1/playback/launches/$launch/session" -> {
                    linked = JSONObject(exchange.requestBody.bufferedReader().use { it.readText() })
                    """{"success":true}"""
                }
                else -> error("Unexpected request " + exchange.requestURI)
            }
            val bytes = response.toByteArray()
            exchange.responseHeaders.add("Content-Type", "application/json")
            exchange.sendResponseHeaders(200, bytes.size.toLong())
            exchange.responseBody.use { it.write(bytes) }
        }
        server.start()
        try {
            val client = HttpTvCompanionV1Client("http://127.0.0.1:${server.address.port}", DeviceTokenStore("paired"))
            val taken = client.nextLaunch()
            assertEquals(TvLaunchV1(launch, 42), taken)
            assertNull(client.nextLaunch())
            assertTrue(client.attachLaunch(launch, session))
            assertEquals(session, linked?.getString("playbackSessionId"))
        } finally {
            server.stop(0)
        }
    }
}
