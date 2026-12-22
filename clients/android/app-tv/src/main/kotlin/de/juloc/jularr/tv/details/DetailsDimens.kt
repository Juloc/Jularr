package de.juloc.jularr.tv.details

import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp

/** Sizes of the details page; the approved picture is 1920 px wide, so dp are its pixels divided by two. The page has no side menu. */
internal object DetailsDimens {
    /** The one content edge: title, buttons, row titles and first cards sit on it. */
    val Start = 48.dp
    val End = 48.dp

    /** Top of the box that holds a title of up to two lines; a one-line title sits at its bottom, where the picture has it. */
    val TitleTop = 53.dp
    val TitleBox = 84.dp
    val TitleLineFactor = 1.08f
    val TextWidth = 460.dp
    const val OverviewLines = 4
    val NoteTop = 12.dp
    val NoteSize = 12.sp

    /** From the top of the page to the first row below the head. */
    val HeadHeight = 385.dp
    val SectionGap = 32.dp

    /** A section the remote is on stands this far below the top edge; smaller than [SectionGap], so nothing of the one above shows. */
    val SectionTop = 27.dp

    /** Room below the last section, so it can stand at the top like the others. */
    val EndSpace = 270.dp
    val SeasonPillsGap = 12.dp

    val MenuWidth = 250.dp
    val MenuGap = 8.dp
    val MenuPadding = 7.dp
    val MenuLineGap = 2.dp
    val MenuCorner = 14.dp
    val ScreenMargin = 8.dp
}
