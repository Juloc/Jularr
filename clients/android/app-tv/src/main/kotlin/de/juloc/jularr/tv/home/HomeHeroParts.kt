package de.juloc.jularr.tv.home

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Star
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.drawscope.clipRect
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.tv.material3.Icon
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.Text
import de.juloc.jularr.tv.TvCardMark
import de.juloc.jularr.tv.TvCardMarkPill
import de.juloc.jularr.tv.TvPalette
import de.juloc.jularr.tv.tvCenteredStyle

private const val DOT_ALPHA = 0.35f
private const val SOFT_FILL = 0.12f

/** Rating, year, type and the language mark, on one centre line. */
@Composable
internal fun HeroFacts(card: HomeCard) =
    HeroFactsLine(card.rating, listOfNotNull(card.year?.toString(), homeFormatText(card.format)), card.mark)

/** The facts line itself, for any title: star and rating, the facts, the mark. */
@Composable
internal fun HeroFactsLine(rating: Double?, facts: List<String>, mark: TvCardMark, trailing: @Composable () -> Unit = {}) {
    val scheme = MaterialTheme.colorScheme
    val style = tvCenteredStyle(HomeDimens.HeroMetaSize, FontWeight.Normal)
    Row(
        Modifier.padding(bottom = HomeDimens.HeroMetaGap),
        horizontalArrangement = Arrangement.spacedBy(HomeDimens.HeroMetaSpacing),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        rating?.takeIf { it > 0 }?.let { rating ->
            Row(horizontalArrangement = Arrangement.spacedBy(HomeDimens.HeroStarGap), verticalAlignment = Alignment.CenterVertically) {
                // An icon, not the character: that comes from another font and sits lower than the digits.
                Icon(Icons.Filled.Star, contentDescription = null, tint = scheme.onSurfaceVariant, modifier = Modifier.size(HomeDimens.HeroStar))
                Text("%.1f".format(rating), style = style, color = scheme.onSurfaceVariant)
            }
        }
        facts.forEach { Text(it, style = style, color = scheme.onSurfaceVariant) }
        TvCardMarkPill(mark, scheme.onSurface.copy(alpha = SOFT_FILL))
        trailing()
    }
}

/** One dot per title; the current one is a longer pill that fills while the hero waits. Both are drawn from state read at draw time. */
@Composable
internal fun HeroDots(state: HomeHeroState, count: Int, modifier: Modifier) {
    val color = TvPalette.OnSurface // They lie on the picture, which is dark in both modes.
    val dot = HomeDimens.HeroDot
    val gap = HomeDimens.HeroDotGap
    val current = HomeDimens.HeroDotCurrent
    Canvas(modifier.size(dot * (count - 1) + gap * (count - 1) + current, dot)) {
        val d = dot.toPx()
        var x = 0f
        repeat(count) { index ->
            val width = if (index == state.shown) current.toPx() else d
            drawRoundRect(color.copy(alpha = DOT_ALPHA), Offset(x, 0f), Size(width, d), CornerRadius(d / 2))
            if (index == state.shown) {
                clipRect(left = x, right = x + width * state.progress.value) {
                    drawRoundRect(color, Offset(x, 0f), Size(width, d), CornerRadius(d / 2))
                }
            }
            x += width + gap.toPx()
        }
    }
}
