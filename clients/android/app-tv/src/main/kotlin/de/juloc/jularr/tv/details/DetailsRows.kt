package de.juloc.jularr.tv.details

import de.juloc.jularr.tv.tryFocus
import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.gestures.LocalBringIntoViewSpec
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyListState
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.Immutable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.remember
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRestorer
import androidx.compose.ui.unit.Dp
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.Text
import de.juloc.jularr.tv.TvCardMark
import de.juloc.jularr.tv.TvPosterCard
import de.juloc.jularr.tv.home.HomeDimens
import de.juloc.jularr.tv.home.rememberPinToStart

@Immutable
internal data class PosterEntry(val key: String, val title: String, val imageUrl: String?, val caption: String, val mark: TvCardMark = TvCardMark.None)

internal fun List<DetailsPerson>.personEntries(): List<PosterEntry> =
    map { PosterEntry("person:${it.personId}", it.name, it.imageUrl, listOfNotNull(it.name, it.line).joinToString(" · ")) }

internal fun List<DetailsRelated>.relatedEntries(): List<PosterEntry> = map {
    PosterEntry(
        "related:${it.workId}", it.title, it.imageUrl, listOfNotNull(it.title, it.year?.toString()).joinToString(" · "),
        if (it.available) TvCardMark.None else TvCardMark.Download,
    )
}

/**
 * A titled row of poster cards on the page's one edge. A card that had the remote when the page was left gets it back
 * ([restoreKey]); the row hands the remote back to the card it last had when it is entered again.
 */
@OptIn(ExperimentalFoundationApi::class)
@Composable
internal fun DetailsPosterRow(
    title: String,
    entries: List<PosterEntry>,
    restoreKey: String?,
    firstCard: FocusRequester?,
    serverOrigin: String,
    requestHeaders: Map<String, String>,
    onRestored: () -> Unit,
    onFocused: (String) -> Unit,
    onOpen: (String) -> Unit,
    /** The page's content edge, on which the title and the first card stand. */
    start: Dp = DetailsDimens.Start,
) {
    val state = rememberLazyListState()
    val first = remember(firstCard) { firstCard ?: FocusRequester() }
    val restoreIndex = entries.indexOfFirst { it.key == restoreKey }
    val restoreRequester = remember(restoreIndex) { if (restoreIndex > 0) FocusRequester() else first }
    RestoreOnce(restoreIndex, state, restoreRequester, onRestored)
    RowTitle(title, start)
    CompositionLocalProvider(LocalBringIntoViewSpec provides rememberPinToStart(start)) {
        LazyRow(
            state = state,
            // Entering the row goes to the card being brought back, if any; a fallback to the first card would win over it.
            modifier = Modifier.focusRestorer(restoreRequester),
            horizontalArrangement = Arrangement.spacedBy(HomeDimens.CardGap),
            contentPadding = PaddingValues(start = start, end = DetailsDimens.End, top = HomeDimens.RowTitleGap),
        ) {
            itemsIndexed(entries, key = { _, entry -> entry.key }, contentType = { _, _ -> "poster" }) { index, entry ->
                TvPosterCard(
                    title = entry.title,
                    imageUrl = entry.imageUrl,
                    serverOrigin = serverOrigin,
                    requestHeaders = requestHeaders,
                    onClick = { onOpen(entry.key) },
                    focusRequester = when (index) {
                        0 -> first
                        restoreIndex -> restoreRequester
                        else -> null
                    },
                    onFocused = { onFocused(entry.key) },
                    width = HomeDimens.PosterWidth,
                    caption = entry.caption,
                    mark = entry.mark,
                )
            }
        }
    }
}

@Composable
internal fun RowTitle(text: String, start: Dp = DetailsDimens.Start) {
    Text(
        text,
        style = MaterialTheme.typography.titleMedium,
        fontSize = HomeDimens.RowTitleSize,
        color = MaterialTheme.colorScheme.onSurface,
        modifier = Modifier.padding(start = start),
    )
}

/** Scrolls the row to the card that had the remote and gives it the remote once; nothing happens when there is none. */
@Composable
internal fun RestoreOnce(index: Int, state: LazyListState, requester: FocusRequester, onRestored: () -> Unit) {
    LaunchedEffect(index) {
        if (index < 0) return@LaunchedEffect
        state.scrollToItem(index)
        // The card is laid out a frame or two after the scroll; until then it cannot take the remote.
        repeat(RESTORE_FRAMES) {
            withFrameNanos { }
            if (requester.tryFocus()) {
                onRestored()
                return@LaunchedEffect
            }
        }
        onRestored()
    }
}

private const val RESTORE_FRAMES = 10
