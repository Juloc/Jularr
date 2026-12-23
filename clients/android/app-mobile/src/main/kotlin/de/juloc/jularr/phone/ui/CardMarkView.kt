package de.juloc.jularr.phone.ui

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.R
import de.juloc.jularr.core.app.media.CardMark
import de.juloc.jularr.core.app.texts.Texts
import java.util.Locale

/** A request's pill in the top left corner of a poster; searching and loading dim the poster and show in its middle. */
@Composable
internal fun BoxScope.CardMarkView(mark: CardMark) {
    when (mark) {
        CardMark.None -> Unit
        CardMark.Searching, is CardMark.Downloading -> ProgressMark(mark)
        else -> CardMarkPill(mark, Modifier.align(Alignment.TopStart).padding(6.dp))
    }
}

@Composable
private fun BoxScope.ProgressMark(mark: CardMark) {
    val percent = (mark as? CardMark.Downloading)?.percent
    val description = markDescription(mark)
    Box(Modifier.matchParentSize().background(Color(0x8C0F1013)))
    Box(
        Modifier.align(Alignment.Center).size(58.dp).clip(CircleShape).background(Color(0x40FFFFFF))
            .clearAndSetSemantics { contentDescription = description },
        contentAlignment = Alignment.Center,
    ) {
        Canvas(Modifier.matchParentSize()) {
            if (percent != null) drawArc(Color(0xFFF1F1F4), -90f, 3.6f * percent, true, Offset.Zero, Size(size.width, size.height))
            drawCircle(Color(0xFF0F1013), radius = size.width / 2 - 4.dp.toPx(), style = androidx.compose.ui.graphics.drawscope.Fill)
        }
        if (percent == null) {
            Icon(PhoneIcons.Search, contentDescription = null, tint = Color.White, modifier = Modifier.size(20.dp))
        } else {
            Text("$percent %", color = Color.White, fontSize = 13.5.sp)
        }
    }
}

/** Icon and, where a language matters, its flag. */
@Composable
internal fun CardMarkPill(mark: CardMark, modifier: Modifier = Modifier, onPicture: Boolean = true) {
    if (mark == CardMark.None) return
    val colors = Phone.colors
    val content = if (onPicture) colors.onMark else colors.text
    val description = markDescription(mark)
    val icon = when (mark) {
        is CardMark.Audio -> PhoneIcons.Audio
        is CardMark.Subtitles -> PhoneIcons.Subtitles
        CardMark.Searching -> PhoneIcons.Search
        CardMark.Ready -> PhoneIcons.Play
        is CardMark.Missing -> PhoneIcons.Close
        else -> PhoneIcons.Download
    }
    val language = when (mark) {
        is CardMark.Audio -> mark.language
        is CardMark.Subtitles -> mark.language
        is CardMark.Missing -> mark.language
        else -> null
    }
    Row(
        modifier.height(24.dp).clip(CircleShape).background(if (onPicture) colors.mark else Color.Transparent)
            .padding(horizontal = 7.dp)
            .clearAndSetSemantics { contentDescription = description },
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(5.dp),
    ) {
        Icon(icon, contentDescription = null, tint = if (mark is CardMark.Missing) colors.error else content, modifier = Modifier.size(15.dp))
        if (language != null) Flag(language, color = content)
    }
}

@Composable
internal fun markDescription(mark: CardMark): String {
    val texts by Texts.current.collectAsState()
    fun name(code: String) = Locale.forLanguageTag(code).getDisplayLanguage(texts.locale).ifBlank { code }
    return when (mark) {
        CardMark.None -> ""
        CardMark.Download -> phoneString(R.string.mobile_mark_download)
        is CardMark.Audio -> phoneString(R.string.mobile_mark_audio, name(mark.language))
        is CardMark.Subtitles -> phoneString(R.string.mobile_mark_subtitles, name(mark.language))
        CardMark.Requested -> phoneString(R.string.mobile_mark_requested)
        CardMark.Searching -> phoneString(R.string.mobile_mark_searching)
        is CardMark.Downloading -> phoneString(R.string.mobile_mark_downloading, mark.percent)
        CardMark.Ready -> phoneString(R.string.mobile_mark_ready)
        is CardMark.Missing -> phoneString(R.string.mobile_mark_missing, name(mark.language))
    }
}
