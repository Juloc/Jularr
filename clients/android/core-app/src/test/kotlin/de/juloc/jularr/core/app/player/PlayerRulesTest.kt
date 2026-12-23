package de.juloc.jularr.core.app.player

import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackChapter
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackMarker
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackTrack
import de.juloc.jularr.core.api.playbackextras.TvV1Trickplay
import de.juloc.jularr.core.api.tvlegacy.TvV1PlaybackAssetInfo
import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.util.Locale

class PlayerRulesTest {
    private val chapters = listOf(
        TvV1PlaybackChapter(0, 0, 100_000, "Chapter 1"),
        TvV1PlaybackChapter(1, 100_000, 400_000, "Opening"),
    )

    @Test
    fun theBarIsCutAtTheChapters() {
        assertEquals(listOf(BarSegment(0f, 0.25f), BarSegment(0.25f, 1f)), Chapters.barSegments(chapters, 400_000))
        assertEquals(listOf(BarSegment(0f, 1f)), Chapters.barSegments(emptyList(), 400_000))
        assertEquals(listOf(BarSegment(0f, 1f)), Chapters.barSegments(chapters, 0))
        assertNull(Chapters.ownTitle(chapters[0].title))
        assertEquals("Opening", Chapters.ownTitle(chapters[1].title))
        assertEquals(1, Chapters.at(chapters.map { it.startMs }, 200_000))
    }

    @Test
    fun aPreviewPictureIsCutOutOfItsSheet() {
        val trickplay = TvV1Trickplay(10, 30, 5, 5, 160, 90)
        val tile = PreviewPictures.tile(trickplay, 265_000)
        assertEquals(2, tile.sheetIndex)
        assertEquals(160, tile.x)
        assertEquals(0, tile.y)
        assertTrue(PreviewPictures.fits(tile, 800, 450))
        assertFalse(PreviewPictures.fits(tile, 300, 450))
    }

    @Test
    fun markersMakeSkipButtonsAndTheEndCard() {
        val markers = listOf(TvV1PlaybackMarker(1, 10_000, 90_000), TvV1PlaybackMarker(2, 300_000, 400_000))
        val segments = Markers.skipSegments(markers, null)
        assertEquals("intro", Markers.active(segments, 20_000)?.kind)
        assertNull(Markers.active(segments, 100_000))
        assertNull(Markers.automaticSkipTarget(20_000, markers, null))
        assertEquals(300_000L, Markers.creditsStart(markers, null))
        assertTrue(Markers.endCardDue(true, false, 300_000, 310_000, false))
        assertFalse(Markers.endCardDue(true, false, 300_000, 310_000, true))
        assertTrue(Markers.endCardDue(true, true, 300_000, 400_000, true))
        assertFalse(Markers.endCardDue(false, true, null, 400_000, false))
    }

    private fun asset(id: Long, previous: Long?, next: Long?) =
        TvV1PlaybackAssetInfo(id, 1, "Show", 1, null, null, null, null, null, previous, next)

    @Test
    fun theNextEpisodeIsTheOneTheServerNames() = runBlocking {
        val known = mapOf(2L to asset(2, 1, 3), 3L to asset(3, 2, null))
        val found = loadNeighbours(2) { known.getValue(it) }
        assertEquals(3L, found.next?.mediaAssetId)
        assertNull(found.previous)
    }

    @Test
    fun offsetAndTempoStayInTheServersLimits() {
        assertEquals(10_000, AudioSyncMath.stepOffset(10_000, 1))
        assertEquals(-10_000, AudioSyncMath.stepOffset(-9_995, -1))
        assertEquals(1.10, AudioSyncMath.stepTempo(1.10, 1), 0.0)
        assertEquals(TwoPointResult.TooClose, AudioSyncMath.twoPoint(SyncPoint(0, AudioSync()), SyncPoint(30_000, AudioSync())))
        assertEquals("100 %", AudioSyncMath.tempoText(1.0, Locale.GERMANY))
        assertEquals("95,9 %", AudioSyncMath.tempoText(0.959, Locale.GERMANY))
        assertEquals(SubtitleShift.MAX_MS, SubtitleShift.step(SubtitleShift.MAX_MS, 1))
    }

    @Test
    fun subtitlesAreShiftedInTheirText() {
        val vtt = "WEBVTT\n\n00:01.500 --> 00:02.000 line:90%\nHi"
        assertEquals("WEBVTT\n\n00:00:02.000 --> 00:00:02.500 line:90%\nHi", SubtitleShift.apply(vtt, 500))
        assertTrue(SubtitleShift.apply(vtt, -5_000).contains("00:00:00.000 --> 00:00:00.000"))
    }

