package de.juloc.jularr.core.player.subtitles

import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File

class PictureSubtitlesTest {
    private fun bytes(vararg values: Int) = ByteArray(values.size) { values[it].toByte() }

    /** A PGS presentation segment for a 1920 by 1080 picture that shows [objects] objects. */
    private fun composition(objects: Int) =
        bytes(0x16, 0x00, 0x0B, 0x07, 0x80, 0x04, 0x38, 0x10, 0x00, 0x01, 0x00, 0x00, 0x00, objects, 0x80, 0x00, 0x00)

    @Test fun aDisplaySetWithoutObjectsOnlyClears() {
        assertTrue(PictureSignals.isPgsClear(composition(0)))
        assertFalse(PictureSignals.isPgsClear(composition(1)))
        assertFalse(PictureSignals.isPgsClear(bytes(0x80, 0x00, 0x00)))
        assertFalse(PictureSignals.isPgsClear(bytes(0x16, 0x00)))
    }

    @Test fun aVobSubPacketSaysWhenItGoesAway() {
        // Size, place of the control sequences, then: show at once, and stop after 176 steps.
        val packet = bytes(
            0x00, 0x10, 0x00, 0x04,
            0x00, 0x00, 0x00, 0x0A, 0x01, 0xFF,
            0x00, 0xB0, 0x00, 0x0A, 0x02, 0xFF,
        )
        assertEquals(176 * 1024L / 90, PictureSignals.vobsubStopMs(packet))
        assertNull(PictureSignals.vobsubStopMs(bytes(0x00, 0x02)))
    }

    @Test fun aPictureStaysUntilTheNextPacketAndNoLongerThanAllowed() {
        val timeline = pictureTimeline(
            listOf(
                PictureSample(0, 1_000),
                PictureSample(1, 3_000, isClear = true),
                PictureSample(2, 10_000, stopAfterMs = 2_000),
                PictureSample(3, 20_000),
            ),
            longestMs = 10_000,
        )
        assertEquals(0, timeline.activeAt(2_999).single().value)
        assertTrue(timeline.activeAt(3_000).isEmpty())
        assertEquals(2, timeline.activeAt(11_999).single().value)
        assertTrue(timeline.activeAt(12_000).isEmpty())
        assertEquals(3, timeline.activeAt(29_999).single().value)
        assertTrue(timeline.activeAt(30_000).isEmpty())
        assertEquals(3, timeline.size)
    }

    @Test fun theStoreKeepsPicturesInItsFileWithinItsBounds() {
        val file = File.createTempFile("pictures", ".bin")
        val store = PictureSampleStore(file, maxBytes = 10, maxSamples = 3)
        assertEquals(0, store.add(bytes(1, 2, 3, 4)))
        assertNull("over the byte bound", store.add(ByteArray(7)))
        assertEquals(1, store.add(bytes(5, 6, 9, 9), length = 2))
        assertEquals(2, store.add(bytes(7)))
        assertNull("over the count bound", store.add(bytes(8)))
        assertArrayEquals(bytes(5, 6), store.read(1))
        assertArrayEquals(bytes(1, 2, 3, 4), store.read(0))
        assertEquals(7L, file.length())
        store.close()
        assertFalse(file.exists())
        assertNull(store.read(0))
    }
}
