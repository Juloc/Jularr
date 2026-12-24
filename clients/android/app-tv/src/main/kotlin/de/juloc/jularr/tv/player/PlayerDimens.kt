package de.juloc.jularr.tv.player

import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp

/** Every size of the player in one place; the approved mock is 1920 px wide, so dp are its pixels divided by two. */
internal object PlayerDimens {
    val Edge = 32.dp
    val TopEdge = 28.dp

    val BackSize = 32.dp
    val HeaderGap = 12.dp
    val TitleSize = 18.sp
    val LineSize = 12.5.sp

    /** The bar's centre above the bottom edge, with the buttons and with the chapter row under it. */
    val BarCentre = 107.dp
    val BarCentreAboveChapters = 216.dp
    val BarHeight = 4.dp
    val BarTouchHeight = 18.dp
    val Knob = 12.dp
    val KnobFocused = 16.dp
    val ChapterGap = 3.dp
    val TimeSize = 12.sp
    val TimeHeight = 18.dp

    val ButtonsCentre = 47.dp
    val PlaySize = 48.dp
    val SkipSize = 38.dp
    val ToolSize = 36.dp
    val TransportGap = 10.dp
    val ToolGap = 6.5.dp
    val ButtonLabelSize = 11.sp

    val PreviewWidth = 192.dp
    val PreviewHeight = 108.dp
    val PreviewGap = 14.dp

    val PillHeight = 32.dp
    val PillBottom = 128.dp
    val PillBottomHidden = 40.dp
    val PillTextSize = 13.sp

    val PanelWidth = 320.dp
    val PanelWideWidth = 360.dp
    val PanelPadding = 20.dp
    val PanelTitleSize = 17.sp
    val RowHeight = 44.dp
    val RowPadding = 15.dp
    val RowGap = 3.dp
    val RowTextSize = 14.sp
    val RowValueSize = 12.5.sp
    val HeadingSize = 11.sp

    val ChapterWidth = 186.dp
    val ChapterHeight = 104.dp
    val ChapterCardGap = 12.dp

    val CardWidth = 300.dp
    val CardImageHeight = 169.dp

    val SubtitleBottom = 36.dp
    val SubtitleBottomWithControls = 140.dp
    const val SubtitleSmallSp = 20
    const val SubtitleMediumSp = 26
    const val SubtitleLargeSp = 32
    const val SubtitleHugeSp = 40
    val SubtitleBottomRaised = 72.dp
    val SubtitleBottomHigh = 120.dp
}
