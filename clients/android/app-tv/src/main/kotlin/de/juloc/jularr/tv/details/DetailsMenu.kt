package de.juloc.jularr.tv.details

import androidx.activity.compose.BackHandler
import androidx.compose.foundation.background
import androidx.compose.foundation.focusGroup
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.remember
import androidx.compose.ui.ExperimentalComposeUiApi
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusProperties
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.geometry.Rect
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.unit.IntOffset
import androidx.tv.material3.MaterialTheme
import de.juloc.jularr.tv.TvPill
import de.juloc.jularr.tv.TvPillKind
import kotlin.math.roundToInt

internal class DetailsMenuLine(val text: String, val selected: Boolean, val onClick: () -> Unit)

/** A small menu under a button: [back] is the button's requester, which gets the remote again when the menu closes. */
internal class DetailsMenuRequest(val lines: List<DetailsMenuLine>, val bounds: Rect, val back: FocusRequester)

/** The line the viewer is on (else the first) has the remote; BACK or choosing a line closes the menu. */
@OptIn(ExperimentalComposeUiApi::class)
@Composable
internal fun DetailsMenu(request: DetailsMenuRequest, onClose: (giveBack: Boolean) -> Unit) {
    val first = remember { FocusRequester() }
    val start = request.lines.indexOfFirst { it.selected }.coerceAtLeast(0)
    BackHandler { onClose(true) }
    LaunchedEffect(Unit) { runCatching { first.requestFocus() } }
    val density = LocalDensity.current
    BoxWithConstraints(Modifier.fillMaxSize()) {
        val height = TvMenuLine * request.lines.size + DetailsDimens.MenuLineGap * (request.lines.size - 1) + DetailsDimens.MenuPadding * 2
        val (x, y) = with(density) {
            val limit = DetailsDimens.ScreenMargin
            val atX = request.bounds.left.toDp().coerceIn(limit, maxWidth - DetailsDimens.MenuWidth - limit)
            val below = request.bounds.bottom.toDp() + DetailsDimens.MenuGap
            val above = request.bounds.top.toDp() - DetailsDimens.MenuGap - height
            atX to if (below + height <= maxHeight - limit) below else above.coerceAtLeast(limit)
        }
        Column(
            Modifier
                .offset { IntOffset(x.roundToPx(), y.roundToPx()) }
                .width(DetailsDimens.MenuWidth)
                .clip(RoundedCornerShape(DetailsDimens.MenuCorner))
                .background(MaterialTheme.colorScheme.surfaceVariant)
                .padding(DetailsDimens.MenuPadding)
                .focusProperties { exit = { FocusRequester.Cancel } }
                .focusGroup(),
            verticalArrangement = Arrangement.spacedBy(DetailsDimens.MenuLineGap),
        ) {
            request.lines.forEachIndexed { index, line ->
                TvPill(
                    line.text,
                    { onClose(false); line.onClick() },
                    Modifier.width(DetailsDimens.MenuWidth - DetailsDimens.MenuPadding * 2).then(if (index == start) Modifier.focusRequester(first) else Modifier),
                    TvPillKind.MenuLine,
                    selected = line.selected,
                )
            }
        }
    }
}

private val TvMenuLine = de.juloc.jularr.tv.TvPillSize.MenuHeight
