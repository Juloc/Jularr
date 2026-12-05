package de.juloc.jularr.tv

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.remember
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.tv.material3.Button
import androidx.tv.material3.Icon
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.Text
import de.juloc.jularr.core.api.catalog.TvWorkEpisodeV1
import de.juloc.jularr.core.model.AnimeDetail


/**
 * V1 representation of the ORIGINAL TvEpisodeScreen layout.
 * Learning coverage is intentionally absent: V1 does not supply the legacy cue DTOs.
 */
@Composable
internal fun TvV1EpisodeDetailScreen(
    work: AnimeDetail,
    episode: TvWorkEpisodeV1,
    serverOrigin: String,
    requestHeaders: Map<String, String>,
    onPlay: () -> Unit,
    onBack: () -> Unit,
) {
    val fraction = tvV1EpisodeProgressFraction(episode.resumePositionMs, episode.durationMs)
    val resumable = fraction != null && fraction > 0f && !episode.isCompleted
    val playFocus = remember(episode.id) { FocusRequester() }
    LaunchedEffect(episode.id) {
        repeat(10) {
            withFrameNanos { }
            if (runCatching { playFocus.requestFocus() }.isSuccess) return@LaunchedEffect
        }
    }
    // Same layout as the title page: backdrop, then the facts; the remote's Back returns to the episodes.
    Box(Modifier.fillMaxSize().background(MaterialTheme.colorScheme.background)) {
        TvBackdrop(episode.imageUrl ?: work.bannerImageUrl ?: work.coverImageUrl, serverOrigin, requestHeaders)
        Column(
            modifier = Modifier.fillMaxWidth(0.58f).padding(start = 56.dp, top = 72.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            Text(
                "${work.title}   ${tvV1EpisodeLabel(episode)}",
                style = MaterialTheme.typography.titleMedium,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
            Text(
                episode.title ?: tvV1EpisodeLabel(episode),
                style = MaterialTheme.typography.displaySmall,
                color = MaterialTheme.colorScheme.onSurface,
                maxLines = 2,
                overflow = TextOverflow.Ellipsis,
            )
            val facts = listOfNotNull(
                episode.runtimeMinutes?.let { "$it Min." },
                if (episode.isCompleted) "Gesehen" else null,
                if (episode.mediaAssetId == null) "Nicht verfügbar" else null,
                if (resumable) "Weiter bei ${formatTvChapterTime(requireNotNull(episode.resumePositionMs))}" else null,
            )
            if (facts.isNotEmpty()) {
                Row(horizontalArrangement = Arrangement.spacedBy(18.dp)) {
                    facts.forEach { Text(it, style = MaterialTheme.typography.titleSmall, color = MaterialTheme.colorScheme.onSurfaceVariant) }
                }
            }
            episode.overview?.takeIf { it.isNotBlank() }?.let {
                Text(
                    it,
                    style = MaterialTheme.typography.bodyLarge,
                    color = MaterialTheme.colorScheme.onSurface.copy(alpha = 0.85f),
                    maxLines = 5,
                    overflow = TextOverflow.Ellipsis,
                )
            }
            Button(
                enabled = episode.playableMediaAssetId() != null,
                onClick = onPlay,
                modifier = Modifier.padding(top = 8.dp).focusRequester(playFocus),
            ) {
                Icon(Icons.Filled.PlayArrow, contentDescription = null)
                Text(" " + if (resumable) "Fortsetzen" else "Abspielen", style = MaterialTheme.typography.titleMedium)
            }
        }
    }
}

internal fun tvV1EpisodeLabel(episode: TvWorkEpisodeV1): String =
    "S${episode.seasonNumber} E${episode.number.stripTrailingZeros().toPlainString()}"

internal fun tvV1EpisodeProgressFraction(positionMs: Long?, durationMs: Long?): Float? {
    if (positionMs == null || durationMs == null || durationMs <= 0) return null
    return (positionMs.toDouble() / durationMs.toDouble()).coerceIn(0.0, 1.0).toFloat()
}
