package de.juloc.jularr.tv

import androidx.media3.common.PlaybackException
import de.juloc.jularr.core.api.playback.TvPlaybackV1Capabilities

/** What the player reported when it stopped: the Media3 error code and the MIME type of the format it was decoding. */
data class TvPlaybackFailure(val errorCode: Int, val mimeType: String?)

internal sealed interface TvPlaybackFallback {
    /** Start a new session without [codec] (a server codec name such as `hevc`), from the last position. */
    data class RetryWithout(val codec: String) : TvPlaybackFallback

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

    /** Codecs that failed on this TV; session requests do not claim them, so a later start is converted at once. */
    val failedCodecs: MutableSet<String> = linkedSetOf()
    private var loaded = false

    /** Reads the codecs that failed on this TV in earlier runs, once per app run. */
    fun load(files: TvJsonFiles) {
        if (loaded) return
        loaded = true
        failedCodecs += parseFailed(files.read(FAILED_FILE))
    }

    /** Keeps [codec] out of later requests, also after a restart of the app. */
    fun remember(files: TvJsonFiles, codec: String) {
        failedCodecs += codec
        files.write(FAILED_FILE, failedCodecs.joinToString("\n"))
    }

    /** Only known codec names count, so a damaged file cannot hide anything else. */
    fun parseFailed(text: String?): Set<String> =
        text?.lineSequence()?.map { it.trim() }?.filter { it in codecByMime.values }?.toSet().orEmpty()

    private const val FAILED_FILE = "failed-codecs.txt"

    fun decide(failure: TvPlaybackFailure, alreadyRetried: Boolean): TvPlaybackFallback {
        if (alreadyRetried || failure.errorCode !in decoderErrors) return TvPlaybackFallback.ShowError
        val codec = failure.mimeType?.lowercase()?.let(codecByMime::get) ?: return TvPlaybackFallback.ShowError
        return TvPlaybackFallback.RetryWithout(codec)
    }

    fun without(capabilities: TvPlaybackV1Capabilities, codecs: Set<String>): TvPlaybackV1Capabilities =
        capabilities.copy(
            videoCodecs = capabilities.videoCodecs.filterNot { it in codecs },
            audioCodecs = capabilities.audioCodecs.filterNot { it in codecs },
        )
}
