package de.juloc.jularr.tv

/** The side menu's destinations. */
sealed interface TvRoute {
    data object Home : TvRoute
    data object Search : TvRoute
    data object Library : TvRoute
    data object Watchlist : TvRoute
    data object Settings : TvRoute
    data object ProfileSelect : TvRoute
}
