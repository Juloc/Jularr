package de.juloc.jularr.tv.search

import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.tv.home.HomeDimens

/** Every size of Search in one place; the approved mock is 1920 px wide, so dp are its pixels divided by two. */
internal object SearchDimens {
    val Start = HomeDimens.ContentStart
    val Top = HomeDimens.EdgeTop

    val FieldWidth = 550.dp
    val FieldHeight = 42.dp
    val FieldPadding = 17.dp
    val FieldGap = 11.dp
    val FieldIcon = 18.dp
    val FieldTextSize = 16.sp

    val PillsTop = 13.dp
    val GridTop = 17.dp

    /** The line that says only own titles are shown; it starts where the pills' texts do. */
    val NoteStart = 17.dp
    val NoteTop = 10.dp

    val CardWidth = HomeDimens.PosterWidth
    val CardGap = 12.dp

    /** Poster rows are 216 dp apart: the poster, the line for the title, and this. */
    val RowGap = 16.dp
    val GridBottom = 24.dp

    /** Leaves exactly the room seven posters need. */
    val GridEnd = 24.dp

    /** Cards still ahead when the next page is asked for: two rows of seven. */
    const val LoadMoreLead = 14

    const val DimmedAlpha = 0.45f

    val MenuWidth = 230.dp
    val MenuMaxHeight = 296.dp
    val MenuGap = 6.dp
    val MenuPadding = 7.dp
    val MenuLineGap = 2.dp
    val MenuCorner = 14.dp
    val MenuMargin = 8.dp
    val Flag = 18.dp

    val MessageWidth = HomeDimens.MessageWidth
    val MessageGap = HomeDimens.MessageGap
}
