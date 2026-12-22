package de.juloc.jularr.tv.player

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.tv.material3.Text
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackChapter
import de.juloc.jularr.tv.R
import de.juloc.jularr.tv.tvScrollTo
import de.juloc.jularr.tv.tvString

@Composable
internal fun chapterName(chapter: TvV1PlaybackChapter): String =
    PlayerLogic.ownChapterTitle(chapter.title) ?: tvString(R.string.tv_player_chapter, (chapter.chapterIndex + 1).toString())

/** The chapters as pictures; the running one shows how far it is. */
@Composable
internal fun PlayerChapterRow(
    chapters: List<TvV1PlaybackChapter>,
    focused: Int,
    positionMs: Long,
    thumbnails: PlayerThumbnails?,
    modifier: Modifier = Modifier,
) {
    val list = rememberLazyListState((focused - 2).coerceAtLeast(0))
    LaunchedEffect(focused) { list.tvScrollTo((focused - 2).coerceAtLeast(0)) }
    val running = PlayerLogic.chapterAt(chapters.map { it.startMs }, positionMs)
    Column(modifier.fillMaxWidth()) {
        Text(
            tvString(R.string.tv_player_chapters),
            modifier = Modifier.padding(start = PlayerDimens.Edge, bottom = 9.dp),
            color = PlayerColors.Text,
            fontSize = 16.sp,
            fontWeight = FontWeight.Medium,
        )
        LazyRow(
            state = list,
            contentPadding = PaddingValues(horizontal = PlayerDimens.Edge),
            horizontalArrangement = Arrangement.spacedBy(PlayerDimens.ChapterCardGap),
        ) {
            itemsIndexed(chapters, key = { _, chapter -> chapter.chapterIndex }) { index, chapter ->
                Column(Modifier.width(PlayerDimens.ChapterWidth)) {
                    val shape = RoundedCornerShape(8.dp)
                    Box(
                        Modifier.size(PlayerDimens.ChapterWidth, PlayerDimens.ChapterHeight)
                            .then(if (index == focused) Modifier.border(2.dp, PlayerColors.Focus, shape) else Modifier)
                            .padding(2.dp)
                            .clip(shape)
                            .background(PlayerColors.Placeholder),
                    ) {
                        if (thumbnails != null) {
                            // A little into the chapter: it often starts black.
                            val at = chapter.startMs + minOf(10_000L, (chapter.endMs - chapter.startMs) / 2)
                            PlayerThumbnail(thumbnails, at, Modifier.size(PlayerDimens.ChapterWidth, PlayerDimens.ChapterHeight))
                        }
                        if (index == running) {
                            val done = ((positionMs - chapter.startMs).toFloat() / (chapter.endMs - chapter.startMs)).coerceIn(0f, 1f)
                            Box(
                                Modifier.align(Alignment.BottomStart).fillMaxWidth().padding(6.dp).height(3.dp)
                                    .clip(RoundedCornerShape(2.dp)).background(PlayerColors.Track),
                            ) {
                                Box(Modifier.fillMaxWidth(done).height(3.dp).background(PlayerColors.Played))
                            }
                        }
                    }
                    Text(
                        chapterName(chapter),
                        modifier = Modifier.padding(top = 9.dp),
                        color = PlayerColors.Text,
                        fontSize = PlayerDimens.LineSize,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                    )
                    Text(PlayerFormat.time(chapter.startMs), color = PlayerColors.TextMuted, fontSize = PlayerDimens.HeadingSize)
                }
            }
        }
    }
}
