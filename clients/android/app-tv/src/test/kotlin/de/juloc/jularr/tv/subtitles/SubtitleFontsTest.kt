package de.juloc.jularr.tv.subtitles

import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.playbackextras.TvV1SubtitleFont
import de.juloc.jularr.core.api.playbackextras.TvV1SubtitlePart
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeout
import kotlinx.coroutines.yield
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test
import java.net.SocketTimeoutException

class SubtitleFontsTest {
    private val font = TvV1SubtitleFont(3, "sign.ttf", 4)
    private var lists = 0
    private var refused = 0
    private val pauses = mutableListOf<Long>()

    private fun withFonts(
        list: suspend () -> List<TvV1SubtitleFont>,
        graceMs: Long = 5_000,
        test: suspend (SubtitleFonts) -> Unit,
    ) = runBlocking {
        val scope = CoroutineScope(coroutineContext + SupervisorJob())
        val fonts = SubtitleFonts(
            list = {
                lists++
                list()
            },
            read = { byteArrayOf(it.toByte()) },
            scope = scope,
            onUnauthorized = { refused++ },
            pause = {
                pauses += it
                yield()
            },
            graceMs = graceMs,
        )
        try {
            withTimeout(10_000) { test(fonts) }
        } finally {
            scope.cancel()
        }
    }

    @Test fun fontsInTimeAreThereForTheFirstLayer() = withFonts({ listOf(font) }) { fonts ->
        assertEquals(listOf("sign.ttf"), fonts.inTime()?.map { it.first })
        fonts.inTime()
        assertEquals(1, lists)
    }

    @Test fun lateFontsHoldNothingUpAndAreAskedForOnce() {
        val answer = CompletableDeferred<List<TvV1SubtitleFont>>()
        withFonts({ answer.await() }, graceMs = 20) { fonts ->
            assertNull(fonts.inTime())
            assertNull(fonts.inTime())
            assertEquals(1, lists)
        }
    }

    @Test fun aTimeoutIsTriedThreeTimesAndLeavesTheSystemsFonts() = withFonts({ throw SocketTimeoutException() }) { fonts ->
        assertEquals(emptyList<Any>(), fonts.inTime())
        assertEquals(3, lists)
        assertEquals(listOf(15_000L, 15_000L), pauses)
    }

    @Test fun aServerWithoutFontsIsAskedOnce() = withFonts({ throw AppApiException(404, "x", "x", null, "x") }) { fonts ->
        assertEquals(emptyList<Any>(), fonts.inTime())
        assertEquals(emptyList<Any>(), fonts.inTime())
        assertEquals(1, lists)
    }

    @Test fun aRefusedDeviceIsTold() = withFonts({ throw AppApiException(401, "x", "x", null, "x") }) { fonts ->
        assertEquals(emptyList<Any>(), fonts.inTime())
        assertEquals(1, refused)
    }

    @Test fun fontsInTimeAreUsedInTheFirstLayer() = withFonts({ listOf(font) }) { fonts ->
        val fonted = fonts.fonted { files -> "layer with ${files.size} fonts" }
        assertEquals("layer with 1 fonts", fonted.layer)
        assertNull(fonted.later)
    }

    @Test fun theTextIsShownBeforeLateFontsAndMadeAnewWithThem() {
        val answer = CompletableDeferred<List<TvV1SubtitleFont>>()
        withFonts({ answer.await() }, graceMs = 20) { fonts ->
            val fonted = fonts.fonted { files -> "layer with ${files.size} fonts" }
            assertEquals("layer with 0 fonts", fonted.layer)
            answer.complete(listOf(font))
            assertEquals("layer with 1 fonts", fonted.later?.invoke())
        }
    }

    @Test fun lateFontsThatNeverComeChangeNothing() {
        val answer = CompletableDeferred<List<TvV1SubtitleFont>>()
        withFonts({ answer.await() }, graceMs = 20) { fonts ->
            val fonted = fonts.fonted { files -> "layer with ${files.size} fonts" }
            answer.completeExceptionally(SocketTimeoutException())
            assertNull(fonted.later?.invoke())
        }
    }

    @Test fun fontsThatCannotBeUsedDoNotCostTheSubtitle() = withFonts({ listOf(font) }) { fonts ->
        val fonted = fonts.fonted { files -> check(files.isEmpty()); "plain fonts" }
        assertEquals("plain fonts", fonted.layer)
    }

    @Test fun failingFontsLeaveTheTrackShownAndTheTextIsFetchedOnce() = withFonts({ throw SocketTimeoutException() }) { fonts ->
        var texts = 0
        val shown = mutableListOf<String>()
        SubtitleRefresh(
            load = {
                texts++
                TvV1SubtitlePart(fonts.fonted { "text with ${it.size} fonts" }.layer, null)
            },
            position = { 0 },
            now = { 0 },
        ).run(onSlow = {}) { shown += it }
        assertEquals(listOf("text with 0 fonts"), shown)
        assertEquals(1, texts)
    }
}
