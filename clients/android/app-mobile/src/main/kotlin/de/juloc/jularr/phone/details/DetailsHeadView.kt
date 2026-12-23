package de.juloc.jularr.phone.details

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.semantics.selected
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.R
import de.juloc.jularr.core.app.details.DetailsHead
import de.juloc.jularr.core.app.details.DetailsKind
import de.juloc.jularr.core.app.details.DetailsState
import de.juloc.jularr.core.app.details.MainAction
import de.juloc.jularr.core.app.details.action
import de.juloc.jularr.core.app.details.canCancel
import de.juloc.jularr.core.app.details.is4k
import de.juloc.jularr.core.app.details.regularSeasons
import de.juloc.jularr.core.app.details.requestLocale
import de.juloc.jularr.core.app.media.LanguageCode
import de.juloc.jularr.core.app.request.BlockedReason
import de.juloc.jularr.phone.ui.Artwork
import de.juloc.jularr.phone.ui.CardMarkPill
import de.juloc.jularr.phone.ui.Chip
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.languageName
import de.juloc.jularr.phone.ui.phoneString
import de.juloc.jularr.phone.ui.ratingText

/** Picture, title, facts, the main button, the overview and the small buttons. */
@Composable
internal fun DetailsHeadView(
    state: DetailsState,
    head: DetailsHead,
    remembered: Boolean,
    callbacks: DetailsCallbacks,
    onSheet: (DetailsSheet) -> Unit,
) {
    val page = Phone.colors.background
    Box(Modifier.fillMaxWidth()) {
        Box(Modifier.fillMaxWidth().height(300.dp)) {
            Artwork(head.backdropUrl, null, Modifier.fillMaxWidth().height(300.dp))
            Box(
                Modifier.fillMaxWidth().height(300.dp).background(
                    Brush.verticalGradient(
                        0f to Color(0x800F1013), 0.25f to Color(0x000F1013), 0.42f to page.copy(alpha = 0f),
                        0.82f to page.copy(alpha = 0.88f), 1f to page,
                    ),
                ),
            )
        }
        Column(Modifier.padding(top = 266.dp)) {
            Column(Modifier.padding(horizontal = 16.dp)) {
                Text(head.title, fontSize = 28.sp, lineHeight = 32.sp, fontWeight = FontWeight.Medium, maxLines = 3, overflow = TextOverflow.Ellipsis)
                Facts(state, head)
                DetailsButtons(state, callbacks)
                buttonNote(state)?.let { Text(it, color = Phone.colors.muted, fontSize = 14.sp, modifier = Modifier.padding(top = 11.dp)) }
            }
            head.overview?.let { Overview(it) }
            SmallButtons(state, remembered, callbacks, onSheet)
        }
    }
}

@Composable
private fun Facts(state: DetailsState, head: DetailsHead) {
    val colors = Phone.colors
    val seasons = regularSeasons(state.seasons)
    val kind = when {
        head.kind == DetailsKind.MOVIE -> phoneString(R.string.mobile_format_movie)
        seasons > 1 -> phoneString(R.string.mobile_details_seasons_count, seasons)
        else -> phoneString(if (head.anime) R.string.mobile_filter_anime else R.string.mobile_format_series)
    }
    Row(
        Modifier.padding(top = 8.dp).horizontalScroll(rememberScrollState()),
        horizontalArrangement = Arrangement.spacedBy(14.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        head.rating?.let { Text(ratingText(it), color = colors.meta, fontSize = 14.5.sp) }
        head.year?.let { Text(it.toString(), color = colors.meta, fontSize = 14.5.sp) }
        Text(kind, color = colors.meta, fontSize = 14.5.sp)
        CardMarkPill(state.mark, Modifier.clip(CircleShape).background(colors.soft), onPicture = false)
        if (head.kind == DetailsKind.MOVIE && is4k(state.editions)) {
            Text(
                "4K", fontSize = 14.sp,
                modifier = Modifier.clip(CircleShape).background(colors.soft).padding(horizontal = 11.dp, vertical = 3.dp),
            )
        }
    }
}

/** The quiet line under the main button: what happens with a request. */
@Composable
private fun buttonNote(state: DetailsState): String? = when (state.action) {
    MainAction.Downloading -> phoneString(R.string.mobile_details_close_app)
    MainAction.Searching -> state.own?.blocked?.let { phoneString(blockedText(it)) }
    MainAction.LoadLanguage -> state.own?.let { phoneString(R.string.mobile_details_language_missing, languageName(it.language)) }
    MainAction.Notify -> phoneString(R.string.mobile_details_nowhere)
    else -> null
}

private fun blockedText(reason: BlockedReason) = when (reason) {
    BlockedReason.SearchPaused -> R.string.mobile_request_search_paused
    BlockedReason.StorageFull -> R.string.mobile_request_storage_full
    BlockedReason.StorageUnavailable -> R.string.mobile_request_storage_unavailable
    BlockedReason.SourcesUnavailable -> R.string.mobile_request_sources_unavailable
}

/** Three lines; a tap shows the rest. */
@Composable
private fun Overview(text: String) {
    var open by rememberSaveable { mutableStateOf(false) }
    Text(
        text, fontSize = 14.5.sp, lineHeight = 21.sp, color = Phone.colors.text.copy(alpha = 0.86f),
        maxLines = if (open) Int.MAX_VALUE else 3, overflow = TextOverflow.Ellipsis,
        modifier = Modifier.clickable { open = !open }.padding(start = 16.dp, end = 16.dp, top = 16.dp),
    )
}

@Composable
private fun SmallButtons(
    state: DetailsState,
    remembered: Boolean,
    callbacks: DetailsCallbacks,
    onSheet: (DetailsSheet) -> Unit,
) {
    val action = state.action
    val own = state.own
    Row(
        Modifier.padding(top = 10.dp).horizontalScroll(rememberScrollState()).padding(horizontal = 16.dp),
        horizontalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        if (state.canRequest && canCancel(action, own)) {
            Chip(phoneString(R.string.mobile_details_cancel), callbacks.onCancel, icon = PhoneIcons.Close)
        }
        if (action == MainAction.LoadLanguage && state.canRequest) {
            val icon = if (own?.keptSearching == true) PhoneIcons.Check else PhoneIcons.Bell
            Chip(phoneString(R.string.mobile_details_notify), callbacks.onNotify, icon = icon)
        }
        if (state.canRemember) {
            Chip(
                phoneString(R.string.mobile_remember), callbacks.onRemember, Modifier.semantics { selected = remembered },
                icon = if (remembered) PhoneIcons.HeartFilled else PhoneIcons.Heart,
            )
        }
        val locale = requestLocale(state.locales, state.chosenLocale, state.languages)
        if (action == MainAction.Request && locale != null) {
            Chip(locale.name, { onSheet(DetailsSheet.Language) }, flag = LanguageCode.of(locale.code), choice = true)
        }
        if (state.head?.kind == DetailsKind.MOVIE && (state.editions?.size ?: 0) > 1) {
            Chip(phoneString(R.string.mobile_details_versions), { onSheet(DetailsSheet.Versions) }, icon = PhoneIcons.Versions)
        }
    }
}
