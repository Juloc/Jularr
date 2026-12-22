package de.juloc.jularr.tv.search

import androidx.activity.compose.BackHandler
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.focusGroup
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Check
import androidx.compose.runtime.Composable
import androidx.compose.ui.ExperimentalComposeUiApi
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.remember
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusProperties
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.geometry.Rect
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.coerceAtMost
import androidx.compose.ui.unit.coerceIn
import androidx.compose.ui.unit.dp
import androidx.tv.material3.MaterialTheme
import de.juloc.jularr.tv.TvPill
import de.juloc.jularr.tv.TvPillKind
import kotlin.math.max

/** One line of a pill's menu. */
internal class SearchChoice(val key: String, val label: String, val current: Boolean, val flag: Int? = null, val onPick: () -> Unit)

/**
 * The menu of a pill, below it, in the look of the card menu: rounded box, pill lines, a check mark on the current choice. It scrolls
 * when long, the remote starts on the current line, BACK closes it.
 */
@OptIn(ExperimentalComposeUiApi::class)
@Composable
internal fun SearchPillMenu(anchor: Rect, choices: List<SearchChoice>, onClose: () -> Unit) {
    val scheme = MaterialTheme.colorScheme
    val density = LocalDensity.current
    val current = max(0, choices.indexOfFirst { it.current })
    val start = remember { FocusRequester() }
    val listState = rememberLazyListState(initialFirstVisibleItemIndex = max(0, current - LEAD_LINES))
    BackHandler(onBack = onClose)
    LaunchedEffect(Unit) {
        withFrameNanos { }
        runCatching { start.requestFocus() }
    }
    BoxWithConstraints(Modifier.fillMaxSize()) {
        val x = with(density) { anchor.left.toDp().coerceIn(SearchDimens.MenuMargin, maxWidth - SearchDimens.MenuWidth - SearchDimens.MenuMargin) }
        val y = with(density) { anchor.bottom.toDp() } + SearchDimens.MenuGap
        Box(
            Modifier
                .offset { IntOffset(x.roundToPx(), y.roundToPx()) }
                .width(SearchDimens.MenuWidth)
                .heightIn(max = SearchDimens.MenuMaxHeight.coerceAtMost(maxHeight - y - SearchDimens.MenuMargin))
                .clip(RoundedCornerShape(SearchDimens.MenuCorner))
                .background(scheme.surfaceVariant)
                .focusProperties { exit = { FocusRequester.Cancel } }
                .focusGroup(),
        ) {
            LazyColumn(
                state = listState,
                contentPadding = androidx.compose.foundation.layout.PaddingValues(SearchDimens.MenuPadding),
                verticalArrangement = Arrangement.spacedBy(SearchDimens.MenuLineGap),
            ) {
                itemsIndexed(choices, key = { _, choice -> choice.key }) { index, choice ->
                    MenuLine(choice, if (index == current) start else null)
                }
            }
        }
    }
}

@Composable
private fun MenuLine(choice: SearchChoice, requester: FocusRequester?) {
    TvPill(
        choice.label,
        onClick = choice.onPick,
        modifier = Modifier.fillMaxWidth().then(if (requester != null) Modifier.focusRequester(requester) else Modifier),
        kind = TvPillKind.MenuLine,
        selected = choice.current,
        trailingIcon = if (choice.current) Icons.Filled.Check else null,
        leading = if (choice.flag != null) ({ Flag(choice.flag) }) else null,
    )
}

@Composable
private fun Flag(resource: Int) {
    Image(painterResource(resource), contentDescription = null, modifier = Modifier.size(SearchDimens.Flag).clip(RoundedCornerShape(3.dp)))
}

private const val LEAD_LINES = 2
