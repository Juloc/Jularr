package de.juloc.jularr.tv

import androidx.media3.common.PlaybackException
import de.juloc.jularr.core.api.playback.TvPlaybackV1Capabilities

/** What the player reported when it stopped: the Media3 error code and the MIME type of the format it was decoding. */
data class TvPlaybackFailure(val errorCode: Int, val mimeType: String?)

internal sealed interface TvPlaybackFallback {
    /**
     * Start a new session without [codec] (a server codec name such as `hevc`), from the last position.
     * With [fileOnly] the failure says nothing about other files in that codec.
     */
    data class RetryWithout(val codec: String, val fileOnly: Boolean = false) : TvPlaybackFallback

    /** The sound output refused what it claimed to take: start again for stereo. */
    object RetryStereo : TvPlaybackFallback

    /** Show the error page. */
    object ShowError : TvPlaybackFallback
}

/** Decides what to do when playback fails: convert on the server once per asset, else show the error. */
internal object TvV1PlaybackFallback {
    private val decoderErrors = setOf(
        PlaybackException.ERROR_CODE_DECODER_INIT_FAILED,
        PlaybackException.ERROR_CODE_DECODER_QUERY_FAILED,
        PlaybackException.ERROR_CODE_DECODING_FAILED,
        PlaybackException.ERROR_CODE_DECODING_FORMAT_EXCEEDS_CAPABILITIES,
        PlaybackException.ERROR_CODE_DECODING_FORMAT_UNSUPPORTED,
    )

    private val audioOutputErrors = setOf(
        PlaybackException.ERROR_CODE_AUDIO_TRACK_INIT_FAILED,
        PlaybackException.ERROR_CODE_AUDIO_TRACK_WRITE_FAILED,
        PlaybackException.ERROR_CODE_AUDIO_TRACK_OFFLOAD_INIT_FAILED,
        PlaybackException.ERROR_CODE_AUDIO_TRACK_OFFLOAD_WRITE_FAILED,
    )

    private val codecByMime = mapOf(
        "video/avc" to "h264",
        "video/hevc" to "hevc",
        // The files the server lists as hevc report this type when they carry Dolby Vision.
        "video/dolby-vision" to "hevc",
        "video/x-vnd.on2.vp9" to "vp9",
        "video/x-vnd.on2.vp8" to "vp8",
        "video/av01" to "av1",
        "video/mp4v-es" to "mpeg4",
        "audio/mp4a-latm" to "aac",
        "audio/mpeg" to "mp3",
        "audio/opus" to "opus",
        "audio/vorbis" to "vorbis",
        "audio/flac" to "flac",
        "audio/ac3" to "ac3",
        "audio/eac3" to "eac3",
    )

    /** What the server converts to. Leaving one of these out would leave nothing it could send. */
    private val conversionTargets = setOf("h264", "aac")

    /** Files that failed per codec. In this run one failure counts for the codec, later only [FILES_FOR_A_CODEC]. */
    private var remembered: Map<String, Set<Long>> = emptyMap()
    private val failedInThisRun: MutableSet<String> = linkedSetOf()
    private var loaded = false
    /** Dolby Vision failures: hevc is left out for these files alone, until the app is closed. */
    private val failedAlone: MutableMap<Long, String> = hashMapOf()

    /** Files whose surround sound the output refused: stereo until the app is closed, as the output can change. */
    private val stereoFiles: MutableSet<Long> = hashSetOf()

    fun rememberStereo(mediaAssetId: Long) {
        stereoFiles += mediaAssetId
    }

    fun stereoOnly(mediaAssetId: Long): Boolean = mediaAssetId in stereoFiles

    /** Reads what failed on this TV in earlier runs, once per app run. */
    fun load(files: TvJsonFiles, appVersion: Long) {
        if (loaded) return
        loaded = true
        remembered = parse(files.read(FAILED_FILE), appVersion)
    }

    fun remember(files: TvJsonFiles, appVersion: Long, failure: TvPlaybackFallback.RetryWithout, mediaAssetId: Long) {
        val codec = failure.codec
        if (failure.fileOnly) {
            failedAlone[mediaAssetId] = codec
            return
        }
        failedInThisRun += codec
        remembered = remembered + (codec to remembered[codec].orEmpty() + mediaAssetId)
        files.write(FAILED_FILE, format(remembered, appVersion))
    }

    /** The server could not play with what was left: what was remembered is worth less than a new try. */
    fun forget(files: TvJsonFiles, appVersion: Long) {
        failedInThisRun.clear()
        failedAlone.clear()
        stereoFiles.clear()
        remembered = emptyMap()
        files.write(FAILED_FILE, format(remembered, appVersion))
    }

    /** The codecs a request for this file does not claim. */
    fun excluded(mediaAssetId: Long): Set<String> =
        failedInThisRun + excluded(remembered, mediaAssetId) + listOfNotNull(failedAlone[mediaAssetId])

    fun excluded(remembered: Map<String, Set<Long>>, mediaAssetId: Long): Set<String> =
        remembered.filterValues { mediaAssetId in it || it.size >= FILES_FOR_A_CODEC }.keys

    /** First line the app version (an update tries again), then one "codec file" per line; anything else is ignored. */
    fun parse(text: String?, appVersion: Long): Map<String, Set<Long>> {
        val lines = text?.lines().orEmpty()
        if (lines.firstOrNull()?.toLongOrNull() != appVersion) return emptyMap()
        return lines.drop(1).mapNotNull { line ->
            val codec = line.substringBefore(' ')
            val file = line.substringAfter(' ', "").toLongOrNull()
            if (file == null || codec !in codecByMime.values || codec in conversionTargets) null else codec to file
        }.groupBy({ it.first }, { it.second }).mapValues { it.value.toSet() }
    }

    fun format(remembered: Map<String, Set<Long>>, appVersion: Long): String =
        (listOf("$appVersion") + remembered.flatMap { (codec, ids) -> ids.map { "$codec $it" } }).joinToString("\n")

    private const val FAILED_FILE = "failed-files.txt"
    private const val FILES_FOR_A_CODEC = 3

    /** [surround] says the session asked for surround sound; without it there is no stereo to fall back to. */
    fun decide(failure: TvPlaybackFailure, alreadyRetried: Boolean, surround: Boolean = false): TvPlaybackFallback {
        if (surround && (failure.errorCode in audioOutputErrors ||
                failure.errorCode in decoderErrors && failure.mimeType?.startsWith("audio/") == true)
        ) {
            return TvPlaybackFallback.RetryStereo
        }
        if (alreadyRetried || failure.errorCode !in decoderErrors) return TvPlaybackFallback.ShowError
        val mime = failure.mimeType?.lowercase()
        val codec = mime?.let(codecByMime::get) ?: return TvPlaybackFallback.ShowError
        if (codec in conversionTargets) return TvPlaybackFallback.ShowError
        return TvPlaybackFallback.RetryWithout(codec, fileOnly = mime == "video/dolby-vision")
    }

    fun without(capabilities: TvPlaybackV1Capabilities, codecs: Set<String>): TvPlaybackV1Capabilities =
        capabilities.copy(
            videoCodecs = capabilities.videoCodecs.filterNot { it in codecs },
            audioCodecs = capabilities.audioCodecs.filterNot { it in codecs },
        )
}
