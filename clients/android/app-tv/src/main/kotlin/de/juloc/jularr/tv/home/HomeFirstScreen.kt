package de.juloc.jularr.tv.home

import androidx.compose.ui.unit.Dp
import de.juloc.jularr.tv.TvContentFilter

/** One picture of the first screen, at the size it is shown. */
internal data class HomeImage(val url: String, val width: Dp, val height: Dp)

/** The pictures the first screen of a known Home shows: the hero's backdrop and the cards of the first row. */
internal object HomeFirstScreen {
    private const val CARDS = 8
    private const val WIDE_RATIO = 16f / 9f

    fun images(data: HomeData, dayMillis: Long): List<HomeImage> = buildList {
        HomeRows.hero(data, TvContentFilter.ALL, libraryOnly = false, dayMillis = dayMillis)?.card?.backdropUrl
            ?.let { add(HomeImage(it, HomeDimens.HeroBackdropWidth, HomeDimens.HeroHeight)) }
        val row = HomeRows.build(data, TvContentFilter.ALL, libraryOnly = false).firstOrNull() ?: return@buildList
        val (width, height) = when (row.style) {
            HomeRowStyle.WIDE -> HomeDimens.WideWidth to HomeDimens.WideWidth / WIDE_RATIO
            HomeRowStyle.POSTER -> HomeDimens.PosterWidth to HomeDimens.PosterHeight
            HomeRowStyle.TOP_TEN -> HomeDimens.TopTenPosterWidth to HomeDimens.TopTenPosterHeight
        }
        row.cards.take(CARDS).forEach { card -> card.imageUrl?.let { add(HomeImage(it, width, height)) } }
    }
}
