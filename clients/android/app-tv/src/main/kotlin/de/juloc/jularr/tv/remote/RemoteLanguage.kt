package de.juloc.jularr.tv.remote

import java.util.Locale

/** The three-letter codes that differ from the ones Java derives, as media files often carry them. */
private val BIBLIOGRAPHIC = mapOf(
    "cze" to "cs", "chi" to "zh", "dut" to "nl", "fre" to "fr", "ger" to "de", "gre" to "el",
    "ice" to "is", "may" to "ms", "per" to "fa", "rum" to "ro", "slo" to "sk",
)

private val THREE_LETTERS: Map<String, String> by lazy {
    Locale.getISOLanguages().associateBy { Locale.forLanguageTag(it).isO3Language } + BIBLIOGRAPHIC
}

/** "ja" for "ja", "jpn" or "ja-JP"; null for anything the server would not take. */
internal fun twoLetterLanguage(tag: String?): String? {
    val code = tag?.trim()?.lowercase(Locale.ROOT)?.substringBefore('-')?.substringBefore('_') ?: return null
    val two = if (code.length == 3) THREE_LETTERS[code] else code
    return two?.takeIf { it.length == 2 && it.all { letter -> letter in 'a'..'z' } }
}
