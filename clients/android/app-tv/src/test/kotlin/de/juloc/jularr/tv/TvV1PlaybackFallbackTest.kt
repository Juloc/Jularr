package de.juloc.jularr.tv

import androidx.media3.common.PlaybackException
import de.juloc.jularr.core.api.playback.TvPlaybackV1Capabilities
import org.junit.Test
import org.junit.Assert.assertEquals

class TvV1PlaybackFallbackTest {
    private fun decide(code: Int, mime: String?, retried: Boolean = false) =
        TvV1PlaybackFallback.decide(TvPlaybackFailure(code, mime), retried)

    @Test
    fun decodingFailureOfHevcRetriesWithoutHevc() {
        assertEquals(
            TvPlaybackFallback.RetryWithout("hevc"),
            decide(PlaybackException.ERROR_CODE_DECODING_FAILED, "video/hevc"),
        )
    }

    @Test
    fun decoderInitFailureOfAudioRetriesWithoutThatCodec() {
        assertEquals(
            TvPlaybackFallback.RetryWithout("eac3"),
            decide(PlaybackException.ERROR_CODE_DECODER_INIT_FAILED, "audio/eac3"),
        )
    }

    @Test
    fun dolbyVisionRetriesWithoutHevc() {
        assertEquals(
            TvPlaybackFallback.RetryWithout("hevc"),
            decide(PlaybackException.ERROR_CODE_DECODER_INIT_FAILED, "video/dolby-vision"),
        )
    }

    @Test
    fun secondFailureShowsTheError() {
        assertEquals(
            TvPlaybackFallback.ShowError,
            decide(PlaybackException.ERROR_CODE_DECODING_FAILED, "video/hevc", retried = true),
        )
    }

    @Test
    fun networkErrorShowsTheError() {
        assertEquals(
            TvPlaybackFallback.ShowError,
            decide(PlaybackException.ERROR_CODE_IO_NETWORK_CONNECTION_FAILED, "video/hevc"),
        )
    }

    @Test
    fun unknownOrMissingFormatShowsTheError() {
        assertEquals(TvPlaybackFallback.ShowError, decide(PlaybackException.ERROR_CODE_DECODING_FAILED, null))
        assertEquals(TvPlaybackFallback.ShowError, decide(PlaybackException.ERROR_CODE_DECODING_FAILED, "video/x-unknown"))
    }

    @Test
    fun failedCodecIsRemovedFromTheCapabilities() {
        val caps = TvPlaybackV1Capabilities(listOf("mp4"), listOf("h264", "hevc"), listOf("aac", "eac3"))
        val result = TvV1PlaybackFallback.without(caps, setOf("hevc", "eac3"))
        assertEquals(listOf("h264"), result.videoCodecs)
        assertEquals(listOf("aac"), result.audioCodecs)
        assertEquals(listOf("mp4"), result.containers)
    }

    @Test
    fun failedCodecsFromAnEarlierRunAreReadBackAndUnknownLinesAreIgnored() {
        assertEquals(setOf("hevc", "eac3"), TvV1PlaybackFallback.parseFailed("hevc\n eac3 \nrm -rf\n\n"))
        assertEquals(emptySet<String>(), TvV1PlaybackFallback.parseFailed(null))
    }
}
