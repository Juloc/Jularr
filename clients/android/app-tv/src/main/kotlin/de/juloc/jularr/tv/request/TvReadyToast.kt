package de.juloc.jularr.tv.request

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.Text
import de.juloc.jularr.tv.R
import de.juloc.jularr.tv.TvArtwork
import de.juloc.jularr.tv.home.HomeCard
import de.juloc.jularr.tv.tvString

private val Corner = 12.dp
private val Padding = 8.dp
private val Gap = 10.dp
private val PosterWidth = 36.dp
private val PosterHeight = 54.dp
private val PosterCorner = 5.dp
private val MaxWidth = 300.dp

/** The short note at the top when a requested title is there; it takes no focus and goes by itself. */
@Composable
internal fun TvReadyToast(card: HomeCard, serverOrigin: String, requestHeaders: Map<String, String>, modifier: Modifier = Modifier) {
    val scheme = MaterialTheme.colorScheme
    Row(
        modifier.widthIn(max = MaxWidth).clip(RoundedCornerShape(Corner)).background(scheme.surfaceVariant).padding(Padding),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(Gap),
    ) {
        TvArtwork(card.imageUrl, serverOrigin, requestHeaders, contentDescription = null, modifier = Modifier.size(PosterWidth, PosterHeight).clip(RoundedCornerShape(PosterCorner)))
        Column(Modifier.padding(end = Gap)) {
            Text(
                tvString(R.string.tv_home_ready_title, card.title), color = scheme.onSurface, fontSize = 14.sp,
                fontWeight = FontWeight.Medium, maxLines = 1, overflow = TextOverflow.Ellipsis,
            )
            Text(tvString(R.string.tv_home_ready_line), color = scheme.onSurfaceVariant, fontSize = 11.sp, maxLines = 1)
        }
    }
}
