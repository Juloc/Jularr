package de.juloc.jularr.phone.details

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.R
import de.juloc.jularr.core.app.details.DetailsEdition
import de.juloc.jularr.core.app.details.DetailsState
import de.juloc.jularr.core.app.details.PlayChoice
import de.juloc.jularr.core.app.details.requestLocale
import de.juloc.jularr.core.app.details.shownSeason
import de.juloc.jularr.core.app.media.LanguageCode
import de.juloc.jularr.phone.ui.BottomSheet
import de.juloc.jularr.phone.ui.Flag
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.languageName
import de.juloc.jularr.phone.ui.phoneString
import de.juloc.jularr.phone.ui.textLocale

private class SheetEntry(
    val key: Long,
    val text: String,
    val end: String? = null,
    val flag: String? = null,
    val selected: Boolean = false,
    val onClick: () -> Unit,
)

@Composable
internal fun DetailsSheetView(sheet: DetailsSheet, state: DetailsState, callbacks: DetailsCallbacks, onDismiss: () -> Unit) {
    val entries = when (sheet) {
        DetailsSheet.Season -> seasonEntries(state, callbacks)
        DetailsSheet.Language -> {
            val chosen = requestLocale(state.locales, state.chosenLocale, state.languages)?.id
            state.locales.map {
                SheetEntry(it.id, it.name, flag = LanguageCode.of(it.code), selected = it.id == chosen) { callbacks.onLocale(it.id) }
            }
        }
        DetailsSheet.Versions -> state.editions.orEmpty().map { edition ->
            SheetEntry(edition.assetId, versionText(edition)) { callbacks.onPlay(edition.assetId) }
        }
    }
    val title = when (sheet) {
        DetailsSheet.Season -> phoneString(R.string.mobile_details_season)
        DetailsSheet.Versions -> phoneString(R.string.mobile_details_versions)
        DetailsSheet.Language -> null
    }
    BottomSheet(onDismiss) {
        if (title != null) {
            Text(title, fontSize = 18.sp, fontWeight = FontWeight.Medium, modifier = Modifier.padding(start = 14.dp, bottom = 12.dp))
        }
        LazyColumn {
            items(entries, key = { it.key }) { entry ->
                Line(entry) {
                    onDismiss()
                    entry.onClick()
                }
            }
        }
    }
}

@Composable
private fun seasonEntries(state: DetailsState, callbacks: DetailsCallbacks): List<SheetEntry> {
    val seasons = state.seasons.orEmpty()
    val shown = shownSeason(seasons, state.chosenSeason, (state.play as? PlayChoice.Episode)?.episode)
    return seasons.map { season ->
        val count = season.episodes.size
        val label = if (season.missing) R.string.mobile_details_episode_missing else R.string.mobile_details_episode_count
        SheetEntry(season.number.toLong(), seasonName(season.number), phoneString(label, count), selected = season.number == shown) {
            callbacks.onSeason(season.number)
        }
    }
}

/** "1080p · Deutsch, Japanisch · 4,2 GB" */
@Composable
private fun versionText(edition: DetailsEdition): String {
    val locale = textLocale()
    val audio = edition.audio.map { languageName(LanguageCode.of(it)) }.distinct().joinToString(", ")
    val size = edition.sizeBytes.takeIf { it > 0 }?.let { "%.1f GB".format(locale, it / 1_000_000_000.0) }
    return listOfNotNull(edition.height?.let { "${it}p" }, audio.ifEmpty { null }, size).joinToString(" · ")
}

@Composable
private fun Line(entry: SheetEntry, onClick: () -> Unit) {
    Row(
        Modifier.fillMaxWidth().heightIn(min = 50.dp).clip(CircleShape)
            .background(if (entry.selected) Phone.colors.soft else Color.Transparent)
            .clickable(onClick = onClick).padding(horizontal = 16.dp),
        horizontalArrangement = Arrangement.spacedBy(12.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        entry.flag?.let { Flag(it) }
        Text(entry.text, fontSize = 15.sp, modifier = Modifier.weight(1f))
        entry.end?.let { Text(it, color = Phone.colors.muted, fontSize = 13.sp) }
        if (entry.selected) Icon(PhoneIcons.Check, contentDescription = null, modifier = Modifier.size(20.dp))
    }
}
