package de.juloc.jularr.tv

import androidx.media3.common.C
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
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

    private val decodable = TvV1PlaybackCapabilities.of(listOf(hardware("video/avc", "audio/mp4a-latm", "audio/ac3")))

    @Test fun whatTheOutputTakesUndecodedIsClaimedWithSurround() {
        val soundbar = TvV1PlaybackCapabilities.outputOf({ it in setOf(C.ENCODING_AC3, C.ENCODING_E_AC3_JOC, C.ENCODING_DTS) }, 2)
        assertEquals(TvAudioOutput(setOf("ac3", "eac3", "dts"), 2), soundbar)
        val claimed = TvV1PlaybackCapabilities.claim(decodable, soundbar, stereoOnly = false)
        assertEquals(listOf("aac", "ac3", "eac3", "dts"), claimed.audioCodecs)
        assertEquals(8, claimed.maxAudioChannels)
        val receiver = TvV1PlaybackCapabilities.outputOf({ it == C.ENCODING_DOLBY_TRUEHD || it == C.ENCODING_DTS_HD }, 8)
        assertEquals(setOf("dts", "truehd"), receiver.passthrough)
        assertEquals(6, TvV1PlaybackCapabilities.claim(decodable, TvAudioOutput(setOf("ac3"), 2), stereoOnly = false).maxAudioChannels)
    }

    @Test fun plainOutputsAskForTheChannelsTheyHave() {
        // Media3's 10 means the device said nothing.
        for (channels in listOf(2, 10)) {
            val speakers = TvV1PlaybackCapabilities.outputOf({ false }, channels)
            assertEquals(decodable, TvV1PlaybackCapabilities.claim(decodable, speakers, stereoOnly = false))
        }
        assertEquals(6, TvV1PlaybackCapabilities.claim(decodable, TvV1PlaybackCapabilities.outputOf({ false }, 6), stereoOnly = false).maxAudioChannels)
    }

    @Test fun afterARefusedOutputNoSurroundFormatIsClaimed() {
        val claimed = TvV1PlaybackCapabilities.claim(decodable, TvAudioOutput(setOf("eac3"), 8), stereoOnly = true)
        assertEquals(listOf("aac"), claimed.audioCodecs)
        assertNull(claimed.maxAudioChannels)
    }

    @Test fun anotherSpeedClaimsNothingThatWouldBePassedThrough() {
        val output = TvAudioOutput(setOf("ac3", "eac3"), 6)
        val claimed = TvV1PlaybackCapabilities.claim(decodable, output, stereoOnly = false, otherSpeed = true)
        // The TV decodes ac3, but Media3 would still hand it to the output.
        assertEquals(listOf("aac"), claimed.audioCodecs)
        assertEquals(6, claimed.maxAudioChannels)
    }

    @Test fun olderAndroidTellsSoftwareDecodersByName() {
        assertTrue(TvV1PlaybackCapabilities.isSoftwareName("OMX.google.hevc.decoder"))
        assertTrue(TvV1PlaybackCapabilities.isSoftwareName("c2.android.av1.decoder"))
        assertFalse(TvV1PlaybackCapabilities.isSoftwareName("OMX.amlogic.hevc.decoder"))
    }
}
