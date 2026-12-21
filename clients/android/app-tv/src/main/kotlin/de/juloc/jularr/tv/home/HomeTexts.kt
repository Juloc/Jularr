package de.juloc.jularr.tv.home

import androidx.compose.runtime.Composable
import de.juloc.jularr.tv.R
import de.juloc.jularr.tv.tvString

@Composable
internal fun homeTitleText(title: HomeTitle): String = when (title) {
    is HomeTitle.Server -> title.text
    is HomeTitle.Known -> tvString(
        when (title.kind) {
            HomeTitle.Known.Kind.CONTINUE -> R.string.tv_home_row_continue_watching
            HomeTitle.Known.Kind.SERIES -> R.string.tv_home_row_series
            HomeTitle.Known.Kind.MOVIES -> R.string.tv_home_row_movies
            HomeTitle.Known.Kind.RECENT -> R.string.tv_home_row_recent
            HomeTitle.Known.Kind.TOP_TEN -> R.string.tv_home_row_top_ten
            HomeTitle.Known.Kind.FOR_YOU -> R.string.tv_home_row_for_you
        },
    )
    is HomeTitle.Feed -> tvString(feedTitleRes(title.ranking, title.format))
}

private fun feedTitleRes(ranking: Int, format: HomeFormat): Int {
    val anime = format == HomeFormat.ANIME || format == HomeFormat.ANIME_MOVIE
    return when (ranking) {
        1 -> when { anime -> R.string.tv_home_feed_trending_anime; format == HomeFormat.MOVIE -> R.string.tv_home_feed_trending_movies; else -> R.string.tv_home_feed_trending_series }
        2 -> when { anime -> R.string.tv_home_feed_popular_anime; format == HomeFormat.MOVIE -> R.string.tv_home_feed_popular_movies; else -> R.string.tv_home_feed_popular_series }
        3 -> when { anime -> R.string.tv_home_feed_new_anime; format == HomeFormat.MOVIE -> R.string.tv_home_feed_new_movies; else -> R.string.tv_home_feed_new_series }
        else -> when { anime -> R.string.tv_home_feed_upcoming_anime; format == HomeFormat.MOVIE -> R.string.tv_home_feed_upcoming_movies; else -> R.string.tv_home_feed_upcoming_series }
    }
}

/** The line under a continue card: "S2 E4 · 20 min left", or just the time for a film. */
@Composable
internal fun homeResumeText(resume: HomeResume): String {
    val place = if (resume.season != null && resume.episode != null) tvString(R.string.tv_home_resume_place, resume.season, resume.episode) else null
    val left = resume.minutesLeft?.let { tvString(R.string.tv_home_fact_minutes_left, it) }
    return listOfNotNull(place, left).joinToString(" · ")
}

@Composable
internal fun homeHeroLabelText(label: HomeHeroLabel): String = tvString(
    when (label) {
        HomeHeroLabel.FOR_YOU_IN_LIBRARY -> R.string.tv_home_hero_for_you_in_library
        HomeHeroLabel.FOR_YOU -> R.string.tv_home_hero_for_you
        HomeHeroLabel.TRENDING -> R.string.tv_home_hero_trending
    },
)

@Composable
internal fun homeFormatText(format: HomeFormat): String = tvString(
    when (format) {
        HomeFormat.MOVIE -> R.string.tv_home_format_movie
        HomeFormat.SERIES -> R.string.tv_home_format_series
        HomeFormat.ANIME, HomeFormat.ANIME_MOVIE -> R.string.tv_home_filter_anime
    },
)

@Composable
internal fun homeErrorText(error: HomeError): String = when (error) {
    HomeError.Unauthorized -> ""
    HomeError.NotAllowed -> tvString(R.string.tv_home_error_not_allowed)
    HomeError.Unreachable -> tvString(R.string.tv_home_error_unreachable_stale)
}
