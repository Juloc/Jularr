package de.juloc.jularr.core.app.player

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class SubtitleCuesTest {
    private val vtt = "\uFEFFWEBVTT\r\nKind: captions\r\n\r\nNOTE a note\r\nwith --> inside\r\n\r\nSTYLE\r\n::cue { color: red }\r\n\r\n" +
        "1\r\n00:01.000 --> 00:03.000 line:90%\r\n<i>Hallo</i> <c.yellow>du</c>\r\n\r\n" +
        "00:00:02.000 --> 00:00:04.000\r\nA &amp; B &lt;C&gt;&nbsp;&amp;lt;\r\nzweite Zeile\r\n\r\n01:00:00.000 --> 01:00:01.000\r\n<b></b>\r\n"

    @Test
    fun webVttBecomesPlainCues() {
        assertEquals(
            listOf(
                SubtitleCue(1_000, 3_000, "Hallo du"),
                SubtitleCue(2_000, 4_000, "A & B <C>\u00A0&lt;\nzweite Zeile"),
            ),
            WebVtt.parse(vtt),
        )
        assertEquals(3_600_000L, WebVtt.parse("WEBVTT\n\n1:00:00.000 --> 1:00:01.000\nx").single().startMs)
        assertTrue(WebVtt.parse("WEBVTT\n").isEmpty())
    }

    @Test
    fun cuesAreFoundByPositionWithAShift() {
        val list = CueList(WebVtt.parse("WEBVTT\n\n00:01.000 --> 00:10.000\nlang\n\n00:02.000 --> 00:03.000\nkurz\n\n00:20.000 --> 00:21.000\nspät"))
        assertEquals("", list.textAt(999))
        assertEquals("lang", list.textAt(1_000))
        assertEquals("lang\nkurz", list.textAt(2_500))
        assertEquals("lang", list.textAt(9_999))
        assertEquals("", list.textAt(10_000))
        assertEquals("", list.textAt(1_200, shiftMs = 500))
        assertEquals("lang", list.textAt(1_500, shiftMs = 500))
        assertEquals("lang", list.textAt(600, shiftMs = -500))
    }

    @Test
    fun theNextChangeIsTheNextStartOrEnd() {
        val list = CueList(listOf(SubtitleCue(1_000, 3_000, "a"), SubtitleCue(2_000, 2_500, "b")))
        assertEquals(1_000L, list.nextChange(0))
        assertEquals(2_000L, list.nextChange(1_000))
        assertEquals(2_500L, list.nextChange(2_000))
        assertEquals(3_000L, list.nextChange(2_500))
        assertNull(list.nextChange(3_000))
        assertEquals(1_500L, list.nextChange(0, shiftMs = 500))
        assertNull(CueList().nextChange(0))
    }

    @Test
    fun partsKeepACueOnce() {
        val first = SubtitleCue(1_000, 2_000, "a")
        val merged = CueList(listOf(first)).plus(listOf(SubtitleCue(5_000, 6_000, "c"), first, SubtitleCue(1_000, 2_000, "b")))
        assertEquals(listOf("a", "b", "c"), merged.cues.map { it.text })
    }

    @Test
    fun theNextPartIsDueAMinuteBeforeTheEnd() {
        val parts = SubtitleParts()
        assertFalse(parts.isStarted)
        assertEquals(0L, parts.dueInMs(100_000))
        assertEquals(100_000L, parts.askAt(100_000))
        parts.add(100_000, 400_000, emptyList())
        assertTrue(parts.isStarted)
        assertTrue(parts.covers(70_000))
        assertFalse(parts.covers(69_999))
        assertEquals(240_000L, parts.dueInMs(100_000))
        assertEquals(0L, parts.dueInMs(340_000))
        assertEquals(400_000L, parts.askAt(340_000))
        // A jump outside is asked for where the player is.
        assertEquals(0L, parts.dueInMs(900_000))
        assertEquals(900_000L, parts.askAt(900_000))
        // The next part joins the known one.
        parts.add(400_000, 700_000, emptyList())
        assertEquals(540_000L, parts.dueInMs(100_000))
    }

    @Test
    fun aWholeTrackNeedsNothingMore() {
        val parts = SubtitleParts()
        parts.add(100_000, null, listOf(SubtitleCue(1_000, 2_000, "a")))
        assertTrue(parts.covers(0))
        assertNull(parts.dueInMs(5_000_000))
        assertEquals("a", parts.cues.textAt(1_500))
    }
}
