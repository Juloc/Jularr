package de.juloc.jularr.tv

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class TvV1PlaybackCapabilitiesTest {
    private fun hardware(vararg types: String) = TvDecoder("OMX.vendor.decoder", types.toList(), softwareOnly = false)
    private fun software(vararg types: String) = TvDecoder("c2.android.decoder", types.toList(), softwareOnly = true)

    @Test fun videoCountsWithAHardwareDecoderAndH264Always() {
        val claimed = TvV1PlaybackCapabilities.of(
            listOf(
                hardware("video/hevc"),
                software("video/avc", "video/av01", "video/x-vnd.on2.vp9"),
                software("audio/mp4a-latm"),
            ),
        )
        assertEquals(listOf("h264", "hevc"), claimed.videoCodecs)
        assertEquals(listOf("aac"), claimed.audioCodecs)
        assertTrue("hls" in claimed.containers)
    }

    @Test fun aDeviceWithoutHardwareVideoClaimsWhatItHas() {
        val claimed = TvV1PlaybackCapabilities.of(listOf(software("video/avc", "video/av01"), hardware("audio/ac3")))
        assertEquals(listOf("h264", "av1"), claimed.videoCodecs)
        assertFalse("hls" in claimed.containers)
    }

    @Test fun olderAndroidTellsSoftwareDecodersByName() {
        assertTrue(TvV1PlaybackCapabilities.isSoftwareName("OMX.google.hevc.decoder"))
        assertTrue(TvV1PlaybackCapabilities.isSoftwareName("c2.android.av1.decoder"))
        assertFalse(TvV1PlaybackCapabilities.isSoftwareName("OMX.amlogic.hevc.decoder"))
    }
}
