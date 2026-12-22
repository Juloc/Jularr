package de.juloc.jularr.tv.account

import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp

/** Sizes of the account screens; the approved pictures are 1920 px wide, so dp are their pixels divided by two. */
internal object AccountDimens {
    val Avatar = 100.dp
    /** The room around an avatar for the ring of the one the remote is on. */
    val AvatarSlot = 118.dp
    val Ring = 3.dp
    val AvatarGap = 24.dp
    val NameGap = 6.dp
    val TitleGap = 42.dp
    val TitleSize = 28.sp
    val LetterSize = 40.sp
    val PlusSize = 56.dp
    val NameSize = 15.sp

    val TextWidth = 540.dp
    val HintSize = 15.sp
    val HintLine = 21.sp
    val NoteSize = 12.5.sp
    val CodeSize = 62.sp
    val CodeSpacing = 8.sp
    val CodeCorner = 14.dp
    val CodePaddingHorizontal = 28.dp
    val CodePaddingVertical = 10.dp
    val BlockGap = 22.dp
}
