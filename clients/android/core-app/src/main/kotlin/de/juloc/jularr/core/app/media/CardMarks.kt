package de.juloc.jularr.core.app.media

/** What a poster says about a title in the viewer's own language. */
sealed interface CardMark {
    data object None : CardMark
    data object Download : CardMark
    data class Audio(val language: String) : CardMark
    data class Subtitles(val language: String) : CardMark
    /** Asked for, waiting for a yes. */
    data object Requested : CardMark
    data object Searching : CardMark
    data class Downloading(val percent: Int) : CardMark
    /** A requested title that is there now. */
    data object Ready : CardMark
    /** Not found in the searched language. */
    data class Missing(val language: String) : CardMark
}

/** Language codes the way the website reads them: three-letter and regional codes become the two letters of the language. */
object LanguageCode {
    private val threeLetter = mapOf(
        "jpn" to "ja", "eng" to "en", "ger" to "de", "deu" to "de", "fre" to "fr", "fra" to "fr", "spa" to "es", "ita" to "it",
        "dut" to "nl", "nld" to "nl", "pol" to "pl", "por" to "pt", "rus" to "ru", "kor" to "ko", "chi" to "zh", "zho" to "zh",
    )

    fun of(value: String): String {
        val code = value.trim().lowercase()
        return threeLetter[code] ?: if (code.length > 2 && (code[2] == '-' || code[2] == '_')) code.substring(0, 2) else code
    }
}

/** The languages the viewer wants to hear and read, as two-letter codes. */
data class Languages(val audio: String, val subtitle: String) {
    companion object {
        /** The playback preferences, and the profile's language where a preference is not set. */
        fun of(audio: String?, subtitle: String?, profile: String): Languages {
            val fallback = LanguageCode.of(profile)
            return Languages(usable(audio) ?: fallback, usable(subtitle) ?: fallback)
        }

        private fun usable(value: String?): String? =
            value?.trim()?.takeIf { it.isNotEmpty() && !it.equals("off", ignoreCase = true) }?.let(LanguageCode::of)
    }
}

/**
 * Not in the library: the download arrow. In the library with audio in the wanted language: speaker and flag; else with subtitles
 * in it: subtitle icon and flag; anything else, or no known preference: no mark.
 */
fun cardMark(inLibrary: Boolean, audio: List<String>, subtitles: List<String>, wanted: Languages?): CardMark = when {
    !inLibrary -> CardMark.Download
    wanted == null -> CardMark.None
    audio.any { LanguageCode.of(it) == wanted.audio } -> CardMark.Audio(wanted.audio)
    subtitles.any { LanguageCode.of(it) == wanted.subtitle } -> CardMark.Subtitles(wanted.subtitle)
    else -> CardMark.None
}
