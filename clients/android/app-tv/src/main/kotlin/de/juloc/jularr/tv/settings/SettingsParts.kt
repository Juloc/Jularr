package de.juloc.jularr.tv.settings

import androidx.activity.compose.BackHandler
import androidx.compose.foundation.background
import androidx.compose.foundation.focusGroup
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Alignment
import androidx.compose.ui.ExperimentalComposeUiApi
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusProperties
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.Text
import de.juloc.jularr.tv.R
import de.juloc.jularr.tv.TvPill
import de.juloc.jularr.tv.TvPillKind
import de.juloc.jularr.tv.reportFocus
import de.juloc.jularr.tv.tvString

private const val SOFT_FILL = 0.12f

/**
 * One line of a settings list: label (with an optional second line), a value or a switch at the end. Focused it is a light capsule;
 * [marked] keeps the soft fill of the open section while the remote is in its content.
 */
@Composable
internal fun SettingsRow(
    label: String,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    value: String? = null,
    detail: String? = null,
    checked: Boolean? = null,
    marked: Boolean = false,
    onFocused: () -> Unit = {},
) {
    val scheme = MaterialTheme.colorScheme
    var focused by remember { mutableStateOf(false) }
    val content = if (focused) scheme.inverseOnSurface else scheme.onSurface
    val muted = if (focused) scheme.inverseOnSurface.copy(alpha = 0.75f) else scheme.onSurfaceVariant
    Row(
        modifier = modifier
            .fillMaxWidth()
            .reportFocus {
                focused = it
                if (it) onFocused()
            }
            .height(SettingsDimens.RowHeight)
            .clip(CircleShape)
            .background(if (focused) scheme.inverseSurface else scheme.onSurface.copy(alpha = if (marked) SOFT_FILL else 0f))
            .selectable(selected = marked, interactionSource = null, indication = null, onClick = onClick)
            .padding(horizontal = SettingsDimens.RowPadding),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(SettingsDimens.RowPadding),
    ) {
        Column(Modifier.weight(1f)) {
            Text(label, color = content, fontSize = SettingsDimens.RowText, maxLines = 1, overflow = TextOverflow.Ellipsis)
            if (detail != null) Text(detail, color = muted, fontSize = SettingsDimens.SubText, maxLines = 1, overflow = TextOverflow.Ellipsis)
        }
        if (value != null) Text(value, color = muted, fontSize = SettingsDimens.ValueText, maxLines = 1)
        if (checked != null) SettingsSwitch(checked, focused)
    }
}

@Composable
private fun SettingsSwitch(on: Boolean, onFocusedRow: Boolean) {
    val scheme = MaterialTheme.colorScheme
    val track = when {
        onFocusedRow -> scheme.inverseOnSurface.copy(alpha = if (on) 1f else 0.35f)
        !on -> scheme.onSurfaceVariant.copy(alpha = 0.35f)
        else -> scheme.onSurface
    }
    val knob = when {
        onFocusedRow -> if (on) scheme.inverseSurface else scheme.inverseOnSurface
        on -> scheme.background
        else -> scheme.onSurface.copy(alpha = 0.8f)
    }
    Box(
        Modifier.width(38.dp).height(21.dp).clip(CircleShape).background(track).padding(2.5.dp),
        contentAlignment = if (on) Alignment.CenterEnd else Alignment.CenterStart,
    ) {
        Box(Modifier.size(16.dp).clip(CircleShape).background(knob))
    }
}

/** A title with its one explaining line. */
@Composable
internal fun SettingsHeading(title: String, description: String? = null, modifier: Modifier = Modifier) {
    val scheme = MaterialTheme.colorScheme
    Column(modifier.padding(horizontal = SettingsDimens.TitleInset)) {
        Text(title, color = scheme.onSurface, fontSize = SettingsDimens.Heading, fontWeight = FontWeight.Medium)
        if (description != null) Text(description, color = scheme.onSurfaceVariant, fontSize = SettingsDimens.Body)
    }
}

/** A grey card around one piece of information and its buttons. */
@Composable
internal fun SettingsCard(title: String, description: String?, content: @Composable () -> Unit) {
    val scheme = MaterialTheme.colorScheme
    Column(
        Modifier.fillMaxWidth().clip(RoundedCornerShape(SettingsDimens.CardCorner))
            .background(scheme.onSurface.copy(alpha = 0.06f)).padding(SettingsDimens.CardPadding),
        verticalArrangement = Arrangement.spacedBy(9.dp),
    ) {
        Column {
            Text(title, color = scheme.onSurface, fontSize = SettingsDimens.Heading, fontWeight = FontWeight.Medium)
            if (description != null) Text(description, color = scheme.onSurfaceVariant, fontSize = SettingsDimens.Body)
        }
        content()
    }
}

/** The one question before something that cannot be taken back. The remote starts on Cancel and stays in the box. */
@OptIn(ExperimentalComposeUiApi::class)
@Composable
internal fun ConfirmBox(title: String, confirmLabel: String, onConfirm: () -> Unit, onCancel: () -> Unit) {
    val scheme = MaterialTheme.colorScheme
    val start = remember { FocusRequester() }
    BackHandler(onBack = onCancel)
    LaunchedEffect(Unit) {
        withFrameNanos { }
        runCatching { start.requestFocus() }
    }
    Box(Modifier.fillMaxSize().background(scheme.scrim), contentAlignment = Alignment.Center) {
        Column(
            Modifier.width(360.dp).clip(RoundedCornerShape(SettingsDimens.CardCorner)).background(scheme.surfaceVariant)
                .focusProperties { exit = { FocusRequester.Cancel } }.focusGroup().padding(SettingsDimens.CardPadding),
            verticalArrangement = Arrangement.spacedBy(14.dp),
        ) {
            Text(title, color = scheme.onSurface, fontSize = SettingsDimens.Heading)
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                TvPill(tvString(R.string.tv_action_cancel), onCancel, Modifier.focusRequester(start), TvPillKind.Button)
                TvPill(confirmLabel, onConfirm, kind = TvPillKind.Button)
            }
        }
    }
}
