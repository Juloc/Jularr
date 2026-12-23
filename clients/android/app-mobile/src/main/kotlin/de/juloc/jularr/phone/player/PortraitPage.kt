package de.juloc.jularr.phone.player

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.R
import de.juloc.jularr.core.api.catalog.TvWorkEpisodeV1
import de.juloc.jularr.core.app.media.EpisodeTitle
import de.juloc.jularr.core.app.player.TimeText
import de.juloc.jularr.phone.ui.Artwork
import de.juloc.jularr.phone.ui.Flag
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.bottomBarHeight
import de.juloc.jularr.phone.ui.phoneString
import de.juloc.jularr.phone.ui.sideBarsPadding

/** Below the video: what runs, the choices and the episodes of its season. */
@Composable
internal fun PortraitPage(binding: PlayerBinding, modifier: Modifier = Modifier) {
    val state = binding.state
    val playable = remember(state.episodes) { state.episodes.filter { it.mediaAssetId != null } }
    LazyColumn(modifier.sideBarsPadding(), contentPadding = PaddingValues(bottom = 16.dp + bottomBarHeight())) {
        item(key = "header") { Header(binding) }
        if (playable.isNotEmpty()) {
            item(key = "episodes") {
                Text(
                    phoneString(R.string.mobile_player_episodes), fontSize = 18.sp, fontWeight = FontWeight.Medium,
                    modifier = Modifier.padding(start = 16.dp, end = 16.dp, top = 24.dp, bottom = 11.dp),
                )
            }
            items(playable, key = { it.id }) { episode -> EpisodeRow(binding, episode) }
        }
    }
}

@Composable
private fun Header(binding: PlayerBinding) {
    val state = binding.state
    val asset = state.neighbours.current
    Column(Modifier.padding(start = 16.dp, end = 16.dp, top = 18.dp)) {
        val unitTitle = EpisodeTitle.own(asset?.unitTitle, asset?.unitNumber)?.takeIf { it != asset?.canonicalTitle }
        Text(unitTitle ?: asset?.canonicalTitle.orEmpty(), fontSize = 20.sp, fontWeight = FontWeight.Medium, lineHeight = 25.sp)
        if (unitTitle != null) Text(asset?.canonicalTitle.orEmpty(), color = Phone.colors.meta, fontSize = 14.5.sp, modifier = Modifier.padding(top = 5.dp))
        val line = unitLine(asset, name = false)
        if (line.isNotEmpty()) Text(line, color = Phone.colors.meta, fontSize = 14.5.sp, modifier = Modifier.padding(top = 3.dp))
    }
    Choices(binding)
}

@Composable
private fun Choices(binding: PlayerBinding) {
    val state = binding.state
    val screen = binding.screen
    val soft = Phone.colors.soft
    Row(
        Modifier.horizontalScroll(rememberScrollState()).padding(start = 16.dp, end = 16.dp, top = 8.dp),
        horizontalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        val audio = state.tracks.firstOrNull { it.key == state.audioKey }?.language
        Chip(phoneString(R.string.mobile_player_audio), { screen.open(PlayerPanel.AUDIO) }, fill = soft) {
            if (audio != null) Flag(audio) else ChipIcon(PhoneIcons.Audio)
        }
        val subtitle = state.tracks.firstOrNull { it.key == state.subtitleKey }?.language
        Chip(phoneString(R.string.mobile_player_subtitles), { screen.open(PlayerPanel.SUBTITLES) }, fill = soft) {
            if (subtitle != null) Flag(subtitle) else ChipIcon(PhoneIcons.Subtitles)
        }
        Chip(TimeText.speed(state.speed, playerLocale()), { screen.open(PlayerPanel.SPEED) }, fill = soft) { ChipIcon(PlayerIcons.Speed) }
        Chip(qualityText(state), { screen.open(PlayerPanel.QUALITY) }, fill = soft) { ChipIcon(PhoneIcons.Versions) }
        if (state.chapters.isNotEmpty()) {
            Chip(
                null, { screen.open(PlayerPanel.CHAPTERS) }, fill = soft, label = phoneString(R.string.mobile_player_chapters),
            ) { ChipIcon(PlayerIcons.Chapters) }
        }
    }
}

@Composable
private fun EpisodeRow(binding: PlayerBinding, episode: TvWorkEpisodeV1) {
    val state = binding.state
    val assetId = episode.mediaAssetId ?: return
    val running = assetId == state.assetId
    val number = TimeText.number(episode.number)
    val name = EpisodeTitle.own(episode.title, episode.number)?.let { "$number. $it" }
        ?: phoneString(R.string.mobile_player_episode, number)
    Row(
        Modifier.fillMaxWidth().background(if (running) Phone.colors.soft else Color.Transparent)
            .clickable { binding.controller.play(assetId) }
            .padding(horizontal = 16.dp, vertical = 7.dp),
        horizontalArrangement = Arrangement.spacedBy(13.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Box(Modifier.size(138.dp, 78.dp).clip(RoundedCornerShape(10.dp))) {
            Artwork(episode.imageUrl, null, Modifier.size(138.dp, 78.dp))
            if (running) {
                Box(
                    Modifier.align(Alignment.BottomCenter).padding(start = 8.dp, end = 8.dp, bottom = 7.dp).fillMaxWidth()
                        .height(3.5.dp).clip(CircleShape).background(Color(0x66FFFFFF))
                        .drawBehind {
                            val done = if (state.durationMs > 0) state.positionMs.toFloat() / state.durationMs else 0f
                            drawRect(Color.White, size = Size(size.width * done.coerceIn(0f, 1f), size.height))
                        },
                )
            }
        }
        Column(Modifier.weight(1f)) {
            Text(name, fontSize = 14.5.sp, fontWeight = FontWeight.Medium, lineHeight = 19.sp)
            val second = if (running) {
                phoneString(R.string.mobile_player_playing)
            } else {
                episode.runtimeMinutes?.let { phoneString(R.string.mobile_player_minutes, it) }
            }
            if (second != null) Text(second, color = Phone.colors.muted, fontSize = 12.5.sp, modifier = Modifier.padding(top = 4.dp))
        }
    }
}
