package de.juloc.jularr.core.app.player

import android.media.MediaCodecList
import de.juloc.jularr.core.api.playback.TvPlaybackV1Capabilities

/**
 * Only codecs with a real decoder on this device are claimed, so the server converts what would not play. The containers are
 * handled by the Media3 extractors.
 */
object DeviceCodecs {
    private val video = linkedMapOf(
        "h264" to "video/avc",
        "hevc" to "video/hevc",
        "vp9" to "video/x-vnd.on2.vp9",
        "vp8" to "video/x-vnd.on2.vp8",
        "av1" to "video/av01",
        "mpeg4" to "video/mp4v-es",
    )
    private val audio = linkedMapOf(
        "aac" to "audio/mp4a-latm",
        "mp3" to "audio/mpeg",
        "opus" to "audio/opus",
        "vorbis" to "audio/vorbis",
        "flac" to "audio/flac",
        "ac3" to "audio/ac3",
        "eac3" to "audio/eac3",
    )

    fun read(): TvPlaybackV1Capabilities = of(
        MediaCodecList(MediaCodecList.REGULAR_CODECS).codecInfos.asSequence()
            .filterNot { it.isEncoder }
            .flatMap { it.supportedTypes.asSequence() }
            .map { it.lowercase() }
            .toSet(),
    )

    fun of(decoderTypes: Set<String>): TvPlaybackV1Capabilities {
        val videoCodecs = video.filterValues { it in decoderTypes }.keys.toList()
        val audioCodecs = audio.filterValues { it in decoderTypes }.keys.toList()
        val hls = if ("h264" in videoCodecs && "aac" in audioCodecs) listOf("hls") else emptyList()
        return TvPlaybackV1Capabilities(listOf("mp4", "mkv", "webm", "ts") + hls, videoCodecs, audioCodecs)
    }
}
