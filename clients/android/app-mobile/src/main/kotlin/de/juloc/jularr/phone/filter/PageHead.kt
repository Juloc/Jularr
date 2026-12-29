package de.juloc.jularr.phone.filter

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.defaultMinSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.layout.layout
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.em
import androidx.compose.ui.unit.sp
import de.juloc.jularr.R
import de.juloc.jularr.core.app.media.ContentFilter
import de.juloc.jularr.phone.ui.BottomSheet
import de.juloc.jularr.phone.ui.FilterBadge
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.phoneString

@Composable
private fun kindLabel(type: ContentFilter): String = phoneString(
    when (type) {
        ContentFilter.ALL -> R.string.mobile_kind_all
        ContentFilter.MOVIES -> R.string.mobile_filter_movies
        ContentFilter.SERIES -> R.string.mobile_filter_series
        ContentFilter.ANIME -> R.string.mobile_filter_anime
    },
)

private fun kindIcon(type: ContentFilter): ImageVector = when (type) {
    ContentFilter.ALL -> PhoneIcons.All
    ContentFilter.MOVIES -> PhoneIcons.Film
    ContentFilter.SERIES -> PhoneIcons.Series
    ContentFilter.ANIME -> PhoneIcons.Star
}

/** The page's name with the medium it shows under it; a tap on the medium chooses another. */
@Composable
internal fun PageHead(title: String, type: ContentFilter, onKind: () -> Unit, trailing: (@Composable () -> Unit)? = null) {
    Row(
        Modifier.fillMaxWidth().padding(start = 16.dp, end = 16.dp, top = 16.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Column(Modifier.weight(1f)) {
            Text(
                title, fontSize = 26.sp, lineHeight = 32.sp, fontWeight = FontWeight.SemiBold, letterSpacing = (-0.01).em,
                modifier = Modifier.semantics { heading() },
            )
            val label = kindLabel(type)
            val spoken = phoneString(R.string.mobile_kind_label, label)
            Row(
                // The 48 dp target reaches into the space around it, so the head stays as low as the draft.
                Modifier.layout { measurable, constraints ->
                    val placeable = measurable.measure(constraints.copy(minHeight = 0))
                    val height = (placeable.height - 18.dp.roundToPx()).coerceAtLeast(0)
                    layout(placeable.width, height) { placeable.place(-8.dp.roundToPx(), -9.dp.roundToPx()) }
                }
                    .defaultMinSize(minWidth = 48.dp, minHeight = 48.dp)
                    .clip(RoundedCornerShape(14.dp))
                    .clickable(role = Role.Button, onClick = onKind)
                    .semantics { contentDescription = spoken }
                    .padding(horizontal = 8.dp),
                horizontalArrangement = Arrangement.spacedBy(6.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Icon(kindIcon(type), contentDescription = null, tint = Phone.colors.muted, modifier = Modifier.size(18.dp))
                Text(
                    label, color = Phone.colors.muted, fontSize = 15.sp, fontWeight = FontWeight.Medium,
                    modifier = Modifier.clearAndSetSemantics {},
                )
                Icon(PhoneIcons.Down, contentDescription = null, tint = Phone.colors.muted, modifier = Modifier.size(15.dp))
            }
        }
        trailing?.invoke()
    }
}

/**
 * The round button of the filters; with filters on it is filled and carries their number. The number stands beside the
 * round target, not inside it, so the circle does not cut it.
 */
@Composable
internal fun FilterButton(count: Int, onClick: () -> Unit, modifier: Modifier = Modifier) {
    val colors = Phone.colors
    val spoken = if (count == 0) phoneString(R.string.mobile_filter) else phoneString(R.string.mobile_filter_count, count)
    Box(modifier) {
        Box(
            Modifier.size(48.dp).clip(CircleShape).clickable(role = Role.Button, onClick = onClick)
                .semantics { contentDescription = spoken },
            contentAlignment = Alignment.Center,
        ) {
            Box(Modifier.size(44.dp).background(if (count > 0) colors.text else Color.Transparent, CircleShape), Alignment.Center) {
                Icon(
                    PhoneIcons.Filter, contentDescription = null, tint = if (count > 0) colors.onText else colors.text,
                    modifier = Modifier.size(20.dp),
                )
            }
        }
        if (count > 0) {
            Text(
                count.toString(), color = Color.White, fontSize = 12.sp, lineHeight = 19.sp, fontWeight = FontWeight.SemiBold,
                textAlign = TextAlign.Center,
                modifier = Modifier.align(Alignment.TopEnd).defaultMinSize(minWidth = 19.dp).heightIn(min = 19.dp)
                    .background(FilterBadge, CircleShape).padding(horizontal = 5.dp).clearAndSetSemantics {},
            )
        }
    }
}

/** The four media as tiles; choosing one closes the sheet. */
@Composable
internal fun KindSheet(title: String, selected: ContentFilter, onSelect: (ContentFilter) -> Unit, onDismiss: () -> Unit) {
    BottomSheet(onDismiss) {
        Row(Modifier.fillMaxWidth().padding(start = 8.dp, bottom = 6.dp), verticalAlignment = Alignment.CenterVertically) {
            Text(title, Modifier.weight(1f).semantics { heading() }, fontSize = 20.sp, fontWeight = FontWeight.SemiBold)
            val close = phoneString(R.string.mobile_close)
            Box(
                Modifier.size(48.dp).clip(CircleShape).clickable(role = Role.Button, onClick = onDismiss),
                contentAlignment = Alignment.Center,
            ) {
                Icon(PhoneIcons.Close, contentDescription = close, tint = Phone.colors.muted, modifier = Modifier.size(20.dp))
            }
        }
        Column(Modifier.padding(horizontal = 8.dp, vertical = 4.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
            ContentFilter.entries.chunked(2).forEach { pair ->
                Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                    pair.forEach { type ->
                        KindTile(type, type == selected, Modifier.weight(1f)) {
                            onDismiss()
                            onSelect(type)
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun KindTile(type: ContentFilter, selected: Boolean, modifier: Modifier, onClick: () -> Unit) {
    val colors = Phone.colors
    val content = if (selected) colors.onText else colors.text
    Column(
        modifier.heightIn(min = 92.dp).clip(RoundedCornerShape(20.dp)).background(if (selected) colors.text else colors.soft)
            .selectable(selected, role = Role.RadioButton, onClick = onClick).padding(8.dp),
        horizontalAlignment = Alignment.CenterHorizontally,
        verticalArrangement = Arrangement.spacedBy(8.dp, Alignment.CenterVertically),
    ) {
        Icon(kindIcon(type), contentDescription = null, tint = content, modifier = Modifier.size(26.dp))
        Text(kindLabel(type), color = content, fontSize = 15.sp, fontWeight = FontWeight.Medium, textAlign = TextAlign.Center)
    }
}
