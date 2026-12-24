package de.juloc.jularr.core.api.playbackextras

import com.sun.net.httpserver.HttpExchange
import com.sun.net.httpserver.HttpServer
import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.DeviceTokenStore
import kotlinx.coroutines.runBlocking
import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.net.InetSocketAddress

class HttpTvV1SubtitleClientTest {
    private fun HttpExchange.answer(status: Int, body: ByteArray, type: String = "application/json") {
        responseHeaders.add("Content-Type", type)
        sendResponseHeaders(status, if (body.isEmpty()) -1 else body.size.toLong())
        if (body.isNotEmpty()) responseBody.write(body)
        close()
    }

    private fun HttpExchange.answer(status: Int, json: String) = answer(status, json.toByteArray())

    private fun served(handle: (HttpExchange, String) -> Unit, test: suspend (HttpTvV1SubtitleClient) -> Unit) {
        val server = HttpServer.create(InetSocketAddress("127.0.0.1", 0), 0)
        server.createContext("/") { exchange ->
            handle(exchange, exchange.requestMethod + " " + exchange.requestURI.toString().removePrefix("/api/v1/playback/assets/7/"))
        }
        server.start()
        try {
            runBlocking { test(HttpTvV1SubtitleClient("http://127.0.0.1:${server.address.port}", DeviceTokenStore("token"))) }
        } finally {
            server.stop(0)
        }
    }

    @Test fun theSubtitleCallsFollowTheContract() {
        val bodies = mutableMapOf<String, String>()
        served({ exchange, request ->
            bodies[request] = exchange.requestBody.bufferedReader().readText()
            when (request) {
                "GET subtitles/s3?styled=true&positionMs=1500" -> exchange.answer(200, "[Script Info]".toByteArray(), "text/x-ssa; charset=utf-8")
                "GET subtitles/s4/pictures?positionMs=0" -> exchange.answer(200, byteArrayOf(1, 2, 3), "video/x-matroska")
                "GET fonts" -> exchange.answer(200, """[{"index":0,"name":"Sign.ttf","sizeBytes":4}]""")
                "GET fonts/0" -> exchange.answer(200, byteArrayOf(9, 9, 9, 9), "font/ttf")
                "PUT subtitles/s3/sync", "DELETE subtitles/s3/sync", "PUT subtitle-choice" -> exchange.answer(204, ByteArray(0))
                "POST subtitle-search" -> exchange.answer(
                    200,
                    """[{"id":"o1","provider":"p","language":"de","releaseName":"R","isHearingImpaired":true,"downloads":3}]""",
                )
                "POST subtitle-downloads" -> exchange.answer(200, """{"key":"f12"}""")
                else -> exchange.answer(404, """{"code":"missing"}""")
            }
        }) { api ->
            val styled = api.styledText(7, "s3", 1500)
            assertEquals("[Script Info]", styled.value.toString(Charsets.UTF_8))
            assertNull(styled.untilMs)
            assertArrayEquals(byteArrayOf(1, 2, 3), api.pictures(7, "s4", -5) { it.readBytes() }.value)
            assertEquals("Sign.ttf", api.fonts(7).single().name)
            assertEquals(4, api.font(7, 0).size)
            api.saveTiming(7, "s3", -250, 1.04)
            api.resetTiming(7, "s3")
            api.saveChoice(7, "s3", null)
            assertTrue(api.search(7, "de").single().isHearingImpaired)
            assertEquals("f12", api.download(7, "o1"))
        }
        assertEquals(-250, JSONObject(bodies.getValue("PUT subtitles/s3/sync")).getInt("offsetMs"))
        assertTrue(JSONObject(bodies.getValue("PUT subtitle-choice")).isNull("secondKey"))
        assertEquals("o1", JSONObject(bodies.getValue("POST subtitle-downloads")).getString("offerId"))
    }

    @Test fun aPartOfATrackSaysWhereItEnds() {
        served({ exchange, request ->
            exchange.responseHeaders.add("Jularr-Subtitle-Until", "300000")
            val type = if (request.startsWith("GET subtitles/s3?positionMs=60000")) "text/vtt" else "video/x-matroska"
            exchange.answer(200, "WEBVTT".toByteArray(), type)
        }) { api ->
            val text = api.text(7, "s3", 60_000)
            assertEquals("WEBVTT", text.value)
            assertEquals(300_000L, text.untilMs)
            assertEquals(300_000L, api.pictures(7, "s4", 0) { it.readBytes() }.untilMs)
        }
    }

    @Test fun anOlderServerAnswers404AndItsTracksSayNothingAboutTheNewFields() {
        served({ exchange, _ -> exchange.answer(404, """{"code":"missing"}""") }) { api ->
            val status = try {
                api.saveChoice(7, null, null)
                200
            } catch (failure: AppApiException) {
                failure.statusCode
            }
            assertEquals(404, status)
        }
        val old = """[{"key":"s3","mediaTrackTypeId":3,"language":"de","title":null,"channels":null,"isDefault":false,
            "isForced":false,"isSupported":true,"isSelected":false}]"""
        val track = JSONArray(old).toTvExtrasList { tvPlaybackTrack() }.single()
        assertFalse(track.hasSubtitleTools || track.isPicture || track.isSecond)
        assertEquals(1.0, track.tempo, 0.0)
        val new = old.replace("\"isSelected\":false", "\"isSelected\":false,\"isPicture\":true,\"offsetMs\":-40,\"tempo\":1.04")
        val kept = JSONArray(new).toTvExtrasList { tvPlaybackTrack() }.single()
        assertTrue(kept.hasSubtitleTools && kept.isPicture)
        assertEquals(-40, kept.offsetMs)
    }
}
