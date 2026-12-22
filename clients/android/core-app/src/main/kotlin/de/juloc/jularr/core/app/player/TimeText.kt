package de.juloc.jularr.core.app.player

import java.math.BigDecimal
import java.util.Locale

object TimeText {
    /** "12:40", with hours only when there are some. */
    fun time(valueMs: Long): String {
        val seconds = valueMs.coerceAtLeast(0) / 1000
        val hours = seconds / 3600
        return if (hours > 0) String.format(Locale.ROOT, "%d:%02d:%02d", hours, seconds / 60 % 60, seconds % 60)
        else String.format(Locale.ROOT, "%d:%02d", seconds / 60, seconds % 60)
    }

    fun remaining(positionMs: Long, durationMs: Long): String = "-" + time(durationMs - positionMs)

    fun number(value: BigDecimal): String = value.stripTrailingZeros().toPlainString()

    /** "1,0×", "1,25×". */
    fun speed(value: Float, locale: Locale): String {
        val pattern = if (Math.round(value * 100) % 10 == 0) "%.1f" else "%.2f"
        return String.format(locale, pattern, value) + "\u00d7"
    }
}
