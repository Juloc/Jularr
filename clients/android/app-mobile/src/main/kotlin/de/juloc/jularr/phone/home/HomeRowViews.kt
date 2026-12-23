package de.juloc.jularr.phone.home

import android.graphics.Paint
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.drawscope.drawIntoCanvas
import androidx.compose.ui.graphics.nativeCanvas
import androidx.compose.ui.graphics.toArgb
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.R
import de.juloc.jularr.core.app.home.HomeCard
import de.juloc.jularr.core.app.home.HomeRow
import de.juloc.jularr.core.app.home.HomeRowStyle
import de.juloc.jularr.core.app.home.HomeTitle
import de.juloc.jularr.core.app.media.TagPlace
import de.juloc.jularr.phone.ui.CardDimens
import de.juloc.jularr.phone.ui.CoverLook
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.PosterCard
import de.juloc.jularr.phone.ui.WideCard
import de.juloc.jularr.phone.ui.phoneString
import de.juloc.jularr.phone.ui.resumeText

@Composable
internal fun HomeRowView(row: HomeRow, callbacks: HomeCallbacks) {
    Column {
        Text(
            rowTitle(row.title), fontSize = 18.sp, lineHeight = 21.sp, fontWeight = FontWeight.Medium,
            modifier = Modifier.padding(start = 16.dp, end = 16.dp, top = 22.dp, bottom = 11.dp),
        )
        val ranked = row.style == HomeRowStyle.TOP_TEN
        LazyRow(
            contentPadding = PaddingValues(start = if (ranked) 2.dp else 16.dp, end = 16.dp),
            horizontalArrangement = Arrangement.spacedBy(if (ranked) 0.dp else 10.dp),
        ) {
            itemsIndexed(row.cards, key = { _, card -> card.key }, contentType = { _, _ -> row.style }) { index, card ->
                if (row.paged && index == row.cards.lastIndex) LaunchedEffect(row.cards.size) { callbacks.onMore() }
                when (row.style) {
                    HomeRowStyle.WIDE -> ContinueCard(card, row.key, callbacks)
                    HomeRowStyle.POSTER -> PosterOf(card, row.key, callbacks)
                    HomeRowStyle.TOP_TEN -> Box(Modifier.width(180.dp)) {
                        Rank(index + 1)
                        PosterOf(card, row.key, callbacks, Modifier.padding(start = 52.dp))
                    }
                }
            }
        }
    }
}

@Composable
private fun PosterOf(card: HomeCard, rowKey: String, callbacks: HomeCallbacks, modifier: Modifier = Modifier) {
    val playable = card.inLibrary
    // The rows of the own library only say what is missing; the requested row has its own marks.
    val tag = when (rowKey) {
        "requested" -> TagPlace.NONE
        "recent", "series", "movies" -> TagPlace.COUNT_ONLY
        else -> TagPlace.BOTH
    }
    PosterCard(
        card.title, card.imageUrl, card.mark,
        onPlay = { if (playable) callbacks.onPlay(card) else callbacks.onDetails(card) },
        onDetails = { callbacks.onDetails(card) },
        onMenu = { callbacks.onMenu(card, rowKey, null) },
        modifier = modifier, playsOnTap = playable, look = CoverLook(card.workId, tag, units = card.units),
    )
}

@Composable
private fun ContinueCard(card: HomeCard, rowKey: String, callbacks: HomeCallbacks) {
    val line = card.resume?.let { resumeText(it.season, it.episode, it.minutesLeft) }
    WideCard(
        card.title, line, card.backdropUrl ?: card.imageUrl, card.progress,
        onPlay = { callbacks.onPlay(card) },
        onDetails = { callbacks.onDetails(card) },
        onMenu = { callbacks.onMenu(card, rowKey, line) },
        look = CoverLook(card.workId, TagPlace.NONE),
    )
}

/** The large outlined number behind a ranked poster; its foot stands on the cover's foot. */
@Composable
private fun Rank(number: Int) {
    val color = Phone.colors.text.copy(alpha = 0.45f).toArgb()
    val paint = remember { Paint(Paint.ANTI_ALIAS_FLAG) }
    Canvas(Modifier.width(120.dp).height(CardDimens.Poster.height)) {
        paint.style = Paint.Style.STROKE
        paint.strokeWidth = 2.dp.toPx()
        paint.color = color
        paint.textSize = 138.dp.toPx()
        paint.isFakeBoldText = true
        paint.letterSpacing = -0.06f
        drawIntoCanvas { it.nativeCanvas.drawText(number.toString(), 4.dp.toPx(), size.height - 1.dp.toPx(), paint) }
    }
}

@Composable
private fun rowTitle(title: HomeTitle): String = when (title) {
    is HomeTitle.Server -> title.text
    is HomeTitle.Known -> phoneString(
        when (title.kind) {
            HomeTitle.Known.Kind.CONTINUE -> R.string.mobile_row_continue
            HomeTitle.Known.Kind.REQUESTED -> R.string.mobile_row_requested
            HomeTitle.Known.Kind.SERIES -> R.string.mobile_filter_series
            HomeTitle.Known.Kind.MOVIES -> R.string.mobile_filter_movies
            HomeTitle.Known.Kind.RECENT -> R.string.mobile_row_recent
            HomeTitle.Known.Kind.TOP_TEN -> R.string.mobile_row_top_ten
            HomeTitle.Known.Kind.FOR_YOU -> R.string.mobile_row_for_you
        },
    )
}
