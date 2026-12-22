package de.juloc.jularr.tv.details

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.requiredHeight
import androidx.compose.foundation.layout.width
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Bookmark
import androidx.compose.material.icons.filled.Check
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.outlined.BookmarkBorder
import androidx.compose.material.icons.outlined.Language
import androidx.compose.material.icons.outlined.Person
import androidx.compose.material.icons.outlined.VideoLibrary
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material.icons.outlined.Close
import androidx.compose.material.icons.outlined.Download
import androidx.compose.material.icons.outlined.Notifications
import androidx.compose.material.icons.outlined.Search
import androidx.compose.ui.draw.clip
import androidx.compose.ui.unit.dp
import androidx.tv.material3.Icon
import de.juloc.jularr.tv.TvCardMark
import de.juloc.jularr.tv.request.languageName
import de.juloc.jularr.tv.tvCenteredStyle
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.geometry.Rect
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.layout.LayoutCoordinates
import androidx.compose.ui.layout.boundsInRoot
import androidx.compose.ui.layout.onGloballyPositioned
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.sp
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.Text
import de.juloc.jularr.tv.R
import de.juloc.jularr.tv.TvArtwork
import de.juloc.jularr.tv.TvPill
import de.juloc.jularr.tv.TvPillKind
import de.juloc.jularr.tv.home.HeroFactsLine
import de.juloc.jularr.tv.home.HomeDimens
import de.juloc.jularr.tv.home.heroBackdropShade
import de.juloc.jularr.tv.tvString

/** The remote's places in the head, by the keys the focus memory knows them under. */
internal class DetailsButtons {
    val main = FocusRequester()
    val language = FocusRequester()
    val remember = FocusRequester()
    val cast = FocusRequester()
    val versions = FocusRequester()
    val cancel = FocusRequester()

    fun byKey(key: String): FocusRequester? = when (key) {
        KEY_MAIN -> main
        KEY_LANGUAGE -> language
        KEY_REMEMBER -> remember
        KEY_CAST -> cast
        KEY_VERSIONS -> versions
        KEY_CANCEL -> cancel
        else -> null
    }
}

internal const val KEY_MAIN = "main"
internal const val KEY_LANGUAGE = "language"
internal const val KEY_REMEMBER = "remember"
internal const val KEY_CAST = "cast"
internal const val KEY_VERSIONS = "versions"
internal const val KEY_CANCEL = "cancel"

internal class DetailsHeadActions(
    val onMain: () -> Unit,
    val onLanguage: (Rect) -> Unit,
    val onRemember: () -> Unit,
    val onCast: () -> Unit,
    val onVersions: (Rect) -> Unit,
    val onLoadLanguage: (String) -> Unit,
    val onCancel: () -> Unit,
    val onFocused: (String) -> Unit,
)

/** Title, facts, story and buttons on the left, the backdrop on the right. Its height is fixed, so nothing below it ever moves. */
@Composable
internal fun DetailsHeadSection(
    state: DetailsState,
    head: DetailsHead,
    buttons: DetailsButtons,
    actions: DetailsHeadActions,
    serverOrigin: String,
    requestHeaders: Map<String, String>,
) {
    val scheme = MaterialTheme.colorScheme
    Box(Modifier.fillMaxWidth().height(DetailsDimens.HeadHeight)) {
        Box(
            Modifier.align(Alignment.TopEnd).width(HomeDimens.HeroBackdropWidth).requiredHeight(HomeDimens.HeroBackdropHeight)
                .heroBackdropShade(scheme.background),
        ) {
            TvArtwork(head.backdropUrl, serverOrigin, requestHeaders, contentDescription = null, modifier = Modifier.matchParentSize())
        }
        Column(Modifier.padding(start = DetailsDimens.Start, top = DetailsDimens.TitleTop)) {
            Column(Modifier.width(DetailsDimens.TextWidth)) {
                Box(Modifier.fillMaxWidth().height(DetailsDimens.TitleBox), contentAlignment = Alignment.BottomStart) {
                    val size = titleSizeSp(head.title)
                    Text(
                        head.title, color = scheme.onSurface, fontSize = size.sp, lineHeight = (size * DetailsDimens.TitleLineFactor).sp,
                        fontWeight = FontWeight.Medium, maxLines = 2, overflow = TextOverflow.Ellipsis,
                    )
                }
                Box(Modifier.padding(top = HomeDimens.HeroTitleGap)) {
                    val badge = requestBadge(state)
                    HeroFactsLine(head.rating, factsOf(state, head), if (badge == null) state.mark else TvCardMark.None) {
                        if (badge != null) MissingBadge(badge)
                    }
                }
                Text(
                    head.overview.orEmpty(),
                    color = scheme.onSurface.copy(alpha = OVERVIEW_ALPHA),
                    fontSize = HomeDimens.HeroOverviewSize,
                    lineHeight = HomeDimens.HeroOverviewLine,
                    minLines = DetailsDimens.OverviewLines,
                    maxLines = DetailsDimens.OverviewLines,
                    overflow = TextOverflow.Ellipsis,
                )
            }
            HeadButtons(state, head, buttons, actions)
            detailsNote(state, head)?.let {
                Text(
                    it, color = scheme.onSurfaceVariant, fontSize = DetailsDimens.NoteSize, maxLines = 2, overflow = TextOverflow.Ellipsis,
                    modifier = Modifier.width(DetailsDimens.TextWidth).padding(top = DetailsDimens.NoteTop),
                )
            }
        }
    }
}

