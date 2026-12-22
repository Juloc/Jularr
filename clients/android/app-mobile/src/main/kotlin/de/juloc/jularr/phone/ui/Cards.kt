package de.juloc.jularr.phone.ui

import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.background
import androidx.compose.foundation.combinedClickable
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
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
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.core.app.media.CardMark

internal object CardDimens {
    val PosterWidth = 119.dp
    val PosterHeight = 178.dp
    val WideWidth = 206.dp
    val WideHeight = 116.dp
    val Corner = 10.dp
}

/** A poster with its mark. [title] is what a screen reader says. */
@OptIn(ExperimentalFoundationApi::class)
@Composable
internal fun PosterCard(
    title: String,
    imageUrl: String?,
    mark: CardMark,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    onLongClick: (() -> Unit)? = null,
    width: Dp = CardDimens.PosterWidth,
    height: Dp = CardDimens.PosterHeight,
) {
    Box(
        modifier.size(width, height).clip(RoundedCornerShape(CardDimens.Corner))
            .combinedClickable(onClick = onClick, onLongClick = onLongClick),
    ) {
        Artwork(imageUrl, title, Modifier.fillMaxSize())
        CardMarkView(mark)
    }
}

/** A wide picture with a progress line, the title and a second line. */
@OptIn(ExperimentalFoundationApi::class)
@Composable
internal fun WideCard(
    title: String,
    subtitle: String,
    imageUrl: String?,
    progress: Float?,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    onLongClick: (() -> Unit)? = null,
) {
    Column(modifier.width(CardDimens.WideWidth).combinedClickable(onClick = onClick, onLongClick = onLongClick)) {
        Box(Modifier.size(CardDimens.WideWidth, CardDimens.WideHeight).clip(RoundedCornerShape(CardDimens.Corner))) {
            Artwork(imageUrl, null, Modifier.fillMaxSize())
            if (progress != null) {
                Box(
                    Modifier.align(Alignment.BottomCenter).padding(start = 8.dp, end = 8.dp, bottom = 7.dp)
                        .fillMaxWidth().height(3.5.dp).clip(CircleShape).background(Color(0x66FFFFFF)),
                ) {
                    Box(Modifier.fillMaxHeight().fillMaxWidth(progress.coerceIn(0f, 1f)).clip(CircleShape).background(Color.White))
                }
            }
        }
        Text(title, fontSize = 14.sp, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.padding(top = 8.dp))
        Text(
            subtitle, color = Phone.colors.muted, fontSize = 12.5.sp, maxLines = 1, overflow = TextOverflow.Ellipsis,
            modifier = Modifier.padding(top = 3.dp),
        )
    }
}
