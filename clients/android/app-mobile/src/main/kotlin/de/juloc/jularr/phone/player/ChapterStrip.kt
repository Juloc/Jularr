package de.juloc.jularr.phone.player

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.lazy.rememberLazyListState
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
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackChapter
import de.juloc.jularr.core.app.player.Chapters
import de.juloc.jularr.core.app.player.TimeText
import de.juloc.jularr.phone.ui.Phone

/** The player's chapters. */
@Composable
internal fun ChapterStrip(binding: PlayerBinding, edge: Dp, textColor: Color, onPick: () -> Unit) {
    val state = binding.state
    ChapterCards(state.chapters, state.sheets, { state.positionMs }, edge, textColor) {
        binding.controller.seekTo(it)
        onPick()
    }
}

/** The chapters as pictures; the running one has a ring and shows how far it is. */
@Composable
internal fun ChapterCards(
    chapters: List<TvV1PlaybackChapter>,
    sheets: PreviewSheets?,
    position: () -> Long,
    edge: Dp,
    textColor: Color,
    onPick: (startMs: Long) -> Unit,
) {
    val starts = remember(chapters) { chapters.map { it.startMs } }
    val running = Chapters.at(starts, position())
    val list = rememberLazyListState((running - 2).coerceAtLeast(0))
    LazyRow(
        state = list,
        contentPadding = PaddingValues(horizontal = edge),
        horizontalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        itemsIndexed(chapters, key = { _, chapter -> chapter.chapterIndex }) { index, chapter ->
            Column(
                Modifier.width(190.dp).clickable { onPick(chapter.startMs) },
            ) {
                val shape = RoundedCornerShape(10.dp)
                Box(
                    Modifier.size(190.dp, 107.dp).clip(shape)
                        .then(if (index == running) Modifier.border(2.dp, textColor, shape) else Modifier),
                ) {
                    PreviewPicture(sheets, Chapters.pictureAt(chapter), Modifier.size(190.dp, 107.dp))
                    if (index == running) {
                        Box(
                            Modifier.align(Alignment.BottomCenter).padding(8.dp).fillMaxWidth().height(3.5.dp).clip(CircleShape)
                                .background(PlayerShade.Track)
                                .drawBehind { drawRect(Color.White, size = Size(size.width * Chapters.progress(chapter, position()), size.height)) },
                        )
                    }
                }
                Text(
                    chapterName(chapter), color = textColor, fontSize = 14.sp, maxLines = 1, overflow = TextOverflow.Ellipsis,
                    modifier = Modifier.padding(top = 8.dp),
                )
                Text(TimeText.time(chapter.startMs), color = Phone.colors.muted, fontSize = 12.5.sp, modifier = Modifier.padding(top = 3.dp))
            }
        }
    }
}
