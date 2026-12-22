package de.juloc.jularr.phone.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.LocalContentColor
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.ModalBottomSheetProperties
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.unit.dp
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties

/** The panel that comes up from the bottom for a menu or a choice. */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun BottomSheet(onDismiss: () -> Unit, content: @Composable ColumnScope.() -> Unit) {
    val colors = Phone.colors
    if (PhoneSettings.lessMotion) return StillSheet(onDismiss, content)
    ModalBottomSheet(
        onDismissRequest = onDismiss,
        sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true),
        shape = RoundedCornerShape(topStart = 28.dp, topEnd = 28.dp),
        containerColor = colors.sheet,
        contentColor = colors.text,
        scrimColor = Color(0x99000000),
        // The sheet has its own window: the dimmed page is dark at the top, the sheet itself reaches the bottom.
        properties = ModalBottomSheetProperties(isAppearanceLightStatusBars = false, isAppearanceLightNavigationBars = colors.light),
        dragHandle = {
            Box(
                Modifier.padding(top = 12.dp, bottom = 16.dp).size(36.dp, 4.dp).clip(CircleShape)
                    .background(colors.muted.copy(alpha = 0.5f)),
            )
        },
    ) {
        Column(Modifier.padding(start = 12.dp, end = 12.dp, bottom = 16.dp), content = content)
    }
}

/** The same panel without the slide: a dialog at the bottom, which the system only fades. */
@Composable
private fun StillSheet(onDismiss: () -> Unit, content: @Composable ColumnScope.() -> Unit) {
    val colors = Phone.colors
    Dialog(onDismiss, DialogProperties(usePlatformDefaultWidth = false)) {
        Box(Modifier.fillMaxSize(), contentAlignment = Alignment.BottomCenter) {
            // The dialog fills the screen, so a tap beside the panel has to close it here.
            Box(Modifier.fillMaxSize().pointerInput(onDismiss) { detectTapGestures { onDismiss() } })
            Column(
                Modifier.widthIn(max = 640.dp).fillMaxWidth()
                    .clip(RoundedCornerShape(topStart = 28.dp, topEnd = 28.dp)).background(colors.sheet)
                    .pointerInput(Unit) { detectTapGestures { } }
                    .padding(start = 12.dp, end = 12.dp, top = 20.dp, bottom = 16.dp),
            ) {
                CompositionLocalProvider(LocalContentColor provides colors.text) { content() }
            }
        }
    }
}
