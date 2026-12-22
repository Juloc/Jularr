package de.juloc.jularr.phone.ui

import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import de.juloc.jularr.R
import de.juloc.jularr.core.app.media.TitleFormat
import de.juloc.jularr.core.app.texts.Texts
import java.util.Locale

@Composable
internal fun formatText(format: TitleFormat): String = phoneString(
    when (format) {
        TitleFormat.MOVIE -> R.string.mobile_format_movie
        TitleFormat.SERIES -> R.string.mobile_format_series
        TitleFormat.ANIME, TitleFormat.ANIME_MOVIE -> R.string.mobile_filter_anime
    },
)

/** The language of the app's texts, for numbers and language names. */
@Composable
internal fun textLocale(): Locale {
    val texts by Texts.current.collectAsState()
    return texts.locale
}

@Composable
internal fun ratingText(rating: Double): String = "★ " + "%.1f".format(textLocale(), rating)

/** "Englisch" for "en", in the app's language. */
@Composable
internal fun languageName(code: String): String =
    Locale.forLanguageTag(code).getDisplayLanguage(textLocale()).ifBlank { code.uppercase() }

/** "S1 F4 · Noch 14 Min.", or whatever of it is known. */
@Composable
internal fun resumeText(season: String?, episode: String?, minutesLeft: Long?): String? {
    val place = if (season != null && episode != null) phoneString(R.string.mobile_resume_place, season, episode) else null
    val left = minutesLeft?.let { phoneString(R.string.mobile_minutes_left, it) }
    return listOfNotNull(place, left).joinToString(" · ").ifEmpty { null }
}
