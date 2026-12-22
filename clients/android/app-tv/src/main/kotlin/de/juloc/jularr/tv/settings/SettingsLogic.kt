package de.juloc.jularr.tv.settings

import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackPreferences
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackPreferencesUpdate
import de.juloc.jularr.core.api.playbackextras.TvV1SkipModes
import de.juloc.jularr.core.api.playbackextras.TvV1SubtitleModes
import java.math.BigDecimal
import java.math.RoundingMode
import java.time.OffsetDateTime
import java.time.format.DateTimeFormatter
import java.time.format.FormatStyle
import java.util.Locale

/** The sections on the left, in order. */
internal enum class SettingsSection { APPEARANCE, PLAYBACK, LANGUAGES, ACCOUNT, UPDATES, PHONE }

/** A remembered section name that no longer exists starts at the first one. */
internal fun sectionOf(name: String?): SettingsSection =
    SettingsSection.entries.firstOrNull { it.name == name } ?: SettingsSection.APPEARANCE

/** The languages the server takes (two letters), as offered on the TV. */
internal val TvLanguageCodes = listOf("de", "en", "ja", "es", "fr", "it", "ko")

/** A language's name in the profile's language ("Japanisch" for a German profile). */
internal fun languageName(code: String, profileLanguage: String): String {
    val inLocale = Locale.forLanguageTag(profileLanguage.ifBlank { "en" })
    val name = Locale.forLanguageTag(code).getDisplayLanguage(inLocale)
    return if (name.isBlank()) code else name.replaceFirstChar { it.titlecase(inLocale) }
}

internal val SkipModes = listOf(TvV1SkipModes.OFF, TvV1SkipModes.BUTTON, TvV1SkipModes.AUTOMATIC)
internal val SubtitleModes = listOf(
    TvV1SubtitleModes.OFF, TvV1SubtitleModes.FORCED_ONLY, TvV1SubtitleModes.WHEN_FOREIGN, TvV1SubtitleModes.ALWAYS,
)

/** The server's picture qualities of a session: automatic, original, high, data saver. */
internal val Qualities = listOf(1, 2, 3, 4)

/** The one intro and credits choice of the TV, when both are the same; null when the web set them apart. */
internal fun commonSkipMode(value: TvV1PlaybackPreferences): Int? =
    value.introSkipModeTypeId.takeIf { it == value.outroSkipModeTypeId }

/** Every change keeps all other stored values. */
internal object PreferenceChange {
    fun autoplayNext(value: TvV1PlaybackPreferences, on: Boolean): TvV1PlaybackPreferencesUpdate = value.editable().copy(autoplayNext = on)

    fun skip(value: TvV1PlaybackPreferences, mode: Int): TvV1PlaybackPreferencesUpdate =
        value.editable().copy(introSkipModeTypeId = mode, outroSkipModeTypeId = mode)

    fun speed(value: TvV1PlaybackPreferences, speed: Double): TvV1PlaybackPreferencesUpdate =
        value.editable().copy(speed = BigDecimal.valueOf(speed).setScale(2, RoundingMode.HALF_UP))

    /** Null keeps the file's own track. */
    fun audio(value: TvV1PlaybackPreferences, language: String?): TvV1PlaybackPreferencesUpdate = value.editable().copy(audioLanguage = language)

    fun subtitleMode(value: TvV1PlaybackPreferences, mode: Int): TvV1PlaybackPreferencesUpdate = value.editable().copy(subtitleModeTypeId = mode)

    /** Null follows the profile's language. */
    fun subtitleLanguage(value: TvV1PlaybackPreferences, language: String?): TvV1PlaybackPreferencesUpdate =
        value.editable().copy(subtitleLanguage = language)
}

/** "1.5×", "1×" shows as "1.0×". */
internal fun speedLabel(speed: Double, locale: Locale): String {
    val text = BigDecimal.valueOf(speed).setScale(2, RoundingMode.HALF_UP).stripTrailingZeros()
    return String.format(locale, "%." + text.scale().coerceAtLeast(1) + "f×", text.toDouble())
}

/** How long ago the last look for an update was. */
internal sealed interface CheckAge {
    data object Never : CheckAge
    data object JustNow : CheckAge
    data class Minutes(val count: Long) : CheckAge
    data class Hours(val count: Long) : CheckAge
    data class Days(val count: Long) : CheckAge
}

internal fun checkAge(lastMillis: Long, nowMillis: Long): CheckAge {
    if (lastMillis <= 0) return CheckAge.Never
    val minutes = (nowMillis - lastMillis).coerceAtLeast(0) / 60_000
    return when {
        minutes < 1 -> CheckAge.JustNow
        minutes < 60 -> CheckAge.Minutes(minutes)
        minutes < 24 * 60 -> CheckAge.Hours(minutes / 60)
        else -> CheckAge.Days(minutes / (24 * 60))
    }
}

/** The statistics ranges of the pills, in days. */
internal enum class StatisticsRange(val days: Int) { WEEK(7), MONTH(30), YEAR(365) }

/** Server media types that count as finished episodes and finished films. */
internal const val MOVIE_TYPE = 1
internal const val SERIES_TYPE = 2

/** Whole hours, or whole minutes under one hour. */
internal fun watchedParts(watchedMs: Long): Pair<Long, Boolean> {
    val minutes = watchedMs.coerceAtLeast(0) / 60_000
    return if (minutes >= 60) minutes / 60 to true else minutes to false
}

/** The day of an ISO timestamp in the TV's own format; null when the server sent nothing readable. */
internal fun sessionDay(createdAt: String?, locale: Locale): String? = createdAt?.let {
    runCatching { OffsetDateTime.parse(it).format(DateTimeFormatter.ofLocalizedDate(FormatStyle.LONG).withLocale(locale)) }.getOrNull()
}
