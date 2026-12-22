package de.juloc.jularr.tv

import androidx.compose.foundation.Image
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.geometry.Offset
import androidx.compose.material.icons.outlined.Search
import androidx.compose.material.icons.outlined.Close
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Subtitles
import androidx.compose.material.icons.filled.VolumeUp
import androidx.compose.material.icons.outlined.Download
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.tv.material3.Icon
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.Text
import java.util.Locale

private val MarkHeight = 19.dp
private val MarkInset = 5.dp
private val MarkPadding = 5.5.dp
private val MarkGap = 3.5.dp
private val MarkIcon = 12.dp
private val FlagWidth = 16.dp
private val FlagHeight = 12.dp
private val FlagCorner = 2.dp
private const val MARK_SHADE = 0.85f
private const val DIM = 0.35f
private const val RING_TRACK = 0.2f
private val SearchDisc = 42.dp
private val RingDisc = 65.dp
private val SearchIcon = 18.dp
private val RingStroke = 4.dp
private val RingText = 17.sp

/** The dark pill in the top left corner of a poster. */
@Composable
internal fun BoxScope.TvCardMarkView(mark: TvCardMark) {
    if (mark == TvCardMark.None) return
    if (mark == TvCardMark.Searching || mark is TvCardMark.Downloading) {
        ProgressMark(mark)
        return
    }
    TvCardMarkPill(mark, MaterialTheme.colorScheme.background.copy(alpha = MARK_SHADE), Modifier.align(Alignment.TopStart).padding(MarkInset))
}

/** A light darkening with a magnifier while searching, a ring with the percent while loading. */
@Composable
private fun BoxScope.ProgressMark(mark: TvCardMark) {
    val scheme = MaterialTheme.colorScheme
    Box(Modifier.matchParentSize().background(scheme.background.copy(alpha = DIM)))
    val percent = (mark as? TvCardMark.Downloading)?.percent
    val description = if (percent == null) tvString(R.string.tv_mark_searching) else tvString(R.string.tv_mark_downloading, percent)
    Box(
        Modifier.align(Alignment.Center).size(if (percent == null) SearchDisc else RingDisc)
            .clip(CircleShape).background(scheme.background.copy(alpha = MARK_SHADE))
            .semantics { contentDescription = description },
        contentAlignment = Alignment.Center,
    ) {
        if (percent == null) {
            Icon(Icons.Outlined.Search, contentDescription = null, tint = scheme.onSurface, modifier = Modifier.size(SearchIcon))
        } else {
            Canvas(Modifier.matchParentSize()) {
                val stroke = RingStroke.toPx()
                val arc = Size(size.width - stroke, size.height - stroke)
                val at = Offset(stroke / 2, stroke / 2)
                drawArc(scheme.onSurface.copy(alpha = RING_TRACK), 0f, 360f, false, at, arc, style = Stroke(stroke))
                drawArc(scheme.onSurface, -90f, 3.6f * percent, false, at, arc, style = Stroke(stroke))
            }
            Text("$percent %", style = tvCenteredStyle(RingText), color = scheme.onSurface)
        }
    }
}

/** The mark as a small pill on [fill]: icon and flag share one centre line. */
@Composable
internal fun TvCardMarkPill(mark: TvCardMark, fill: Color, modifier: Modifier = Modifier) {
    if (mark == TvCardMark.None) return
    val scheme = MaterialTheme.colorScheme
    val icon = when (mark) {
        TvCardMark.Download, TvCardMark.Requested, is TvCardMark.Downloading -> Icons.Outlined.Download
        TvCardMark.Searching -> Icons.Outlined.Search
        TvCardMark.Ready -> Icons.Filled.PlayArrow
        is TvCardMark.Missing -> Icons.Outlined.Close
        is TvCardMark.Audio -> Icons.Filled.VolumeUp
        else -> Icons.Filled.Subtitles
    }
    val language = when (mark) {
        is TvCardMark.Audio -> mark.language
        is TvCardMark.Subtitles -> mark.language
        else -> null
    }
    val text = when (mark) {
        is TvCardMark.Missing -> mark.language.uppercase()
        is TvCardMark.Downloading -> "${mark.percent} %"
        else -> null
    }
    val description = when (mark) {
        TvCardMark.Download -> tvString(R.string.tv_mark_download)
        is TvCardMark.Audio -> tvString(R.string.tv_mark_audio, languageName(mark.language))
        is TvCardMark.Subtitles -> tvString(R.string.tv_mark_subtitles, languageName(mark.language))
        TvCardMark.Requested -> tvString(R.string.tv_details_requested)
        TvCardMark.Searching -> tvString(R.string.tv_mark_searching)
        is TvCardMark.Downloading -> tvString(R.string.tv_mark_downloading, mark.percent)
        TvCardMark.Ready -> tvString(R.string.tv_mark_ready)
        is TvCardMark.Missing -> tvString(R.string.tv_details_not_in_language, languageName(mark.language))
        TvCardMark.None -> ""
    }
    Row(
        modifier.height(MarkHeight).clip(CircleShape).background(fill)
            .padding(horizontal = MarkPadding)
            .semantics { contentDescription = description },
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(MarkGap),
    ) {
        Icon(icon, contentDescription = null, tint = if (mark is TvCardMark.Missing) scheme.error else scheme.onSurface, modifier = Modifier.size(MarkIcon))
        if (language != null) TvFlag(language)
        if (text != null) Text(text, style = tvCenteredStyle(10.sp), color = scheme.onSurface)
    }
}

/** A flag of 16 by 12 dp with soft corners; a language without one shows its two letters. */
@Composable
internal fun TvFlag(language: String) {
    val flag = TvFlags.of(language)
    if (flag != null) {
        Image(
            painterResource(flag), contentDescription = null,
            modifier = Modifier.size(FlagWidth, FlagHeight).clip(RoundedCornerShape(FlagCorner)),
        )
    } else {
        Text(language.uppercase(), style = tvCenteredStyle(10.sp), color = MaterialTheme.colorScheme.onSurface)
    }
}

private fun languageName(code: String): String = Locale(code).getDisplayLanguage(Locale.getDefault()).ifBlank { code }
