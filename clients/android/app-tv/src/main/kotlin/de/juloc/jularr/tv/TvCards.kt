package de.juloc.jularr.tv

import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.tween
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.layout.wrapContentWidth
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.geometry.Rect
import androidx.compose.ui.input.key.Key
import androidx.compose.ui.input.key.KeyEvent
import androidx.compose.ui.input.key.KeyEventType
import androidx.compose.ui.input.key.key
import androidx.compose.ui.input.key.onPreviewKeyEvent
import androidx.compose.ui.input.key.type
import androidx.compose.ui.layout.LayoutCoordinates
import androidx.compose.ui.layout.boundsInRoot
import androidx.compose.ui.layout.onGloballyPositioned
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.Text
import de.juloc.jularr.tv.settings.ThemeChoice

/** Sizes of the shared cards, so every row on every screen lines up. */
internal object TvCardSize {
    val PosterWidth: Dp = 136.dp
    val WideWidth: Dp = 224.dp
    val RowSpacing: Dp = 20.dp
    val Corner: Dp = 8.dp
    val PosterCaptionHeight: Dp = 30.dp
    val PosterCaptionWidth: Dp = 220.dp
    val WideCaptionHeight: Dp = 58.dp

    /** Clears the grown card. */
    val CaptionGap: Dp = 12.dp
    val ProgressHeight: Dp = 3.dp
    val ProgressInset: Dp = 7.dp
    val ProgressBottom: Dp = 6.dp
    val CaptionTitleSize = 12.5.sp
    val CaptionLineSize = 11.sp
    const val FocusScaleMillis = 100
}

private val CardShape = RoundedCornerShape(TvCardSize.Corner)

/**
 * A card the remote can land on: it grows a little and gets one thin light line on its edge, nothing else.
 * Only this card recomposes when it gains or loses focus.
 */
@Composable
private fun TvMediaCard(
    onClick: () -> Unit,
    modifier: Modifier,
    ratio: Float,
    focusRequester: FocusRequester?,
    onFocused: () -> Unit,
    captionHeight: Dp,
    onLongPress: ((Rect, FocusRequester) -> Unit)?,
    held: Boolean,
    caption: @Composable (focused: Boolean) -> Unit,
    content: @Composable BoxScope.() -> Unit,
) {
    var focused by remember { mutableStateOf(false) }
    // A card whose menu is open keeps its look while the remote is in the menu.
    val lit = focused || held
    val scale = animateFloatAsState(if (lit) TvCardFocus.Scale else 1f, tvMotion(tween(TvCardSize.FocusScaleMillis)), label = "card-scale")
    val own = remember { FocusRequester() }
    val requester = focusRequester ?: own
    val press = remember { LongPress() }
    var coordinates by remember { mutableStateOf<LayoutCoordinates?>(null) }
    val line = MaterialTheme.colorScheme.inverseSurface
    val surface = MaterialTheme.colorScheme.surfaceVariant
    Column(modifier) {
        Box(
            Modifier
                .fillMaxWidth()
                .aspectRatio(ratio)
                .focusRequester(requester)
                .onFocusChanged {
                    focused = it.isFocused
                    if (it.isFocused) onFocused()
                }
                .graphicsLayer {
                    scaleX = scale.value
                    scaleY = scale.value
                }
                .onGloballyPositioned { coordinates = it }
                .clip(CardShape)
                .background(surface)
                .tvEdgeLine(line, TvCardSize.Corner) { lit }
                .onPreviewKeyEvent { event ->
                    press.handle(event, onClick, onLongPress != null) {
                        coordinates?.takeIf { it.isAttached }?.let { onLongPress?.invoke(it.boundsInRoot(), requester) }
                    }
                }
                .clickable(interactionSource = null, indication = null, onClick = onClick),
            content = content,
        )
        if (captionHeight > 0.dp) {
            Box(Modifier.fillMaxWidth().height(captionHeight).padding(top = TvCardSize.CaptionGap)) { caption(lit) }
        }
    }
}

/** Tells a short press of the select key from a long one: the click comes on release, the long press while the key is held. */
private class LongPress {
    private var down = false
    private var fired = false

    fun handle(event: KeyEvent, onClick: () -> Unit, enabled: Boolean, onLong: () -> Unit): Boolean {
        if (!enabled || event.key !in SelectKeys) return false
        when (event.type) {
            KeyEventType.KeyDown -> when {
                event.nativeKeyEvent.repeatCount == 0 -> { down = true; fired = false }
                down && !fired -> { fired = true; onLong() }
            }
            KeyEventType.KeyUp -> {
                val short = down && !fired
                down = false
                fired = false
                if (short) onClick()
            }
        }
        return true
    }
}

