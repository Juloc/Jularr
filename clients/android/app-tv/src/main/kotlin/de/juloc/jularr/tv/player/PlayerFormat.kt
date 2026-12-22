package de.juloc.jularr.tv.player

import de.juloc.jularr.core.api.tvlegacy.TvV1PlaybackAssetInfo
import java.math.BigDecimal
import java.util.Locale

object PlayerFormat {
    /** "12:40", with hours only when there are some. */
    fun time(valueMs: Long): String {
        val seconds = valueMs.coerceAtLeast(0) / 1000
        val hours = seconds / 3600
        return if (hours > 0) String.format(Locale.ROOT, "%d:%02d:%02d", hours, seconds / 60 % 60, seconds % 60)
        else String.format(Locale.ROOT, "%d:%02d", seconds / 60, seconds % 60)
    }

    fun number(value: BigDecimal): String = value.stripTrailingZeros().toPlainString()

    /** "Staffel 2 · Folge 4 · name"; a film has no second line. [season] and [episode] are the texts with their number. */
    fun unitLine(asset: TvV1PlaybackAssetInfo, season: (String) -> String, episode: (String) -> String): String = listOfNotNull(
        asset.parentUnitNumber?.let { season(number(it)) },
        asset.unitNumber?.let { episode(number(it)) },
        asset.unitTitle?.takeIf { it.isNotBlank() && it != asset.canonicalTitle },
    ).joinToString(" · ")
}
