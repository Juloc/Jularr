package de.juloc.jularr.phone.player

import androidx.compose.foundation.border
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackChapter
import de.juloc.jularr.core.app.player.Chapters
import de.juloc.jularr.core.app.player.TimeText

private val PreviewWidth = 178.dp

/** The picture above the knob while seeking, with the chapter and the time. */
@Composable
internal fun ScrubPreview(
    sheets: PreviewSheets?,
    chapters: List<TvV1PlaybackChapter>,
    durationMs: Long,
    scrubMs: Long,
    modifier: Modifier = Modifier,
    textColor: Color = Color.White,
) {
    val chapter = chapters.getOrNull(Chapters.at(chapters.map { it.startMs }, scrubMs))
    val text = listOfNotNull(chapter?.let { chapterName(it) }, TimeText.time(scrubMs)).joinToString(" · ")
    BoxWithConstraints(modifier.fillMaxWidth()) {
        val fraction = if (durationMs > 0) scrubMs.toFloat() / durationMs else 0f
        val left = (maxWidth * fraction - PreviewWidth / 2).coerceIn(0.dp, (maxWidth - PreviewWidth).coerceAtLeast(0.dp))
        Column(Modifier.offset(x = left).width(PreviewWidth), horizontalAlignment = Alignment.CenterHorizontally) {
            val shape = RoundedCornerShape(10.dp)
            PreviewPicture(sheets, scrubMs, Modifier.size(PreviewWidth, 100.dp).clip(shape).border(2.dp, Color.White, shape))
            Text(
                text, color = textColor, fontSize = 13.sp, fontWeight = FontWeight.Medium, maxLines = 1,
                overflow = TextOverflow.Ellipsis, modifier = Modifier.padding(top = 8.dp),
            )
        }
    }
}
