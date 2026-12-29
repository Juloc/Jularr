package de.juloc.jularr.phone.filter

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.material3.minimumInteractiveComponentSize
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextDecoration
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.R
import de.juloc.jularr.core.app.media.FilterYears
import de.juloc.jularr.core.app.media.GenreChoice
import de.juloc.jularr.core.app.media.YearSpan
import de.juloc.jularr.phone.ui.BottomSheet
import de.juloc.jularr.phone.ui.GenreIcons
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.phoneString
import java.time.Year

/** The fill of an excluded genre or chip: a faint red. */
@Composable
internal fun withoutFill(): Color = Phone.colors.error.copy(alpha = if (Phone.colors.light) 0.1f else 0.14f)

/**
 * Every filter of a list in one sheet. A change works at once behind it; the button at the foot only closes. A section
 * without choices is not shown.
 */
@OptIn(ExperimentalLayoutApi::class)
@Composable
internal fun FilterSheet(
    genres: List<GenreRow>,
    years: YearSpan,
    onYears: (YearSpan) -> Unit,
    ratings: List<Pick>,
    seen: List<Pick>,
    sorts: List<Pick>,
    onReset: () -> Unit,
    onDismiss: () -> Unit,
) {
    BottomSheet(onDismiss) {
        Row(Modifier.fillMaxWidth().padding(start = 8.dp), verticalAlignment = Alignment.CenterVertically) {
            Text(
                phoneString(R.string.mobile_filter), Modifier.weight(1f).semantics { heading() },
                fontSize = 20.sp, fontWeight = FontWeight.SemiBold,
            )
            Box(
                Modifier.heightIn(min = 48.dp).widthIn(min = 48.dp).clip(CircleShape)
                    .clickable(role = Role.Button, onClick = onReset).padding(horizontal = 12.dp),
                contentAlignment = Alignment.Center,
            ) {
                Text(phoneString(R.string.mobile_filter_reset), color = Phone.colors.muted, fontSize = 15.sp)
            }
        }
        Column(Modifier.weight(1f, fill = false).verticalScroll(rememberScrollState()).padding(horizontal = 8.dp)) {
            if (genres.isNotEmpty()) {
                Heading(phoneString(R.string.mobile_genre))
                Key()
                Choices { genres.forEach { GenreChip(it) } }
            }
            val thisYear = Year.now().value
            YearRange(years, thisYear, onYears, heading = { Heading(phoneString(R.string.mobile_year), it) }) {
                Choices {
                    FilterYears.choices(thisYear).forEach { choice ->
                        PickChip(Pick(yearLabel(choice), choice == years) { onYears(if (choice == years) YearSpan() else choice) })
                    }
                }
            }
            Section(phoneString(R.string.mobile_rating), ratings)
            Section(phoneString(R.string.mobile_seen), seen)
            Section(phoneString(R.string.mobile_sort), sorts)
        }
        Box(
            Modifier.padding(start = 8.dp, end = 8.dp, top = 10.dp).fillMaxWidth().heightIn(min = 52.dp).clip(CircleShape)
                .background(Phone.colors.text).clickable(role = Role.Button, onClick = onDismiss).padding(12.dp),
            contentAlignment = Alignment.Center,
        ) {
            Text(
                phoneString(R.string.mobile_filter_show), color = Phone.colors.onText, fontSize = 16.sp,
                fontWeight = FontWeight.SemiBold, textAlign = TextAlign.Center,
            )
        }
    }
}

@Composable
private fun ColumnScope.Section(title: String, picks: List<Pick>) {
    if (picks.isEmpty()) return
    Heading(title)
    Choices { picks.forEach { PickChip(it) } }
}

@Composable
private fun Heading(title: String, value: String? = null) {
    Row(Modifier.fillMaxWidth().padding(top = 18.dp, bottom = 8.dp), Arrangement.spacedBy(12.dp)) {
        Text(title, Modifier.weight(1f).semantics { heading() }, fontSize = 15.sp, fontWeight = FontWeight.SemiBold)
        if (value != null) Text(value, color = Phone.colors.muted, fontSize = 14.sp)
    }
}

/** The short key above the genres. */
@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun Key() {
    FlowRow(Modifier.padding(bottom = 6.dp), horizontalArrangement = Arrangement.spacedBy(16.dp)) {
        KeyEntry(Phone.colors.text, phoneString(R.string.mobile_genre_key_with))
        KeyEntry(Phone.colors.error, phoneString(R.string.mobile_genre_key_without))
    }
}

@Composable
private fun KeyEntry(dot: Color, text: String) {
    Row(horizontalArrangement = Arrangement.spacedBy(6.dp), verticalAlignment = Alignment.CenterVertically) {
        Box(Modifier.size(12.dp).background(dot, CircleShape))
        Text(text, color = Phone.colors.muted, fontSize = 13.sp)
    }
}

// The targets are 48 dp high and the chips 44, so 4 dp between the rows make the 8 dp of the draft.
@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun Choices(content: @Composable () -> Unit) {
    FlowRow(
        horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(4.dp),
    ) { content() }
}

@Composable
private fun GenreChip(row: GenreRow) {
    val colors = Phone.colors
    val (fill, content) = when (row.choice) {
        GenreChoice.ANY -> colors.soft to colors.text
        GenreChoice.WITH -> colors.text to colors.onText
        GenreChoice.WITHOUT -> withoutFill() to colors.error
    }
    val spoken = phoneString(
        when (row.choice) {
            GenreChoice.ANY -> R.string.mobile_genre_any
            GenreChoice.WITH -> R.string.mobile_genre_with
            GenreChoice.WITHOUT -> R.string.mobile_genre_without
        },
        row.label,
    )
    Row(
        Modifier.minimumInteractiveComponentSize().heightIn(min = 44.dp).clip(CircleShape).background(fill)
            .clickable(role = Role.Button, onClick = row.onTap).semantics { contentDescription = spoken }
            .padding(start = 11.dp, end = 14.dp),
        horizontalArrangement = Arrangement.spacedBy(7.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Icon(GenreIcons.of(row.iconId), contentDescription = null, tint = content, modifier = Modifier.size(20.dp))
        Text(
            row.label, color = content, fontSize = 14.5.sp, modifier = Modifier.clearAndSetSemantics {},
            textDecoration = TextDecoration.LineThrough.takeIf { row.choice == GenreChoice.WITHOUT },
        )
    }
}

@Composable
private fun PickChip(pick: Pick) {
    val colors = Phone.colors
    Box(
        Modifier.minimumInteractiveComponentSize().heightIn(min = 44.dp).clip(CircleShape)
            .background(if (pick.selected) colors.text else colors.soft)
            .selectable(pick.selected, role = Role.RadioButton, onClick = pick.onSelect)
            .padding(horizontal = 16.dp),
        contentAlignment = Alignment.Center,
    ) {
        Text(pick.label, color = if (pick.selected) colors.onText else colors.text, fontSize = 14.5.sp)
    }
}
