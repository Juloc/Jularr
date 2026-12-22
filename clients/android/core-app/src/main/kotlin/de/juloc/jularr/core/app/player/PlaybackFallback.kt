package de.juloc.jularr.core.app.player

import de.juloc.jularr.core.api.playback.TvPlaybackV1Capabilities
import de.juloc.jularr.core.app.storage.JsonFiles

/** What the player reported when it stopped: the Media3 error code and the MIME type of the format it was decoding. */
data class PlaybackFailure(val errorCode: Int, val mimeType: String?)

sealed interface FallbackStep {
    /** Start a new session without [codec] (a server codec name such as `hevc`), from the last position. */
    data class RetryWithout(val codec: String) : FallbackStep

    data object ShowError : FallbackStep
}

/**
 * Decides what to do when playback fails: convert on the server once per file, else show the error. What failed is kept per
 * file in [files]; a codec counts as broken only after several files, and an app update tries everything again.
 */
class PlaybackFallback(private val files: JsonFiles, private val appVersion: Long) {
    private var remembered: Map<String, Set<Long>> = emptyMap()
    private val failedInThisRun: MutableSet<String> = linkedSetOf()
    private var loaded = false

    fun load() {
        if (loaded) return
        loaded = true
        remembered = parse(files.read(FAILED_FILE), appVersion)
    }

    fun remember(codec: String, mediaAssetId: Long) {
        failedInThisRun += codec
        remembered = remembered + (codec to remembered[codec].orEmpty() + mediaAssetId)
        files.write(FAILED_FILE, format(remembered, appVersion))
    }

    /** The server could not play with what was left: what was remembered is worth less than a new try. */
    fun forget() {
        failedInThisRun.clear()
        remembered = emptyMap()
        files.write(FAILED_FILE, format(remembered, appVersion))
    }

    /** The codecs a request for this file does not claim. */
    fun excluded(mediaAssetId: Long): Set<String> = failedInThisRun + excluded(remembered, mediaAssetId)

    companion object {
        /** Media3's decoder errors: PlaybackException 4001 (init failed) to 4005 (format unsupported). */
        private val decoderErrors = 4001..4005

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

        private const val FAILED_FILE = "failed-files.txt"
        private const val FILES_FOR_A_CODEC = 3

        fun excluded(remembered: Map<String, Set<Long>>, mediaAssetId: Long): Set<String> =
            remembered.filterValues { mediaAssetId in it || it.size >= FILES_FOR_A_CODEC }.keys

        /** First line the app version, then one "codec file" per line; anything else is ignored. */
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

        fun decide(failure: PlaybackFailure, alreadyRetried: Boolean): FallbackStep {
            if (alreadyRetried || failure.errorCode !in decoderErrors) return FallbackStep.ShowError
            val codec = failure.mimeType?.lowercase()?.let(codecByMime::get) ?: return FallbackStep.ShowError
            if (codec in conversionTargets) return FallbackStep.ShowError
            return FallbackStep.RetryWithout(codec)
        }

        fun without(capabilities: TvPlaybackV1Capabilities, codecs: Set<String>): TvPlaybackV1Capabilities =
            capabilities.copy(
                videoCodecs = capabilities.videoCodecs.filterNot { it in codecs },
                audioCodecs = capabilities.audioCodecs.filterNot { it in codecs },
            )
    }
}
