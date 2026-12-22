package de.juloc.jularr.tv.home

import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.tv.TvRailWidth

/** Every size of Home in one place; the approved mock is 1920 px wide, so dp are its pixels divided by two. */
internal object HomeDimens {
    /** The one content edge, measured from the left screen edge: chips, hero text, row titles and first cards sit on it. */
    private val EdgeFromScreen = 72.dp
    val ContentStart = EdgeFromScreen - TvRailWidth
    val EdgeEnd = 48.dp
    val EdgeTop = 24.dp
    val EdgeBottom = 24.dp

    val ChipGap = 8.dp

    /** From the top of the hero down to the title of the first row. */
    val HeroHeight = 321.dp
    val HeroBackdropWidth = 750.dp
    val HeroBackdropHeight = 422.dp
    val HeroTextWidth = 460.dp
    val HeroTextBottom = 60.dp
    val HeroTitleGap = 9.dp
    val HeroMetaGap = 9.dp
    val HeroMetaSpacing = 13.dp
    val HeroStar = 14.dp
    val HeroStarGap = 4.dp
    val HeroButtonsGap = 16.dp
    val ButtonSpacing = 8.dp
    val NoticeTop = 38.dp
    val HeroDot = 6.dp
    val HeroDotGap = 6.dp
    val HeroDotCurrent = 22.dp
    val HeroDotsEnd = 48.dp
    val HeroDotsBottom = 19.dp

    val HeroTitleSize = 39.sp
    val HeroTitleLine = 42.sp
    val HeroMetaSize = 13.5.sp
    val HeroOverviewSize = 13.5.sp
    val HeroOverviewLine = 19.2.sp
    const val HeroTitleLines = 2
    const val HeroOverviewLines = 3

    val RowTitleSize = 16.sp
    val RowTitleGap = 13.dp
    val RowSpacing = 23.dp
    val CardGap = 12.dp

    val PosterWidth = 113.dp
    val PosterHeight = 170.dp
    val WideWidth = 186.dp
    val TopTenPosterWidth = 102.dp
    val TopTenPosterHeight = 153.dp

    val TopTenNumberSize = 145.sp
    val TopTenNumberSpacing = (-13).sp
    val TopTenNumberStroke = 1.5.dp

    /** Room left of a Top 10 poster for a number of one digit; "10" takes what it needs. */
    val TopTenSlot = 72.dp
    val TopTenNumberOverlap = 11.dp

    val MessageWidth = 420.dp
    val MessageGap = 16.dp
}
