package de.juloc.jularr.core.player.subtitles

import androidx.annotation.OptIn
import androidx.media3.common.MimeTypes
import androidx.media3.common.text.Cue
import androidx.media3.common.util.UnstableApi
import androidx.media3.extractor.text.SubtitleParser
import androidx.media3.extractor.text.pgs.PgsParser
import androidx.media3.extractor.text.vobsub.VobsubParser

/** Decodes one picture when it is due. One thread at a time. */
@OptIn(UnstableApi::class)
class PictureDecoder(private val track: PictureTrack) {
    private val parser: SubtitleParser =
        if (track.mimeType == MimeTypes.APPLICATION_PGS) PgsParser() else VobsubParser(track.initialization)

    /** Each cue carries its bitmap and its place as fractions of the picture. */
    fun decode(sample: Int): List<Cue> {
        val bytes = track.sample(sample) ?: return emptyList()
        var cues = emptyList<Cue>()
        parser.parse(bytes, 0, bytes.size, SubtitleParser.OutputOptions.allCues()) { group -> cues = group.cues }
        return cues.filter { it.bitmap != null }
    }
}
