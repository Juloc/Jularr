package de.juloc.jularr.core.app.player

import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackTrack
import de.juloc.jularr.core.app.media.LanguageCode
import java.util.Locale

/** The sound tracks and subtitles of a file, as the panels list them. */
object Tracks {
    fun audio(tracks: List<TvV1PlaybackTrack>): List<TvV1PlaybackTrack> = tracks.filter { it.isAudio && it.isSupported }

    fun subtitles(tracks: List<TvV1PlaybackTrack>): List<TvV1PlaybackTrack> = tracks.filter { it.isSubtitle && it.isSupported }

    /** What the server chose for this profile. */
    fun selectedKey(tracks: List<TvV1PlaybackTrack>, audio: Boolean): String? =
        tracks.firstOrNull { (if (audio) it.isAudio else it.isSubtitle) && it.isSelected }?.key

    /** The stream a session start asks for; only tracks inside the file (sN) can be chosen. */
    fun streamIndex(key: String): Int? = key.takeIf { it.startsWith("s") }?.drop(1)?.toIntOrNull()?.takeIf { it >= 0 }

    fun languageName(track: TvV1PlaybackTrack, locale: Locale): String {
        // The file may say "ger" or "deu" where the texts know "de".
        val code = track.language?.takeIf { it.isNotBlank() }?.let(LanguageCode::of)
            ?: return track.title?.takeIf { it.isNotBlank() } ?: track.key
        return Locale.forLanguageTag(code).getDisplayLanguage(locale)
            .takeIf { it.isNotBlank() && !it.equals(code, ignoreCase = true) }
            ?.replaceFirstChar { it.titlecase(locale) }
            ?: code
    }

    fun channelText(channels: Int?): String? = when (channels) {
        null -> null
        1 -> "Mono"
        2 -> "Stereo"
        6 -> "5.1"
        8 -> "7.1"
        else -> channels.toString()
    }
}
