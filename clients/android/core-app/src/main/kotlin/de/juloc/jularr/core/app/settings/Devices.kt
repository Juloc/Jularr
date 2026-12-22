package de.juloc.jularr.core.app.settings

import de.juloc.jularr.core.api.profile.TvAccountSessionV1
import java.time.OffsetDateTime
import java.time.format.DateTimeFormatter
import java.time.format.FormatStyle
import java.util.Locale

/** This device first, then the others as the server lists them. */
fun sortedSessions(sessions: List<TvAccountSessionV1>): List<TvAccountSessionV1> = sessions.sortedByDescending { it.isCurrent }

/** The day of an ISO timestamp in the app's format; null when the server sent nothing readable. */
fun sessionDay(createdAt: String?, locale: Locale): String? = createdAt?.let {
    runCatching { OffsetDateTime.parse(it).format(DateTimeFormatter.ofLocalizedDate(FormatStyle.LONG).withLocale(locale)) }
        .getOrNull()
}

/** How long ago the last look for an update was. */
sealed interface CheckAge {
    data object Never : CheckAge
    data object JustNow : CheckAge
    data class Minutes(val count: Long) : CheckAge
    data class Hours(val count: Long) : CheckAge
    data class Days(val count: Long) : CheckAge
}

fun checkAge(lastMillis: Long, nowMillis: Long): CheckAge {
    if (lastMillis <= 0) return CheckAge.Never
    val minutes = (nowMillis - lastMillis).coerceAtLeast(0) / 60_000
    return when {
        minutes < 1 -> CheckAge.JustNow
        minutes < 60 -> CheckAge.Minutes(minutes)
        minutes < 24 * 60 -> CheckAge.Hours(minutes / 60)
        else -> CheckAge.Days(minutes / (24 * 60))
    }
}
