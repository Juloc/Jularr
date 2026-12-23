package de.juloc.jularr.tv.player

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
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
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.tv.material3.Text
import de.juloc.jularr.tv.TvLoadingCircle
import de.juloc.jularr.tv.TvPill
import de.juloc.jularr.tv.TvPillKind
import de.juloc.jularr.tv.tvString

@Composable
internal fun PlayerText.resolve(): String = when (this) {
    is PlayerText.Plain -> value
    is PlayerText.Res -> {
        val values = args.map { if (it is PlayerText) it.resolve() else it.toString() }
        tvString(id, *values.toTypedArray())
    }
}

internal fun panelWidth(panel: PanelId): Dp =
    if (panel == PanelId.SYNC || panel == PanelId.TWO_POINT || panel.isAboutSubtitles) PlayerDimens.PanelWideWidth
    else PlayerDimens.PanelWidth

/** The panel at the right: one title and one list; a sub-list takes its place. */
@Composable
internal fun PlayerPanel(panel: PanelId, rows: List<PanelRow>, focused: Int) {
    val width = panelWidth(panel)
    val list = rememberLazyListState()
    // Keeps the focused row on screen in a long list of tracks.
    val pills = rows.takeWhile { it.isPill }
    LaunchedEffect(panel, focused) { list.scrollToItem((focused - pills.size - 6).coerceAtLeast(0)) }
    val dim = if (panel.isAboutSubtitles) PlayerColors.DimLight else PlayerColors.Dim
    Box(Modifier.fillMaxSize().background(dim), contentAlignment = Alignment.CenterEnd) {
        Column(
            Modifier.width(width).fillMaxHeight().background(PlayerColors.Panel)
                .padding(horizontal = PlayerDimens.PanelPadding, vertical = 28.dp),
        ) {
            Text(
                PlayerPanels.title(panel).resolve(),
                modifier = Modifier.padding(start = 11.dp, bottom = 11.dp),
                color = PlayerColors.Text,
                fontSize = PlayerDimens.PanelTitleSize,
                fontWeight = FontWeight.Medium,
            )
            if (pills.isNotEmpty()) PanelPills(pills, focused)
            LazyColumn(state = list, verticalArrangement = Arrangement.spacedBy(PlayerDimens.RowGap)) {
                // Every row of a panel does something else, so its action names it.
                itemsIndexed(rows.drop(pills.size), key = { _, row -> row.action.toString() }) { index, row ->
                    Column {
                        row.heading?.let {
                            Text(
                                it.resolve(),
                                modifier = Modifier.padding(start = PlayerDimens.RowPadding, top = 9.dp, bottom = 4.dp),
                                color = PlayerColors.TextQuiet,
                                fontSize = PlayerDimens.HeadingSize,
                            )
                        }
                        PanelLine(row, index + pills.size == focused)
                    }
                }
            }
        }
    }
}

/**
 * The choice above the list, in the app's pills. The chosen one is light while the remote is in the list; while it is on the
 * pills only the remote's pill is filled strongly, so that the two are never mistaken for each other.
 */
@Composable
private fun PanelPills(pills: List<PanelRow>, focused: Int) {
    val isOnPills = focused in pills.indices
    Row(
        Modifier.fillMaxWidth().padding(start = 4.dp, bottom = 9.dp),
        horizontalArrangement = Arrangement.spacedBy(6.dp),
    ) {
        pills.forEachIndexed { index, pill ->
            TvPill(
                pill.label.resolve(),
                onClick = {},
                // Each may take half, so a long language name ends in dots.
                modifier = Modifier.weight(1f, fill = false),
                kind = if (isOnPills) TvPillKind.Filter else TvPillKind.Button,
                selected = pill.checked,
                isRemoteOn = index == focused,
                isMarked = pill.checked && !isOnPills,
            )
        }
    }
}

@Composable
private fun PanelLine(row: PanelRow, focused: Boolean) {
    val content = if (focused) PlayerColors.OnFocus else PlayerColors.Text
    val soft = if (focused) PlayerColors.OnFocusSoft else PlayerColors.TextMuted
    Row(
        Modifier.fillMaxWidth().height(PlayerDimens.RowHeight)
            .clip(RoundedCornerShape(PlayerDimens.RowHeight / 2))
            .background(if (focused) PlayerColors.Focus else PlayerColors.Panel)
            .padding(horizontal = PlayerDimens.RowPadding),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        Text(
            row.label.resolve(),
            modifier = Modifier.weight(1f),
            color = content,
            fontSize = PlayerDimens.RowTextSize,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis,
        )
        if (row.stepper && focused) Text("\u2212", color = content, fontSize = PlayerDimens.RowTextSize)
        row.value?.let {
            Text(it.resolve(), color = if (row.stepper) content else soft, fontSize = PlayerDimens.RowValueSize, maxLines = 1, overflow = TextOverflow.Ellipsis)
        }
        if (row.stepper && focused) Text("+", color = content, fontSize = PlayerDimens.RowTextSize)
        if (row.isBusy) TvLoadingCircle(content, Modifier.size(16.dp))
        if (row.checked && !row.stepper && !row.isBusy) Text("\u2713", color = content, fontSize = PlayerDimens.RowTextSize)
    }
}
