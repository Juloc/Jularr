package de.juloc.jularr.phone.grid

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Text
import androidx.compose.material3.minimumInteractiveComponentSize
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.phone.ui.BottomSheet
import de.juloc.jularr.phone.ui.Phone

/** A bottom sheet with one choice out of several; choosing closes it. */
@OptIn(ExperimentalLayoutApi::class)
@Composable
internal fun ChoiceSheet(
    title: String,
    options: List<String>,
    selected: Int,
    onSelect: (Int) -> Unit,
    onDismiss: () -> Unit,
) {
    BottomSheet(onDismiss) {
        Text(title, Modifier.padding(start = 10.dp, bottom = 12.dp), fontSize = 17.sp, fontWeight = FontWeight.Medium)
        FlowRow(
            Modifier.heightIn(max = 420.dp).verticalScroll(rememberScrollState()).padding(horizontal = 6.dp),
            horizontalArrangement = Arrangement.spacedBy(8.dp),
            verticalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            options.forEachIndexed { index, option ->
                val chosen = index == selected
                Row(
                    Modifier.minimumInteractiveComponentSize().height(36.dp).clip(CircleShape)
                        .background(if (chosen) Phone.colors.accent else Phone.colors.soft)
                        .selectable(chosen, role = Role.RadioButton) {
                            onDismiss()
                            onSelect(index)
                        }
                        .padding(horizontal = 15.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Text(
                        option, fontSize = 14.5.sp, fontWeight = FontWeight.Medium, maxLines = 1,
                        color = if (chosen) Phone.colors.onAccent else Phone.colors.text,
                    )
                }
            }
        }
    }
}
