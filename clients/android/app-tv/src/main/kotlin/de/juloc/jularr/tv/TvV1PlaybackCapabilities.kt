package de.juloc.jularr.tv

import android.media.MediaCodecInfo
import android.media.MediaCodecList
import android.os.Build
import de.juloc.jularr.core.api.playback.TvPlaybackV1Capabilities

/** One decoder of this device, as far as the capabilities care. */
internal data class TvDecoder(val name: String, val types: List<String>, val softwareOnly: Boolean)

/**
 * Advertise video/audio codecs with real Android decoder support, rather than pretending
 * every TV can decode every format. The supported containers are handled by Media3 extractors.
 */
internal object TvV1PlaybackCapabilities {
    private val videoCodecs = linkedMapOf(
        "h264" to "video/avc",
        "hevc" to "video/hevc",
        "vp9" to "video/x-vnd.on2.vp9",
        "vp8" to "video/x-vnd.on2.vp8",
        "av1" to "video/av01",
        "mpeg4" to "video/mp4v-es",
    )
    private val audioCodecs = linkedMapOf(
        "aac" to "audio/mp4a-latm",
        "mp3" to "audio/mpeg",
        "opus" to "audio/opus",
        "vorbis" to "audio/vorbis",
        "flac" to "audio/flac",
        "ac3" to "audio/ac3",
        "eac3" to "audio/eac3",
    )

    fun read(): TvPlaybackV1Capabilities = of(
        MediaCodecList(MediaCodecList.REGULAR_CODECS).codecInfos
            .filterNot { it.isEncoder }
            .map { TvDecoder(it.name, it.supportedTypes.map(String::lowercase), isSoftwareOnly(it)) },
    )

    private fun isSoftwareOnly(info: MediaCodecInfo): Boolean =
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) info.isSoftwareOnly else isSoftwareName(info.name)

    /** How Android's own software decoders are called, for the versions that cannot say it. */
    fun isSoftwareName(name: String): Boolean =
        name.startsWith("OMX.google.", ignoreCase = true) || name.startsWith("c2.android.", ignoreCase = true)

    /**
     * A video format counts only with a hardware decoder, because software is too slow on a TV; H.264 counts with any
     * decoder. A device without any hardware video decoder (an emulator) claims all it has.
     */
    fun of(decoders: List<TvDecoder>): TvPlaybackV1Capabilities {
        val hardware = decoders.filterNot { it.softwareOnly }.flatMap { it.types }.toSet()
        val all = decoders.flatMap { it.types }.toSet()
        val fast = if (videoCodecs.values.any { it in hardware }) hardware else all
        val video = videoCodecs.filter { (codec, type) -> type in (if (codec == "h264") all else fast) }.keys.toList()
        val audio = audioCodecs.filterValues { it in all }.keys.toList()
        val containers = listOf("mp4", "mkv", "webm", "ts") +
            if ("h264" in video && "aac" in audio) listOf("hls") else emptyList()
        return TvPlaybackV1Capabilities(containers, video, audio)
    }
}
