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

/** A poster with its mark and its title below. A null [size] fills the width, for a grid. */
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
) {
    val width = if (size == null) Modifier.fillMaxWidth() else Modifier.width(size.width)
    val cover = if (size == null) Modifier.fillMaxWidth().aspectRatio(CardDimens.GridRatio) else Modifier.size(size)
    Column(modifier.then(width)) {
        Cover(title, imageUrl, onPlay, onMenu, playsOnTap, cover) { CardMarkView(mark) }
        CardText(title, subtitle, onDetails, onMenu, Modifier.fillMaxWidth(), hangs = true)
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
) {
    Column(modifier.width(CardDimens.Wide.width)) {
        Cover(title, imageUrl, onPlay, onMenu, playsOnTap, Modifier.size(CardDimens.Wide)) {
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

/** A search result: a small cover, the title beside it and the mark at the end. */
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
) {
    Row(
        modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 8.dp),
        horizontalArrangement = Arrangement.spacedBy(13.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Cover(title, imageUrl, onPlay, onMenu, playsOnTap, Modifier.size(CardDimens.Row)) {}
        CardText(
            title, subtitle, onDetails, onMenu, Modifier.weight(1f).heightIn(min = CardDimens.Row.height),
            titleSize = 15, titleWeight = FontWeight.Medium, verticalArrangement = Arrangement.Center, topSpace = 0,
        )
        CardMarkPill(mark, onPicture = false)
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
    overlay: @Composable androidx.compose.foundation.layout.BoxScope.() -> Unit,
) {
    val spoken = phoneString(if (playsOnTap) R.string.mobile_card_play else R.string.mobile_card_details, title)
    val menu = phoneString(R.string.mobile_card_menu)
    Box(
        modifier.clip(RoundedCornerShape(CardDimens.Corner))
            // The long press gives its short haptic by itself.
            .combinedClickable(onLongClickLabel = menu, onLongClick = onMenu, hapticFeedbackEnabled = true, onClick = onPlay)
            .semantics { contentDescription = spoken },
    ) {
        Artwork(imageUrl, null, Modifier.fillMaxSize())
        overlay()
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
) {
    val spoken = phoneString(R.string.mobile_card_details, title)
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
        Text(title, fontSize = titleSize.sp, lineHeight = (titleSize + 3).sp, fontWeight = titleWeight, maxLines = 1, overflow = TextOverflow.Ellipsis)
        if (subtitle != null) {
            Text(
                subtitle, color = Phone.colors.muted, fontSize = 12.5.sp, lineHeight = 15.sp, maxLines = 1, overflow = TextOverflow.Ellipsis,
                modifier = Modifier.padding(top = 3.dp),
            )
        }
    }
}
