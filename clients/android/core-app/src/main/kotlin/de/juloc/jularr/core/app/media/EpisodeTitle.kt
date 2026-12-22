package de.juloc.jularr.core.app.media

import java.math.BigDecimal

/** An episode without a name of its own often carries its number as title ("Folge 4"); it is then shown only once. */
object EpisodeTitle {
    private val countedName = Regex("""(?:(?:folge|episode|ep\.?|e|#)\s*)?(\d+(?:[.,]\d+)?)\.?""", RegexOption.IGNORE_CASE)
    private val japaneseName = Regex("""第\s*(\d+)\s*[話话集]""")

    /** The title when it says more than the episode's [number], else null. */
    fun own(title: String?, number: BigDecimal?): String? {
        val text = title?.trim()?.takeIf { it.isNotEmpty() } ?: return null
        if (number == null) return text
        val counted = (countedName.matchEntire(text) ?: japaneseName.matchEntire(text))?.groupValues?.get(1)
        val named = counted?.replace(',', '.')?.toBigDecimalOrNull()
        return text.takeIf { named == null || named.compareTo(number) != 0 }
    }
}
