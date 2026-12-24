package de.juloc.jularr.tv

import org.junit.Assert.assertEquals
import org.junit.Test

class TvFlagsTest {
    /** The languages and countries of base's list (LanguageFlags). */
    private val countries = mapOf(
        "de" to "de", "en" to "gb", "ja" to "jp", "ko" to "kr", "zh" to "cn", "fr" to "fr", "es" to "es", "it" to "it", "pt" to "pt",
        "ru" to "ru", "nl" to "nl", "pl" to "pl", "tr" to "tr", "sv" to "se", "da" to "dk", "no" to "no", "nb" to "no", "nn" to "no",
        "fi" to "fi", "cs" to "cz", "sk" to "sk", "hu" to "hu", "ro" to "ro", "bg" to "bg", "el" to "gr", "uk" to "ua", "he" to "il",
        "ar" to "sa", "hi" to "in", "th" to "th", "vi" to "vn", "id" to "id", "ms" to "my", "hr" to "hr", "sr" to "rs", "sl" to "si",
        "et" to "ee", "lv" to "lv", "lt" to "lt", "is" to "is",
    )

    @Test
    fun everyLanguageOfTheListHasTheFlagOfItsCountry() {
        countries.forEach { (language, country) ->
            assertEquals(language, R.drawable::class.java.getField("tv_flag_$country").getInt(null), TvFlags.of(language))
        }
    }

    @Test
    fun threeLetterCodesHaveTheFlagToo() {
        assertEquals(R.drawable.tv_flag_id, TvFlags.of("ind"))
        assertEquals(R.drawable.tv_flag_my, TvFlags.of("may"))
        assertEquals(R.drawable.tv_flag_gr, TvFlags.of("gre"))
    }
}
