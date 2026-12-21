package de.juloc.jularr.tv

import androidx.compose.animation.Crossfade
import androidx.compose.animation.core.tween
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.tv.material3.MaterialTheme

private const val BACKDROP_FADE_MS = 200

/** A title's backdrop on the top right of the page, fading into the page under the text and towards the bottom. */
@Composable
internal fun TvBackdrop(imageUrl: String?, serverOrigin: String, requestHeaders: Map<String, String>) {
    val background = MaterialTheme.colorScheme.background
    Box(Modifier.fillMaxWidth().aspectRatio(16f / 9f)) {
        Crossfade(imageUrl, animationSpec = tween(BACKDROP_FADE_MS), label = "backdrop") { url ->
            if (url != null) {
                Box(Modifier.fillMaxSize()) {
                    TvArtwork(url, serverOrigin, requestHeaders, contentDescription = null,
                        modifier = Modifier.align(Alignment.TopEnd).fillMaxWidth(0.72f).aspectRatio(16f / 9f))
                }
            }
        }
        Box(Modifier.fillMaxSize().background(Brush.horizontalGradient(
            0.0f to background, 0.30f to background, 0.62f to background.copy(alpha = 0.35f), 1.0f to Color.Transparent)))
        Box(Modifier.fillMaxSize().background(Brush.verticalGradient(
            0.0f to Color.Transparent, 0.45f to background.copy(alpha = 0.25f), 0.72f to background)))
    }
}