@Composable
private fun HeadButtons(state: DetailsState, head: DetailsHead, buttons: DetailsButtons, actions: DetailsHeadActions) {
    val action = state.action
    val own = state.own
    Row(Modifier.padding(top = HomeDimens.HeroButtonsGap), horizontalArrangement = Arrangement.spacedBy(HomeDimens.ButtonSpacing)) {
        if (action != DetailsMainAction.None) {
            val offered = own?.offered.orEmpty()
            val label = when (action) {
                DetailsMainAction.Resume -> tvString(R.string.tv_details_continue)
                DetailsMainAction.Request -> tvString(R.string.tv_details_load)
                DetailsMainAction.Requested -> tvString(R.string.tv_details_requested)
                DetailsMainAction.Searching -> tvString(R.string.tv_details_searching)
                DetailsMainAction.Downloading -> tvString(R.string.tv_details_downloading, own?.percent ?: 0)
                DetailsMainAction.LoadLanguage -> tvString(R.string.tv_details_load_language, languageName(offered.first()))
                DetailsMainAction.Notify -> tvString(R.string.tv_details_notify)
                else -> tvString(R.string.tv_home_hero_play)
            }
            val icon = when (action) {
                DetailsMainAction.Request, DetailsMainAction.LoadLanguage -> Icons.Outlined.Download
                DetailsMainAction.Requested -> Icons.Filled.Check
                DetailsMainAction.Searching -> Icons.Outlined.Search
                DetailsMainAction.Downloading -> null
                DetailsMainAction.Notify -> if (own?.keptSearching == true) Icons.Filled.Check else Icons.Outlined.Notifications
                else -> Icons.Filled.PlayArrow
            }
            TvPill(
                label, actions.onMain, Modifier.focusRequester(buttons.main), TvPillKind.Button, icon = icon,
                ring = if (action == DetailsMainAction.Downloading) (own?.percent ?: 0) / 100f else null,
                onFocused = { actions.onFocused(KEY_MAIN) },
            )
            if (action == DetailsMainAction.LoadLanguage) offered.drop(1).forEach { code ->
                HeadButton(
                    tvString(R.string.tv_details_load_language, languageName(code)), Icons.Outlined.Download,
                    buttons.language, KEY_LANGUAGE, actions.onFocused,
                ) { actions.onLoadLanguage(code) }
            }
        }
        if (state.canRequest && canCancel(action, own)) {
            HeadButton(tvString(R.string.tv_details_cancel), Icons.Outlined.Close, buttons.cancel, KEY_CANCEL, actions.onFocused, onClick = actions.onCancel)
        }
        val locale = requestLocale(state.locales, state.chosenLocale, state.languages)
        if (action == DetailsMainAction.Request && locale != null) {
            MenuButton(locale.name, Icons.Outlined.Language, buttons.language, KEY_LANGUAGE, actions.onFocused, actions.onLanguage)
        }
        if (state.canRemember) {
            HeadButton(
                tvString(if (head.remembered) R.string.tv_home_hero_remembered else R.string.tv_home_hero_remember),
                if (head.remembered) Icons.Filled.Bookmark else Icons.Outlined.BookmarkBorder,
                buttons.remember, KEY_REMEMBER, actions.onFocused, onClick = actions.onRemember,
            )
        }
        if (state.people.isNotEmpty()) {
            HeadButton(tvString(R.string.tv_credits_title), Icons.Outlined.Person, buttons.cast, KEY_CAST, actions.onFocused, onClick = actions.onCast)
        }
        if ((state.editions?.size ?: 0) > 1) {
            MenuButton(tvString(R.string.tv_details_versions), Icons.Outlined.VideoLibrary, buttons.versions, KEY_VERSIONS, actions.onFocused, actions.onVersions)
        }
    }
}

