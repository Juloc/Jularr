package de.juloc.jularr.tv

import android.content.Context
import android.media.MediaCodecInfo
import android.media.MediaCodecList
import android.os.Build
import androidx.annotation.OptIn
import androidx.media3.common.AudioAttributes
import androidx.media3.common.C
import androidx.media3.common.util.UnstableApi
import androidx.media3.exoplayer.audio.AudioCapabilities
import de.juloc.jularr.core.api.playback.TvPlaybackV1Capabilities

/** One decoder of this device, as far as the capabilities care. */
internal data class TvDecoder(val name: String, val types: List<String>, val softwareOnly: Boolean)

/**
 * What the current sound output takes: the [passthrough] codecs it decodes itself (server names; `dts` stands for
 * DTS-HD too) and how many channels plain sound may have.
 */
internal data class TvAudioOutput(val passthrough: Set<String>, val pcmChannels: Int)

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

    private val surroundCodecs = setOf("ac3", "eac3", "dts", "truehd")

    /** Asked at every start: a soundbar or receiver can be switched on at any time. */
    @OptIn(UnstableApi::class)
    fun readOutput(context: Context): TvAudioOutput {
        val output = AudioCapabilities.getCapabilities(context, AudioAttributes.DEFAULT, null)
        return outputOf(output::supportsEncoding, output.maxChannelCount)
    }

    @OptIn(UnstableApi::class)
    fun outputOf(supports: (Int) -> Boolean, maxChannelCount: Int): TvAudioOutput {
        val passthrough = buildSet {
            if (supports(C.ENCODING_AC3)) add("ac3")
            if (supports(C.ENCODING_E_AC3) || supports(C.ENCODING_E_AC3_JOC)) add("eac3")
            if (supports(C.ENCODING_DTS) || supports(C.ENCODING_DTS_HD)) add("dts")
            if (supports(C.ENCODING_DOLBY_TRUEHD)) add("truehd")
        }
        // Media3 answers 10 when the device says nothing; that is no promise of surround.
        return TvAudioOutput(passthrough, maxChannelCount.takeIf { it in 3..8 } ?: 2)
    }

    /**
     * What a session is asked for: everything the TV decodes plus what the output takes undecoded. With [stereoOnly],
     * after the output refused the sound, no surround format is claimed and the server sends stereo. With
     * [otherSpeed] nothing the output takes undecoded is claimed, even if the TV could decode it: Media3 would pass it
     * through, and passed-through sound only plays at normal speed.
     */
    fun claim(
        decodable: TvPlaybackV1Capabilities,
        output: TvAudioOutput,
        stereoOnly: Boolean,
        otherSpeed: Boolean = false,
    ): TvPlaybackV1Capabilities {
        if (stereoOnly) return decodable.copy(audioCodecs = decodable.audioCodecs - surroundCodecs, maxAudioChannels = null)
        if (otherSpeed) {
            return decodable.copy(
                audioCodecs = decodable.audioCodecs - output.passthrough,
                maxAudioChannels = output.pcmChannels.takeIf { it > 2 },
            )
        }
        val encodedChannels = when {
            "eac3" in output.passthrough || "truehd" in output.passthrough -> 8
            output.passthrough.isNotEmpty() -> 6
            else -> 0
        }
        return decodable.copy(
            audioCodecs = (decodable.audioCodecs + output.passthrough).distinct(),
            maxAudioChannels = maxOf(output.pcmChannels, encodedChannels).takeIf { it > 2 },
        )
    }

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
