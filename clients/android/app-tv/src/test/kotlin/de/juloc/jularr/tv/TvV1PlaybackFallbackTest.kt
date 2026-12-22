package de.juloc.jularr.tv

import androidx.media3.common.PlaybackException
import de.juloc.jularr.core.api.playback.TvPlaybackV1Capabilities
import org.junit.Test
import org.junit.Assert.assertEquals
import java.nio.file.Files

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
            TvPlaybackFallback.RetryWithout("hevc", fileOnly = true),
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
    fun formatsTheServerConvertsToAreNeverLeftOut() {
        assertEquals(TvPlaybackFallback.ShowError, decide(PlaybackException.ERROR_CODE_DECODING_FAILED, "video/avc"))
        assertEquals(TvPlaybackFallback.ShowError, decide(PlaybackException.ERROR_CODE_DECODER_INIT_FAILED, "audio/mp4a-latm"))
        assertEquals(mapOf("hevc" to setOf(1L)), TvV1PlaybackFallback.parse("7\nh264 1\naac 1\nhevc 1", 7))
    }

    @Test
    fun aCodecIsLeftOutForTheFailedFileAndForAllOnlyAfterThreeFiles() {
        val two = mapOf("hevc" to setOf(1L, 2L))
        assertEquals(setOf("hevc"), TvV1PlaybackFallback.excluded(two, 1))
        assertEquals(emptySet<String>(), TvV1PlaybackFallback.excluded(two, 9))
        assertEquals(setOf("hevc"), TvV1PlaybackFallback.excluded(mapOf("hevc" to setOf(1L, 2L, 3L)), 9))
    }

    @Test
    fun aDolbyVisionFailureCountsForItsFileAlone() {
        val directory = Files.createTempDirectory("fallback").toFile()
        val files = TvJsonFiles(directory)
        TvV1PlaybackFallback.forget(files, 7)
        for (id in 101L..103L) {
            TvV1PlaybackFallback.remember(files, 7, TvPlaybackFallback.RetryWithout("hevc", fileOnly = true), id)
        }
        assertEquals(setOf("hevc"), TvV1PlaybackFallback.excluded(101))
        assertEquals(emptySet<String>(), TvV1PlaybackFallback.excluded(200))
        assertEquals(emptyMap<String, Set<Long>>(), TvV1PlaybackFallback.parse(files.read("failed-files.txt"), 7))

        // A plain HEVC failure still counts for every file of this run, and is written down.
        TvV1PlaybackFallback.remember(files, 7, TvPlaybackFallback.RetryWithout("hevc"), 104)
        assertEquals(setOf("hevc"), TvV1PlaybackFallback.excluded(200))
        assertEquals(mapOf("hevc" to setOf(104L)), TvV1PlaybackFallback.parse(files.read("failed-files.txt"), 7))

        TvV1PlaybackFallback.forget(files, 7)
        assertEquals(emptySet<String>(), TvV1PlaybackFallback.excluded(101))
        directory.deleteRecursively()
    }

    @Test
    fun aRefusedSoundOutputFallsBackToStereo() {
        fun surround(code: Int, mime: String?) = TvV1PlaybackFallback.decide(TvPlaybackFailure(code, mime), alreadyRetried = true, surround = true)
        assertEquals(TvPlaybackFallback.RetryStereo, surround(PlaybackException.ERROR_CODE_AUDIO_TRACK_INIT_FAILED, "audio/ac3"))
        assertEquals(TvPlaybackFallback.RetryStereo, surround(PlaybackException.ERROR_CODE_AUDIO_TRACK_WRITE_FAILED, null))
        assertEquals(TvPlaybackFallback.RetryStereo, surround(PlaybackException.ERROR_CODE_DECODING_FORMAT_UNSUPPORTED, "audio/true-hd"))
        assertEquals(TvPlaybackFallback.ShowError, decide(PlaybackException.ERROR_CODE_AUDIO_TRACK_INIT_FAILED, "audio/ac3"))

        TvV1PlaybackFallback.rememberStereo(301)
        assertEquals(true, TvV1PlaybackFallback.stereoOnly(301))
        assertEquals(false, TvV1PlaybackFallback.stereoOnly(302))
    }

    @Test
    fun failedFilesAreReadBackUntilTheAppIsUpdated() {
        val failed = mapOf("hevc" to setOf(1L, 2L), "eac3" to setOf(2L))
        assertEquals(failed, TvV1PlaybackFallback.parse(TvV1PlaybackFallback.format(failed, 7), 7))
        assertEquals(emptyMap<String, Set<Long>>(), TvV1PlaybackFallback.parse(TvV1PlaybackFallback.format(failed, 7), 8))
        assertEquals(emptyMap<String, Set<Long>>(), TvV1PlaybackFallback.parse(null, 7))
        assertEquals(emptyMap<String, Set<Long>>(), TvV1PlaybackFallback.parse("7\nrm -rf\nhevc x", 7))
    }
}