@Composable
private fun HeadButton(
    text: String, icon: ImageVector, requester: FocusRequester, key: String, onFocused: (String) -> Unit, onClick: () -> Unit,
) = TvPill(text, onClick, Modifier.focusRequester(requester), TvPillKind.Button, icon = icon, onFocused = { onFocused(key) })

/** A button that opens a small menu under itself, so it reports where it is when pressed. */
@Composable
private fun MenuButton(
    text: String, icon: ImageVector, requester: FocusRequester, key: String, onFocused: (String) -> Unit, onOpen: (Rect) -> Unit,
) {
    var place by remember { mutableStateOf<LayoutCoordinates?>(null) }
    TvPill(
        text, { place?.takeIf { it.isAttached }?.let { onOpen(it.boundsInRoot()) } },
        Modifier.focusRequester(requester).onGloballyPositioned { place = it },
        TvPillKind.Button, icon = icon, onFocused = { onFocused(key) },
    )
}

@Composable
private fun factsOf(state: DetailsState, head: DetailsHead): List<String> {
    val kind = when (head.kind) {
        DetailsKind.MOVIE -> tvString(R.string.tv_home_format_movie)
        DetailsKind.SERIES -> {
            val regular = state.seasons?.count { it.number > 0 } ?: 0
            if (regular > 1) tvString(R.string.tv_anime_seasons_count, regular) else tvString(R.string.tv_home_format_series)
        }
    }
    return listOfNotNull(head.year?.toString(), kind, head.runtimeMinutes?.let { tvString(R.string.tv_details_minutes, it) })
}

/** The quiet line under the buttons: where the viewer stopped, or that something did not work. */
@Composable
private fun detailsNote(state: DetailsState, head: DetailsHead): String? = when {
    state.request == DetailsRequestPhase.Failed -> tvString(R.string.tv_details_request_failed)
    state.action == DetailsMainAction.Resume -> resumeLine(state)
    state.action == DetailsMainAction.None && (state.play == DetailsPlay.Nothing || (state.play == null && !head.seemsAvailable)) ->
        tvString(R.string.tv_details_not_in_library)
    else -> null
}

/** The words of the red badge when nothing was found: not in the searched language, or nowhere. */
@Composable
private fun requestBadge(state: DetailsState): String? {
    val own = state.own ?: return null
    return when (state.action) {
        DetailsMainAction.LoadLanguage -> tvString(R.string.tv_details_not_in_language, languageName(own.language))
        DetailsMainAction.Notify -> tvString(R.string.tv_details_nowhere)
        else -> null
    }
}

@Composable
private fun MissingBadge(text: String) {
    val scheme = MaterialTheme.colorScheme
    Row(
        Modifier.clip(CircleShape).background(scheme.onSurface.copy(alpha = BADGE_FILL)).padding(horizontal = BadgePadding, vertical = BadgeLine),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(BadgeGap),
    ) {
        Icon(Icons.Outlined.Close, contentDescription = null, tint = scheme.error, modifier = Modifier.size(BadgeIcon))
        Text(text, style = tvCenteredStyle(HomeDimens.HeroMetaSize), color = scheme.error)
    }
}

@Composable
private fun resumeLine(state: DetailsState): String? {
    val resume = state.resume ?: return null
    val left = resume.minutesLeft?.let { tvString(R.string.tv_home_fact_minutes_left, it.toInt()) }
    val place = if (resume.season != null && resume.episode != null) tvString(R.string.tv_home_resume_place, resume.season, resume.episode) else null
    return listOfNotNull(place, left).joinToString(" · ").ifEmpty { null }
}

private const val OVERVIEW_ALPHA = 0.9f
private const val BADGE_FILL = 0.12f
private val BadgePadding = 8.dp
private val BadgeLine = 3.dp
private val BadgeGap = 4.dp
private val BadgeIcon = 12.dp