private val SelectKeys = setOf(Key.DirectionCenter, Key.Enter, Key.NumPadEnter)

/**
 * A 2:3 poster. With a [caption] (title and year) a line is always reserved under it and the text shows while the card has
 * focus, so nothing moves; [mark] adds the language or download mark.
 */
@Composable
internal fun TvPosterCard(
    title: String,
    imageUrl: String?,
    serverOrigin: String,
    requestHeaders: Map<String, String>,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    focusRequester: FocusRequester? = null,
    onFocused: () -> Unit = {},
    fillWidth: Boolean = false,
    width: Dp = TvCardSize.PosterWidth,
    caption: String? = null,
    mark: TvCardMark = TvCardMark.None,
    onLongPress: ((Rect, FocusRequester) -> Unit)? = null,
    held: Boolean = false,
    /** The caption shows without focus too, within the card's width. */
    captionAlways: Boolean = false,
) {
    val size = if (fillWidth) Modifier.fillMaxWidth() else Modifier.width(width)
    TvMediaCard(
        onClick = onClick,
        modifier = modifier.then(size),
        ratio = 2f / 3f,
        focusRequester = focusRequester,
        onFocused = onFocused,
        captionHeight = if (caption != null) TvCardSize.PosterCaptionHeight else 0.dp,
        onLongPress = onLongPress,
        held = held,
        caption = { focused ->
            // Only the focused card shows its line, so a long title may run past the edge of a narrow poster.
            if (captionAlways && caption != null) CaptionText(caption)
            else if (focused && caption != null) {
                Box(Modifier.wrapContentWidth(Alignment.Start, unbounded = true).widthIn(max = TvCardSize.PosterCaptionWidth)) { CaptionText(caption) }
            }
        },
    ) {
        TvArtwork(
            url = imageUrl,
            serverOrigin = serverOrigin,
            requestHeaders = requestHeaders,
            contentDescription = title,
            modifier = Modifier.fillMaxSize(),
        )
        TvCardMarkView(mark)
    }
}

/**
 * A 16:9 still with an optional progress bar on its bottom edge. With a [captionTitle] two lines of title and one line
 * ([captionLine]) are always reserved under it.
 */
@Composable
internal fun TvWideCard(
    title: String,
    imageUrl: String?,
    serverOrigin: String,
    requestHeaders: Map<String, String>,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    progress: Float? = null,
    focusRequester: FocusRequester? = null,
    onFocused: () -> Unit = {},
    width: Dp = TvCardSize.WideWidth,
    captionTitle: String? = null,
    captionLine: String? = null,
    onLongPress: ((Rect, FocusRequester) -> Unit)? = null,
    held: Boolean = false,
    mark: TvCardMark = TvCardMark.None,
) {
    TvMediaCard(
        onClick = onClick,
        modifier = modifier.width(width),
        ratio = 16f / 9f,
        focusRequester = focusRequester,
        onFocused = onFocused,
        captionHeight = if (captionTitle != null) TvCardSize.WideCaptionHeight else 0.dp,
        onLongPress = onLongPress,
        held = held,
        caption = {
            Column {
                CaptionText(captionTitle.orEmpty(), maxLines = 2, bright = true)
                if (captionLine != null) CaptionText(captionLine, bright = false)
            }
        },
    ) {
        TvArtwork(
            url = imageUrl,
            serverOrigin = serverOrigin,
            requestHeaders = requestHeaders,
            contentDescription = title,
            modifier = Modifier.fillMaxSize(),
        )
        TvCardMarkView(mark)
        if (progress != null) {
            Box(
                Modifier.align(Alignment.BottomStart).padding(horizontal = TvCardSize.ProgressInset, vertical = TvCardSize.ProgressBottom).fillMaxWidth().height(TvCardSize.ProgressHeight)
                    .background(TvPalette.OnSurface.copy(alpha = 0.35f), CircleShape),
            ) {
                Box(
                    Modifier.fillMaxHeight().fillMaxWidth(progress.coerceIn(0f, 1f))
                        // On the picture, so bright in light mode too.
                        .background(TvAccent.of(ThemeChoice.theme.accent, light = false), CircleShape),
                )
            }
        }
    }
}

@Composable
private fun CaptionText(text: String, maxLines: Int = 1, bright: Boolean = true) {
    Text(
        text,
        style = MaterialTheme.typography.bodySmall,
        color = if (bright) MaterialTheme.colorScheme.onSurface else MaterialTheme.colorScheme.onSurfaceVariant,
        maxLines = maxLines,
        overflow = TextOverflow.Ellipsis,
        fontSize = if (bright) TvCardSize.CaptionTitleSize else TvCardSize.CaptionLineSize,
    )
}