    @Test
    fun times() {
        assertEquals("9:42", TimeText.time(582_000))
        assertEquals("1:00:05", TimeText.time(3_605_000))
        assertEquals("-22:28", TimeText.remaining(92_000, 1_440_000))
        assertEquals("1,0×", TimeText.speed(1f, Locale.GERMANY))
        assertEquals("1.25×", TimeText.speed(1.25f, Locale.US))
    }

    @Test
    fun gestures() {
        val taps = SkipTaps()
        assertEquals(10_000L, taps.add(1, 0))
        assertEquals(20_000L, taps.add(1, 500))
        assertEquals(10_000L, taps.add(1, 2_000))
        assertFalse(taps.continues(-1, 2_100))
        assertEquals(160_000L, Gestures.seekTarget(100_000, 400f, 800f, 1_000_000))
        assertEquals(0L, Gestures.seekTarget(10_000, -800f, 800f, 1_000_000))
        assertTrue(Gestures.fillAfterPinch(1.3f, false))
        assertFalse(Gestures.fillAfterPinch(1.02f, false))
        assertTrue(Gestures.inEdge(5f, 200f, 800f, 400f, 30f, 20f))
    }

    @Test
    fun oneSwipeCoversTheWholeLevel() {
        assertEquals(180f, Gestures.levelTravel(400f, 0f), 0.01f)
        assertEquals(315f, Gestures.levelTravel(100f, 315f), 0f)
        assertEquals(1f, Gestures.levelMove(0f, -180f, 180f), 0f)
        assertEquals(0.5f, Gestures.levelMove(0.5f, 0f, 180f), 0f)
        assertEquals(0f, Gestures.levelMove(0.5f, 1_000f, 180f), 0f)
        assertEquals(0.5f, Gestures.levelMove(1f, 90f, 180f), 0.001f)
    }

    @Test
    fun pullingPastTheBottomIsAutomatic() {
        val floor = -Gestures.AUTOMATIC_SHARE
        var place = Gestures.levelMove(0.1f, 10f, 100f, floor)
        assertEquals(0f, Gestures.brightnessLevel(place)!!, 0.001f)
        place = Gestures.levelMove(place, 11f, 100f, floor)
        assertEquals(0f, Gestures.brightnessLevel(place)!!, 0f)
        place = Gestures.levelMove(place, 500f, 100f, floor)
        assertNull(Gestures.brightnessLevel(place))
        // Pulling up leaves it at once, at nothing, and goes on from there.
        place = Gestures.levelMove(place, -2f, 100f, floor)
        assertEquals(0f, Gestures.brightnessLevel(place)!!, 0f)
        place = Gestures.levelMove(place, -30f, 100f, floor)
        assertEquals(0.2f, Gestures.brightnessLevel(place)!!, 0.001f)
    }

    @Test
    fun theShownBrightnessFollowsTheEye() {
        assertEquals(0.2176f, Gestures.windowBrightness(0.5f), 0.001f)
        assertEquals(0.5f, Gestures.brightnessSeen(Gestures.windowBrightness(0.5f)), 0.001f)
        assertEquals(1f, Gestures.windowBrightness(1f), 0f)
        assertEquals(0f, Gestures.brightnessSeen(0f), 0f)
    }

    @Test
    fun codecsAreOnlyThoseWithADecoder() {
        val claimed = DeviceCodecs.of(setOf("video/avc", "audio/mp4a-latm"))
        assertEquals(listOf("h264"), claimed.videoCodecs)
        assertTrue("hls" in claimed.containers)
    }

    @Test
    fun aThreeLetterLanguageIsNamedLikeTheTwoLetterOne() {
        fun name(code: String) = Tracks.languageName(TvV1PlaybackTrack("s1", 2, code, null, 6, true, false, true, true), Locale.GERMAN)
        assertEquals("Deutsch", name("ger"))
        assertEquals("Deutsch", name("deu"))
        assertEquals("Japanisch", name("ja"))
    }

    @Test
    fun theSkipStepFollowsTheSetting() {
        var step = 5_000L
        val taps = SkipTaps { step }
        assertEquals(5_000L, taps.add(1, 0))
        assertEquals(10_000L, taps.add(1, 100))
        step = 30_000L
        assertEquals(30_000L, taps.add(-1, 200))
    }
}
