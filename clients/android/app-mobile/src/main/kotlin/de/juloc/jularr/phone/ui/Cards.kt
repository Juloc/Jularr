package de.juloc.jularr.phone.ui

import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.background
import androidx.compose.foundation.combinedClickable
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.DpSize
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.R
import de.juloc.jularr.core.app.media.CardMark

internal object CardDimens {
    val Poster = DpSize(119.dp, 178.dp)
    /** A poster that fills the width of its grid cell. */
    const val GridRatio = 119f / 182f
    val Wide = DpSize(206.dp, 116.dp)
    val Row = DpSize(62.dp, 92.dp)
    val Corner = 10.dp
    /** The tap target of a card's text. */
    val TextHeight = 48.dp
    /** The heart and the tag at the end of a search row. */
    val RowEnd = 72.dp
    /** What one line under a cover takes in the layout. */
    val OneLine = 25.dp
    /** How far the target may reach into the space under the text: the gap of the grid. */
    val TextOverhang = 14.dp
}

/*
 * Every card with a cover has the same three ways: a tap on the cover plays, a tap on the text opens the details, holding
 * either one opens the menu. The card has no rule of its own: for a title that cannot be played the caller passes the
 * details as [onPlay] and says so with playsOnTap = false, which only changes what a screen reader announces.
 */

/** A poster with its tag, its heart and its title below. A null [size] fills the width, for a grid. */
@Composable
internal fun PosterCard(
    title: String,
    imageUrl: String?,
    mark: CardMark,
    onPlay: () -> Unit,
    onDetails: () -> Unit,
    onMenu: () -> Unit,
    modifier: Modifier = Modifier,
    subtitle: String? = null,
    playsOnTap: Boolean = true,
    size: DpSize? = CardDimens.Poster,
    look: CoverLook? = null,
) {
    val width = if (size == null) Modifier.fillMaxWidth() else Modifier.width(size.width)
    val cover = if (size == null) Modifier.fillMaxWidth().aspectRatio(CardDimens.GridRatio) else Modifier.size(size)
    Column(modifier.then(width)) {
        val tag = coverTag(look, mark)
        Cover(title, imageUrl, onPlay, onMenu, playsOnTap, cover, look, tagText(tag)) {
            if (mark.onCover) CardMarkView(mark)
            TagPill(tag, Modifier.align(Alignment.TopStart).padding(6.dp))
        }
        CardText(title, subtitle, onDetails, onMenu, Modifier.fillMaxWidth(), hangs = true, mark = mark)
    }
}

/** A wide picture with a progress line, the title and a second line. */
@Composable
internal fun WideCard(
    title: String,
    subtitle: String?,
    imageUrl: String?,
    progress: Float?,
    onPlay: () -> Unit,
    onDetails: () -> Unit,
    onMenu: () -> Unit,
    modifier: Modifier = Modifier,
    playsOnTap: Boolean = true,
    look: CoverLook? = null,
) {
    Column(modifier.width(CardDimens.Wide.width)) {
        Cover(title, imageUrl, onPlay, onMenu, playsOnTap, Modifier.size(CardDimens.Wide), look) {
            if (progress != null) {
                Box(
                    Modifier.align(Alignment.BottomCenter).padding(start = 8.dp, end = 8.dp, bottom = 7.dp)
                        .fillMaxWidth().height(3.5.dp).clip(CircleShape).background(Color(0x66FFFFFF)),
                ) {
                    Box(Modifier.fillMaxHeight().fillMaxWidth(progress.coerceIn(0f, 1f)).clip(CircleShape).background(Color.White))
                }
            }
        }
        CardText(title, subtitle, onDetails, onMenu, Modifier.fillMaxWidth(), hangs = true)
    }
}

/** A search result: a small cover, the title beside it, and the heart over the tag or the request's mark at the end. */
@Composable
internal fun CoverRow(
    title: String,
    subtitle: String?,
    imageUrl: String?,
    mark: CardMark,
    onPlay: () -> Unit,
    onDetails: () -> Unit,
    onMenu: () -> Unit,
    modifier: Modifier = Modifier,
    playsOnTap: Boolean = true,
    look: CoverLook? = null,
) {
    val tag = coverTag(look, mark)
    Row(
        modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 8.dp),
        horizontalArrangement = Arrangement.spacedBy(13.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        // The cover is too small to carry either: the heart and the tag stand at the end of the row.
        Cover(title, imageUrl, onPlay, onMenu, playsOnTap, Modifier.size(CardDimens.Row), tagSpoken = tagText(tag)) {}
        CardText(
            title, subtitle, onDetails, onMenu, Modifier.weight(1f).heightIn(min = CardDimens.Row.height),
            titleSize = 15, titleWeight = FontWeight.Medium, verticalArrangement = Arrangement.Center, topSpace = 0, mark = mark,
        )
        Column(Modifier.width(CardDimens.RowEnd), horizontalAlignment = Alignment.End) {
            if (look != null && look.heart) CoverHeart(look.workId, title, onPicture = false)
            Box(Modifier.height(24.dp), contentAlignment = Alignment.CenterEnd) {
                if (mark.onCover) CardMarkPill(mark, onPicture = false) else TagPill(tag)
            }
        }
    }
}

