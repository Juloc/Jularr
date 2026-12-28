package de.juloc.jularr.core.api.playback

import com.sun.net.httpserver.HttpServer
import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.DeviceTokenStore
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.cancelAndJoin
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeout
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertThrows
import org.junit.Test
import java.net.InetSocketAddress
import java.util.concurrent.CountDownLatch
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit

class TvRemoteV1ClientTest {
    private val launch = "4b2f6c8e-1d3a-4f5b-9c7d-2e8f0a1b3c5d"

    private fun serve(path: String, status: Int, answer: String, seen: (String, String, JSONObject) -> Unit = { _, _, _ -> }): HttpServer {
        val server = HttpServer.create(InetSocketAddress("127.0.0.1", 0), 0)
        server.createContext(path) { exchange ->
            seen(exchange.requestMethod, exchange.requestURI.path,
                JSONObject(exchange.requestBody.bufferedReader().use { it.readText() }))
            val bytes = answer.toByteArray()
            exchange.responseHeaders.add("Content-Type", "application/json")
            exchange.sendResponseHeaders(status, bytes.size.toLong())
            exchange.responseBody.use { it.write(bytes) }
        }
        server.start()
        return server
    }

    private fun client(server: HttpServer, tokens: DeviceTokenStore = DeviceTokenStore("paired")) =
        HttpTvRemoteV1Client("http://127.0.0.1:${server.address.port}", tokens)

    @Test fun nextReadsCommandsInOrderAndTheLaunch() = runBlocking {
        var asked: JSONObject? = null
        val server = serve("/api/v1/remote/next", 200, """{"commands":[
            {"id":"a","type":"key","key":"up","positionMs":null,"trackKey":null,"text":null},
            {"id":"b","type":"seek","positionMs":5000}],
            "launch":{"id":"$launch","mediaAssetId":42}}""") { method, _, body ->
            assertEquals("POST", method)
            asked = body
        }
        try {
            val next = client(server).next(isAllowed = false, waitSeconds = 25)
            assertEquals(false, asked?.getBoolean("isAllowed"))
            assertEquals(25, asked?.getInt("waitSeconds"))
            assertEquals(listOf("a", "b"), next.commands.map { it.id })
            assertEquals("up", next.commands[0].key)
            assertNull(next.commands[0].positionMs)
            assertEquals(5000L, next.commands[1].positionMs)
            assertEquals(TvLaunchV1(launch, 42), next.launch)
        } finally {
            server.stop(0)
        }
    }

    @Test fun reportSendsTheStateWithinTheServersLimits() = runBlocking {
        var sent: JSONObject? = null
        val server = serve("/api/v1/remote/state", 200, """{"success":true}""") { method, _, body ->
            assertEquals("PUT", method)
            sent = body
        }
        try {
            client(server).report(TvRemoteStateV1(
                title = "t".repeat(600),
                textInput = "x".repeat(499) + "\uD83D\uDE00",
                speed = 1.25f,
                audioTracks = listOf(TvRemoteTrackV1("s1", "n".repeat(300), null, true)),
            ))
            val body = checkNotNull(sent)
            assertEquals(500, body.getString("title").length)
            assertEquals("x".repeat(499), body.getJSONObject("textInput").getString("value"))
            assertEquals("1.25", body.get("speed").toString())
            val track = body.getJSONArray("audioTracks").getJSONObject(0)
            assertEquals(200, track.getString("name").length)
            assertEquals(true, track.isNull("language"))
            assertEquals(true, body.isNull("positionMs"))
        } finally {
            server.stop(0)
        }
    }

    @Test fun refusalSignsOut_AndAnOlderServerSays404() {
        val tokens = DeviceTokenStore("paired")
        val refused = serve("/api/v1/remote/next", 401, "{}")
        val older = serve("/api/v1/remote/next", 404, "{}")
        try {
            val first = assertThrows(AppApiException::class.java) { runBlocking { client(refused, tokens).next(true, 0) } }
            assertEquals(401, first.statusCode)
            assertNull(tokens.current)
            val second = assertThrows(AppApiException::class.java) { runBlocking { client(older).next(true, 0) } }
            assertEquals(404, second.statusCode)
        } finally {
            refused.stop(0)
            older.stop(0)
        }
    }

    @Test fun cancellingEndsAWaitingCall() = runBlocking {
        val release = CountDownLatch(1)
        val arrived = CountDownLatch(1)
        val server = HttpServer.create(InetSocketAddress("127.0.0.1", 0), 0)
        server.executor = Executors.newCachedThreadPool()
        server.createContext("/api/v1/remote/next") { exchange ->
            arrived.countDown()
            release.await(30, TimeUnit.SECONDS)
            exchange.close()
        }
        server.start()
        try {
            val call = launch(Dispatchers.IO) { client(server).next(true, 25) }
            arrived.await(10, TimeUnit.SECONDS)
            delay(100)
            withTimeout(5_000) { call.cancelAndJoin() }
        } finally {
            release.countDown()
            server.stop(0)
        }
    }
}
