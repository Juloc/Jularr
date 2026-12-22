package de.juloc.jularr.core.api.remote

import com.sun.net.httpserver.HttpServer
import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.DeviceTokenStore
import kotlinx.coroutines.runBlocking
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.net.InetSocketAddress

class RemoteV1ClientTest {
    private val tv = "e67ad1d5-0fb6-4082-bca4-3719404d3d1d"

    private fun withServer(answer: (String) -> Pair<Int, String>, block: suspend (RemoteV1Client, MutableList<Pair<String, String>>) -> Unit) {
        val server = HttpServer.create(InetSocketAddress("127.0.0.1", 0), 0)
        val seen = mutableListOf<Pair<String, String>>()
        server.createContext("/") { exchange ->
            val line = exchange.requestMethod + " " + exchange.requestURI
            seen += line to exchange.requestBody.bufferedReader().use { it.readText() }
            val (status, body) = answer(line)
            val bytes = body.toByteArray()
            exchange.sendResponseHeaders(status, bytes.size.toLong())
            exchange.responseBody.use { it.write(bytes) }
        }
        server.start()
        try {
            val client = HttpRemoteV1Client("http://127.0.0.1:${server.address.port}", DeviceTokenStore("paired"))
            runBlocking { block(client, seen) }
        } finally {
            server.stop(0)
        }
    }

    @Test fun readsTvsAndAStateWithUnknownAndMissingFields() = withServer({ line ->
        if (line.endsWith("/tvs")) 200 to """[{"id":"$tv","name":"Living room","isOpen":true,"isAllowed":true,"hasPlayer":true,"extra":1}]"""
        else 200 to """{"revision":7,"screen":"player","title":"A","isPlaying":true,"positionMs":2000,"durationMs":null,"new":{},
            "audioTracks":[{"key":"s1","name":"Deutsch","isSelected":true}],"subtitleTracks":[{"key":"s3","name":"English","language":"en","isSelected":false}],
            "chapters":[{"startMs":0,"title":null}],"textInput":null}"""
    }) { client, seen ->
        assertTrue(client.tvs().single().hasPlayer)
        val state = client.state(tv, after = 6, waitSeconds = 25)
        assertEquals("GET /api/v1/remote/tvs/$tv/state?waitSeconds=25&after=6", seen.last().first)
        assertEquals(1f, state.speed)
        assertNull(state.durationMs)
        assertNull(state.audioTracks.single().language)
        assertEquals("en", state.subtitleTracks.single().language)
        assertNull(state.chapters.single().title)
        assertNull(state.textValue)
    }

    @Test fun aTvWithoutANameAndWithoutAStateYetIsRead() = withServer({ line ->
        if (line.endsWith("/tvs")) 200 to """[{"id":"$tv","name":null,"isOpen":true,"isAllowed":true,"hasPlayer":false}]"""
        else 200 to """{"revision":0,"reportedAt":null,"screen":null,"isPlaying":false,"speed":1,"audioTracks":[],"chapters":[]}"""
    }) { client, seen ->
        assertEquals("TV", client.tvs().single().name)
        assertFalse(client.state(tv, after = null, waitSeconds = 25).onPlayer)
        assertEquals("GET /api/v1/remote/tvs/$tv/state?waitSeconds=25", seen.last().first)
    }

    @Test fun sendsSubtitleOffAsNullAndKeepsTypedTextOutOfToString() = withServer({ 200 to """{"success":true}""" }) { client, seen ->
        client.send(tv, RemoteCommandV1("a", "subtitle"))
        assertTrue(JSONObject(seen.last().second).isNull("trackKey") && seen.last().second.contains("trackKey"))
        val typed = RemoteCommandV1("b", "text", text = "secret")
        client.send(tv, typed)
        assertEquals("secret", JSONObject(seen.last().second).getString("text"))
        assertTrue("secret" !in typed.toString())
    }

    @Test fun aRefusalKeepsItsCode() = withServer({ 503 to """{"code":"remote_tv_closed"}""" }) { client, _ ->
        val code = try {
            client.send(tv, RemoteCommandV1("a", "play"))
            null
        } catch (failure: AppApiException) {
            failure.code
        }
        assertEquals("remote_tv_closed", code)
    }
}