@OptIn(ExperimentalFoundationApi::class)
@Composable
private fun Cover(
    title: String,
    imageUrl: String?,
    onPlay: () -> Unit,
    onMenu: () -> Unit,
    playsOnTap: Boolean,
    modifier: Modifier,
    look: CoverLook? = null,
    tagSpoken: String? = null,
    overlay: @Composable androidx.compose.foundation.layout.BoxScope.() -> Unit,
) {
    val action = phoneString(if (playsOnTap) R.string.mobile_card_play else R.string.mobile_card_details, title)
    val spoken = listOfNotNull(action, tagSpoken).joinToString(", ")
    val menu = phoneString(R.string.mobile_card_menu)
    // The heart lies over the cover, not in it, so the rounded corner does not cut its target.
    Box(modifier) {
        Box(
            Modifier.fillMaxSize().clip(RoundedCornerShape(CardDimens.Corner))
                // The long press gives its short haptic by itself.
                .combinedClickable(onLongClickLabel = menu, onLongClick = onMenu, hapticFeedbackEnabled = true, onClick = onPlay)
                .semantics { contentDescription = spoken },
        ) {
            Artwork(imageUrl, null, Modifier.fillMaxSize())
            overlay()
        }
        if (look != null && look.heart) CoverHeart(look.workId, title, Modifier.align(Alignment.TopEnd))
    }
}

/** The text of a card, a tap target of its own. */
@OptIn(ExperimentalFoundationApi::class)
@Composable
private fun CardText(
    title: String,
    subtitle: String?,
    onDetails: () -> Unit,
    onMenu: () -> Unit,
    modifier: Modifier,
    titleSize: Int = 14,
    titleWeight: FontWeight = FontWeight.Normal,
    verticalArrangement: Arrangement.Vertical = Arrangement.Top,
    topSpace: Int = 8,
    /** Under a cover: the tap target is taller than the room the text takes. */
    hangs: Boolean = false,
    mark: CardMark = CardMark.None,
) {
    val language = (mark as? CardMark.Audio)?.language ?: (mark as? CardMark.Subtitles)?.language
    val details = phoneString(R.string.mobile_card_details, title)
    val spoken = if (language == null) details else "$details, ${markDescription(mark)}"
    val menu = phoneString(R.string.mobile_card_menu)
    Column(
        modifier
            .then(
                if (hangs) Modifier.tapOverhang(CardDimens.TextHeight, CardDimens.TextOverhang)
                else Modifier.heightIn(min = CardDimens.TextHeight),
            )
            .combinedClickable(onLongClickLabel = menu, onLongClick = onMenu, hapticFeedbackEnabled = true, onClick = onDetails)
            .semantics { contentDescription = spoken }
            .then(if (hangs) Modifier.insideOverhang(CardDimens.TextOverhang) else Modifier)
            .padding(top = topSpace.dp),
        verticalArrangement = verticalArrangement,
    ) {
        // The title gives way first; the language stands at the cover's edge, in a list right behind the title.
        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(4.dp)) {
            Text(
                title, Modifier.weight(1f, fill = hangs), fontSize = titleSize.sp, lineHeight = (titleSize + 3).sp, fontWeight = titleWeight,
                maxLines = 1, overflow = TextOverflow.Ellipsis,
            )
            if (language != null) {
                Flag(language, width = 16.dp, height = 11.dp, color = Phone.colors.muted)
                if (mark is CardMark.Subtitles) {
                    Text("CC", color = Phone.colors.muted, fontSize = 10.sp, lineHeight = 12.sp, fontWeight = FontWeight.Bold)
                }
            }
        }
        if (subtitle != null) {
            Text(
                subtitle, color = Phone.colors.muted, fontSize = 12.5.sp, lineHeight = 15.sp, maxLines = 1, overflow = TextOverflow.Ellipsis,
                modifier = Modifier.padding(top = 3.dp),
            )
        }
    }
}
