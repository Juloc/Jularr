package de.juloc.jularr.tv

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.tv.material3.Border
import androidx.tv.material3.Card
import androidx.tv.material3.CardDefaults
import androidx.tv.material3.Glow
import androidx.tv.material3.MaterialTheme

/** Sizes of the shared cards, so every row on every screen lines up. */
internal object TvCardSize {
    val PosterWidth: Dp = 136.dp
    val WideWidth: Dp = 224.dp
    val RowSpacing: Dp = 20.dp
}

private val CardShape = RoundedCornerShape(10.dp)

/**
 * Native Android TV focus: the card grows, gets a bright outline and a soft glow, like the system launcher.
 * The outline color comes from the theme, never a literal.
 */
@Composable
private fun TvMediaCard(
    onClick: () -> Unit,
    modifier: Modifier,
    focusRequester: FocusRequester?,
    onFocused: () -> Unit,
    content: @Composable () -> Unit,
) {
    val outline = MaterialTheme.colorScheme.onSurface
    Card(
        onClick = onClick,
        modifier = modifier
            .then(if (focusRequester != null) Modifier.focusRequester(focusRequester) else Modifier)
            .onFocusChanged { if (it.isFocused) onFocused() },
        shape = CardDefaults.shape(CardShape),
        colors = CardDefaults.colors(containerColor = MaterialTheme.colorScheme.surfaceVariant),
        scale = CardDefaults.scale(focusedScale = 1.08f),
        border = CardDefaults.border(
            focusedBorder = Border(BorderStroke(3.dp, outline), shape = CardShape),
        ),
        glow = CardDefaults.glow(
            focusedGlow = Glow(elevationColor = MaterialTheme.colorScheme.primary.copy(alpha = 0.5f), elevation = 12.dp),
        ),
    ) {
        content()
    }
}

/** A bare 2:3 poster. Its title and details show in the screen's spotlight while it has focus, not under it. */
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
) {
    val size = if (fillWidth) Modifier.fillMaxWidth() else Modifier.width(TvCardSize.PosterWidth)
    TvMediaCard(onClick, modifier.then(size).aspectRatio(2f / 3f), focusRequester, onFocused) {
        TvArtwork(
            url = imageUrl,
            serverOrigin = serverOrigin,
            requestHeaders = requestHeaders,
            contentDescription = title,
            modifier = Modifier.fillMaxSize(),
        )
    }
}

/** A bare 16:9 still with an optional progress bar laid over its bottom edge. */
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
) {
    TvMediaCard(onClick, modifier.width(TvCardSize.WideWidth).aspectRatio(16f / 9f), focusRequester, onFocused) {
        Box(Modifier.fillMaxSize()) {
            TvArtwork(
                url = imageUrl,
                serverOrigin = serverOrigin,
                requestHeaders = requestHeaders,
                contentDescription = title,
                modifier = Modifier.fillMaxSize(),
            )
            if (progress != null) {
                Box(
                    Modifier.align(Alignment.BottomStart).fillMaxWidth().height(36.dp)
                        .background(Brush.verticalGradient(listOf(Color.Transparent, Color.Black.copy(alpha = 0.7f)))),
                )
                Box(
                    Modifier.align(Alignment.BottomStart).padding(10.dp).fillMaxWidth().height(4.dp)
                        .background(Color.White.copy(alpha = 0.3f), RoundedCornerShape(2.dp)),
                ) {
                    Box(
                        Modifier.fillMaxHeight().fillMaxWidth(progress.coerceIn(0f, 1f))
                            .background(MaterialTheme.colorScheme.primary, RoundedCornerShape(2.dp)),
                    )
                }
            }
        }
    }
}
