package de.juloc.jularr.core.app.media

import java.util.Locale
import java.util.MissingResourceException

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
    /** Java and Android before the codes changed still name Indonesian, Hebrew, Yiddish and Javanese this way. */
    private val old = mapOf("in" to "id", "iw" to "he", "ji" to "yi", "jw" to "jv")

    /** The languages whose ISO 639-2 code for libraries (B), which files and subtitles use, differs from the other one (T). */
    private val bibliographic = mapOf(
        "alb" to "sq", "arm" to "hy", "baq" to "eu", "bur" to "my", "chi" to "zh", "cze" to "cs", "dut" to "nl", "fre" to "fr",
        "geo" to "ka", "ger" to "de", "gre" to "el", "ice" to "is", "mac" to "mk", "mao" to "mi", "may" to "ms", "per" to "fa",
        "rum" to "ro", "slo" to "sk", "tib" to "bo", "wel" to "cy",
    )

    /** ISO 639-2, B and T, to ISO 639-1; the T codes are the ones the platform knows. */
    private val threeLetter: Map<String, String> by lazy {
        bibliographic + Locale.getISOLanguages().mapNotNull { two ->
            val three = try {
                Locale(two).isO3Language
            } catch (missing: MissingResourceException) {
                return@mapNotNull null
            }
            if (three.length == 3) three to (old[two] ?: two) else null
        }
    }

    fun of(value: String): String {
        val code = value.trim().lowercase()
        val language = code.substringBefore('-').substringBefore('_')
        return when (language.length) {
            2 -> old[language] ?: language
            3 -> threeLetter[language] ?: code
            else -> code
        }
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
