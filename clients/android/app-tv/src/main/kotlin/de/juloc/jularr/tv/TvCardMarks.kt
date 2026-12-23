package de.juloc.jularr.tv

/** What a poster says about a title in the viewer's own language. */
internal sealed interface TvCardMark {
    data object None : TvCardMark
    data object Download : TvCardMark
    data class Audio(val language: String) : TvCardMark
    data class Subtitles(val language: String) : TvCardMark
    /** Asked for, waiting for a yes. */
    data object Requested : TvCardMark
    data object Searching : TvCardMark
    data class Downloading(val percent: Int) : TvCardMark
    /** A requested title that is there now. */
    data object Ready : TvCardMark
    /** Not found in the searched language. */
    data class Missing(val language: String) : TvCardMark
}

/** Language codes the way the website reads them: three-letter and regional codes become the two letters of the language. */
internal object TvLanguage {
    private val threeLetter = mapOf(
        "jpn" to "ja", "eng" to "en", "ger" to "de", "deu" to "de", "fre" to "fr", "fra" to "fr", "spa" to "es", "ita" to "it",
        "dut" to "nl", "nld" to "nl", "pol" to "pl", "por" to "pt", "rus" to "ru", "kor" to "ko", "chi" to "zh", "zho" to "zh",
        // The other languages with a bibliographic code of their own, which files and subtitles use, and their second spelling.
        "alb" to "sq", "sqi" to "sq", "arm" to "hy", "hye" to "hy", "baq" to "eu", "eus" to "eu", "bur" to "my", "mya" to "my",
        "cze" to "cs", "ces" to "cs", "geo" to "ka", "kat" to "ka", "gre" to "el", "ell" to "el", "ice" to "is", "isl" to "is",
        "mac" to "mk", "mkd" to "mk", "mao" to "mi", "mri" to "mi", "may" to "ms", "msa" to "ms", "per" to "fa", "fas" to "fa",
        "rum" to "ro", "ron" to "ro", "slo" to "sk", "slk" to "sk", "tib" to "bo", "bod" to "bo", "wel" to "cy", "cym" to "cy",
    )

    fun code(value: String): String {
        val code = value.trim().lowercase()
        return threeLetter[code] ?: if (code.length > 2 && (code[2] == '-' || code[2] == '_')) code.substring(0, 2) else code
    }
}

/** The languages the viewer wants to hear and read, as two-letter codes. */
internal data class TvLanguages(val audio: String, val subtitle: String) {
    companion object {
        /** The playback preferences, and the profile's language where a preference is not set. */
        fun of(audio: String?, subtitle: String?, profile: String): TvLanguages {
            val fallback = TvLanguage.code(profile)
            return TvLanguages(usable(audio) ?: fallback, usable(subtitle) ?: fallback)
        }

        private fun usable(value: String?): String? =
            value?.trim()?.takeIf { it.isNotEmpty() && !it.equals("off", ignoreCase = true) }?.let(TvLanguage::code)
    }
}

/**
 * Not in the library: the download arrow. In the library with audio in the wanted language: speaker and flag; else with subtitles
 * in it: subtitle icon and flag; anything else, or no known preference: no mark.
 */
internal fun tvCardMark(inLibrary: Boolean, audio: List<String>, subtitles: List<String>, wanted: TvLanguages?): TvCardMark = when {
    !inLibrary -> TvCardMark.Download
    wanted == null -> TvCardMark.None
    audio.any { TvLanguage.code(it) == wanted.audio } -> TvCardMark.Audio(wanted.audio)
    subtitles.any { TvLanguage.code(it) == wanted.subtitle } -> TvCardMark.Subtitles(wanted.subtitle)
    else -> TvCardMark.None
}
