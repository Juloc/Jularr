package de.juloc.jularr.tv

import androidx.compose.foundation.Image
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

/** The dark pill in the top left corner of a poster. */
@Composable
internal fun BoxScope.TvCardMarkView(mark: TvCardMark) {
    if (mark == TvCardMark.None) return
    TvCardMarkPill(mark, MaterialTheme.colorScheme.background.copy(alpha = MARK_SHADE), Modifier.align(Alignment.TopStart).padding(MarkInset))
}

/** The mark as a small pill on [fill]: icon and flag share one centre line. */
@Composable
internal fun TvCardMarkPill(mark: TvCardMark, fill: Color, modifier: Modifier = Modifier) {
    if (mark == TvCardMark.None) return
    val scheme = MaterialTheme.colorScheme
    val icon = when (mark) {
        TvCardMark.Download -> Icons.Outlined.Download
        is TvCardMark.Audio -> Icons.Filled.VolumeUp
        else -> Icons.Filled.Subtitles
    }
    val language = when (mark) {
        is TvCardMark.Audio -> mark.language
        is TvCardMark.Subtitles -> mark.language
        else -> null
    }
    val description = when (mark) {
        TvCardMark.Download -> tvString(R.string.tv_mark_download)
        is TvCardMark.Audio -> tvString(R.string.tv_mark_audio, languageName(mark.language))
        is TvCardMark.Subtitles -> tvString(R.string.tv_mark_subtitles, languageName(mark.language))
        TvCardMark.None -> ""
    }
    Row(
        modifier.height(MarkHeight).clip(CircleShape).background(fill)
            .padding(horizontal = MarkPadding)
            .semantics { contentDescription = description },
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(MarkGap),
    ) {
        Icon(icon, contentDescription = null, tint = scheme.onSurface, modifier = Modifier.size(MarkIcon))
        if (language != null) TvFlag(language)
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
