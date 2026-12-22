package de.juloc.jularr.phone.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.unit.dp

/** The panel that comes up from the bottom for a menu or a choice. */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun BottomSheet(onDismiss: () -> Unit, content: @Composable ColumnScope.() -> Unit) {
    val colors = Phone.colors
    ModalBottomSheet(
        onDismissRequest = onDismiss,
        sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true),
        shape = RoundedCornerShape(topStart = 28.dp, topEnd = 28.dp),
        containerColor = colors.sheet,
        contentColor = colors.text,
        scrimColor = Color(0x99000000),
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
