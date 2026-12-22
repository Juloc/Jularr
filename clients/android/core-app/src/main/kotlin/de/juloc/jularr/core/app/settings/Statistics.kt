package de.juloc.jularr.core.app.settings

import de.juloc.jularr.core.api.tvlegacy.TvV1ProfileStatistics
import de.juloc.jularr.core.app.media.MediaTypes

/** The ranges of the choice, in days. */
enum class StatisticsRange(val days: Int) { WEEK(7), MONTH(30), YEAR(365) }

/** Watching time as the tile shows it; finished episodes and films. */
data class WatchNumbers(val hours: Long, val minutes: Long, val episodes: Long, val movies: Long) {
    val isEmpty: Boolean get() = hours == 0L && minutes == 0L && episodes == 0L && movies == 0L
}

private const val MS_PER_MINUTE = 60_000L
private const val MINUTES_PER_HOUR = 60L

fun watchNumbers(statistics: TvV1ProfileStatistics): WatchNumbers {
    val minutes = statistics.watchedMs.coerceAtLeast(0) / MS_PER_MINUTE
    fun finished(type: Int) = statistics.completed.filter { it.mediaTypeId == type }.sumOf { it.count.toLong() }
    return WatchNumbers(
        hours = minutes / MINUTES_PER_HOUR, minutes = minutes % MINUTES_PER_HOUR,
        episodes = finished(MediaTypes.SERIES), movies = finished(MediaTypes.MOVIE),
    )
}
