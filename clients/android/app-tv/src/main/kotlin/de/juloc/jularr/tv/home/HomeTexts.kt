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

@Composable
internal fun homeFactText(fact: HomeFact): String = when (fact) {
    is HomeFact.Text -> fact.value
    is HomeFact.Season -> tvString(R.string.tv_home_fact_season, fact.number)
    is HomeFact.Episode -> tvString(R.string.tv_home_fact_episode, fact.number)
    is HomeFact.MinutesLeft -> tvString(R.string.tv_home_fact_minutes_left, fact.minutes)
    HomeFact.InLibrary -> tvString(R.string.tv_home_fact_in_library)
}

@Composable
internal fun homeErrorText(error: HomeError): String = when (error) {
    HomeError.Unauthorized -> ""
    HomeError.NotAllowed -> tvString(R.string.tv_home_error_not_allowed)
    is HomeError.Api -> tvString(
        if (error.more) R.string.tv_home_error_more_api else R.string.tv_home_error_api,
        error.code, error.status,
    )
    is HomeError.Other -> error.message ?: tvString(if (error.more) R.string.tv_home_error_more_failed else R.string.tv_home_error_failed)
}
