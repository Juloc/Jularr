package de.juloc.jularr.phone.details

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.lazy.LazyListScope
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.R
import de.juloc.jularr.core.app.details.DetailsEpisode
import de.juloc.jularr.core.app.details.DetailsKind
import de.juloc.jularr.core.app.details.DetailsState
import de.juloc.jularr.core.app.details.PlayChoice
import de.juloc.jularr.core.app.details.shownSeason
import de.juloc.jularr.core.app.media.EpisodeTitle
import de.juloc.jularr.phone.ui.Artwork
import de.juloc.jularr.phone.ui.Chip
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.phoneString

@Composable
internal fun seasonName(number: Int): String =
    if (number == 0) phoneString(R.string.mobile_details_specials) else phoneString(R.string.mobile_details_season_number, number)

/** The season pill and the episodes of the chosen season. */
internal fun LazyListScope.episodes(state: DetailsState, callbacks: DetailsCallbacks, onSeasons: () -> Unit) {
    if (state.head?.kind != DetailsKind.SERIES) return
    val seasons = state.seasons.orEmpty()
    val next = (state.play as? PlayChoice.Episode)?.episode
    val number = shownSeason(seasons, state.chosenSeason, next) ?: return
    item(key = "season", contentType = "season") {
        Chip(
            seasonName(number), onSeasons, Modifier.padding(start = 16.dp, top = 18.dp, bottom = 4.dp),
            choice = true, height = 40.dp, textSize = 15.5.sp,
        )
    }
    val episodes = seasons.first { it.number == number }.episodes
    items(episodes, key = { "episode:${it.id}" }, contentType = { "episode" }) { episode ->
        EpisodeRow(episode) { callbacks.onPlay(episode.mediaAssetId) }
    }
}

@Composable
private fun EpisodeRow(episode: DetailsEpisode, onPlay: () -> Unit) {
    val number = episode.number.stripTrailingZeros().toPlainString()
    val name = EpisodeTitle.own(episode.title, episode.number)?.let { "$number. $it" }
        ?: phoneString(R.string.mobile_details_episode, number)
    val line = episode.minutesLeft?.let { phoneString(R.string.mobile_minutes_left, it) }
        ?: episode.runtimeMinutes?.let { phoneString(R.string.mobile_minutes, it) }
    Row(
        Modifier.fillMaxWidth().graphicsLayer { alpha = if (episode.available) 1f else 0.5f }
            .clickable(enabled = episode.available, onClick = onPlay).padding(horizontal = 16.dp, vertical = 7.dp),
        horizontalArrangement = Arrangement.spacedBy(13.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Box(Modifier.size(138.dp, 78.dp).clip(RoundedCornerShape(10.dp))) {
            Artwork(episode.imageUrl, null, Modifier.fillMaxSize())
            episode.progress?.let { progress ->
                Box(
                    Modifier.align(Alignment.BottomCenter).padding(start = 8.dp, end = 8.dp, bottom = 7.dp)
                        .fillMaxWidth().height(3.5.dp).clip(CircleShape).background(Color(0x66FFFFFF)),
                ) {
                    Box(Modifier.fillMaxHeight().fillMaxWidth(progress).background(Color.White))
                }
            }
        }
        Column(Modifier.weight(1f)) {
            Text(name, fontSize = 14.5.sp, lineHeight = 19.sp, fontWeight = FontWeight.Medium, maxLines = 2, overflow = TextOverflow.Ellipsis)
            line?.let { Text(it, color = Phone.colors.muted, fontSize = 12.5.sp, modifier = Modifier.padding(top = 4.dp)) }
        }
        if (episode.completed) {
            Icon(
                PhoneIcons.Check, contentDescription = phoneString(R.string.mobile_details_watched),
                tint = Phone.colors.muted, modifier = Modifier.size(21.dp),
            )
        }
    }
}
