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
    val ChipDividerWidth = 1.dp
    val ChipDividerHeight = 16.dp

    /** From the top of the hero down to the title of the first row. */
    val HeroHeight = 316.dp
    val HeroBackdropWidth = 710.dp
    val HeroTextWidth = 450.dp
    val HeroTextBottom = 16.dp
    val HeroLabelGap = 4.dp
    val HeroTitleGap = 8.dp
    val HeroMetaGap = 6.dp
    val HeroMetaSpacing = 13.dp
    val HeroButtonsGap = 14.dp
    val ButtonHeight = 36.dp
    val ButtonSpacing = 10.dp
    val ButtonPadding = 18.dp
    val ButtonIcon = 18.dp
    val ButtonIconGap = 8.dp
    val NoticeTop = 38.dp

    val HeroLabelSize = 13.sp
    val HeroTitleSize = 38.sp
    val HeroTitleLine = 41.sp
    val HeroMetaSize = 13.5.sp
    val HeroOverviewSize = 13.sp
    val HeroOverviewLine = 18.sp
    val ButtonTextSize = 14.5.sp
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
