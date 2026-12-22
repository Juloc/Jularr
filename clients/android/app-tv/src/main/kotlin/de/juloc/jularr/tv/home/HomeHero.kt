package de.juloc.jularr.tv.home

import android.provider.Settings
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.requiredHeight
import androidx.compose.foundation.layout.width
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Bookmark
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.outlined.BookmarkBorder
import androidx.compose.material.icons.outlined.Info
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.snapshotFlow
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.drawWithCache
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.input.key.Key
import androidx.compose.ui.input.key.KeyEventType
import androidx.compose.ui.input.key.key
import androidx.compose.ui.input.key.onPreviewKeyEvent
import androidx.compose.ui.input.key.type
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.tv.material3.Button
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.Text
import coil3.SingletonImageLoader
import de.juloc.jularr.tv.R
import de.juloc.jularr.tv.TvArtwork
import de.juloc.jularr.tv.TvContentFilter
import de.juloc.jularr.tv.TvPill
import de.juloc.jularr.tv.TvPillKind
import de.juloc.jularr.tv.TvUpdateHint
import de.juloc.jularr.tv.artworkRequest
import de.juloc.jularr.tv.resolveArtworkSource
import de.juloc.jularr.tv.settings.ThemeChoice
import de.juloc.jularr.tv.tvString
import kotlinx.coroutines.flow.collectLatest

/** What the hero's buttons do, for the title they were pressed on. */
internal class HomeHeroActions(
    val onPlay: (HomeCard) -> Unit,
    val onDetails: (HomeCard) -> Unit,
    val onRemember: (HomeCard) -> Unit,
)

/** Share of the width to page colour: it runs out slowly, so a bright picture shows no edge. */
private val BackdropShade = listOf(0f to 1f, 0.28f to 0.8f, 0.4f to 0.52f, 0.5f to 0.28f, 0.6f to 0.1f, 0.68f to 0.02f, 0.75f to 0f)
private const val BACKDROP_FLOOR_START = 0.01f
private const val BACKDROP_FLOOR_END = 0.5f
private const val OVERVIEW_ALPHA = 0.9f

/**
 * The first item of Home: filter pills, and under them the title Home recommends with its backdrop on the right; with several
 * titles it turns through them. Its height is fixed, so the rows below never move. [message] takes the place of the title when
 * there is nothing to show.
 */
@Composable
internal fun HomeHeroSection(
    heroes: List<HomeCard>,
    remembered: Map<Long, Boolean>,
    canRemember: Boolean,
    filter: TvContentFilter,
    quietLine: String?,
    updateHint: TvUpdateHint?,
    serverOrigin: String,
    requestHeaders: Map<String, String>,
    firstButton: FocusRequester?,
    actions: HomeHeroActions,
    state: HomeHeroState,
    turning: Boolean,
    onFilter: (TvContentFilter) -> Unit,
    onOpenUpdate: () -> Unit,
    onFocused: () -> Unit,
    message: (@Composable BoxScope.() -> Unit)?,
) {
    val details = remember { FocusRequester() }
    var playFocused by remember { mutableStateOf(false) }
    val current by rememberUpdatedState(heroes)
    val count = heroes.size
    val active = turning && count > 1 && animationsOn()

    LaunchedEffect(heroes.map { it.key }) { state.reset() }
    LaunchedEffect(state) {
        state.run { target -> if (playFocused && current.getOrNull(target)?.inLibrary == false) details.requestFocus() }
    }
    LaunchedEffect(active, count) {
        if (!active) return@LaunchedEffect state.stop()
        // Every key and every turn starts the pause anew.
        snapshotFlow { state.shown to state.activity }.collectLatest { state.wait(count) }
    }
    HeroPreload(heroes, state.shown, serverOrigin, requestHeaders)

    Box(Modifier.fillMaxWidth().height(HomeDimens.HeroHeight)) {
        if (heroes.isNotEmpty()) {
            HeroBackdrop(heroes, state, serverOrigin, requestHeaders, Modifier.align(Alignment.TopEnd))
        }
        HomeFilterBar(selected = filter, onSelect = onFilter, onFocused = onFocused, modifier = Modifier.padding(start = HomeDimens.ContentStart))
        quietLine?.let {
            Text(
                it,
                style = MaterialTheme.typography.bodySmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
                modifier = Modifier.padding(start = HomeDimens.ContentStart, top = HomeDimens.NoticeTop),
            )
        }
        updateHint?.let { hint ->
            Button(onClick = onOpenUpdate, modifier = Modifier.align(Alignment.TopEnd).padding(end = HomeDimens.EdgeEnd)) {
                Text(
                    when (hint) {
                        is TvUpdateHint.Required -> tvString(R.string.tv_update_hint_required)
                        is TvUpdateHint.Available -> tvString(R.string.tv_update_hint_available, hint.version)
                    },
                )
            }
        }
        if (heroes.isNotEmpty()) {
            HeroText(
                heroes, remembered, canRemember, firstButton, details, actions, state,
                onPlayFocus = { playFocused = it }, onFocused = onFocused, modifier = Modifier.align(Alignment.BottomStart),
            )
            if (count > 1) HeroDots(state, count, Modifier.align(Alignment.BottomEnd).padding(end = HomeDimens.HeroDotsEnd, bottom = HomeDimens.HeroDotsBottom))
        }
        message?.invoke(this)
    }
}

/** Only the next title's picture is fetched ahead, so a turn never waits for it. */
@Composable
private fun HeroPreload(heroes: List<HomeCard>, shown: Int, serverOrigin: String, requestHeaders: Map<String, String>) {
    val context = LocalContext.current
    val next = heroes.getOrNull((shown + 1) % heroes.size.coerceAtLeast(1))?.takeIf { heroes.size > 1 }?.backdropUrl
    LaunchedEffect(next, serverOrigin, requestHeaders) {
        val source = resolveArtworkSource(serverOrigin, next) ?: return@LaunchedEffect
        SingletonImageLoader.get(context).enqueue(artworkRequest(context, source, requestHeaders))
    }
}

/** Whether anything may move by itself (the system's switch and the app's "Reduce motion"); without it the hero stays on its title. */
@Composable
private fun animationsOn(): Boolean {
    val resolver = LocalContext.current.contentResolver
    return !ThemeChoice.theme.reducedMotion && remember { Settings.Global.getFloat(resolver, Settings.Global.ANIMATOR_DURATION_SCALE, 1f) > 0f }
}

/** The backdrop fades into the page towards the text on its left and towards the rows below it. */
internal fun Modifier.heroBackdropShade(page: Color): Modifier = drawWithCache {
    val side = Brush.horizontalGradient(*BackdropShade.map { (at, alpha) -> at to page.copy(alpha = alpha) }.toTypedArray())
    val floor = Brush.verticalGradient(
        0f to Color.Transparent,
        1f - BACKDROP_FLOOR_END to Color.Transparent,
        1f - BACKDROP_FLOOR_START to page,
    )
    onDrawWithContent {
        drawContent()
        drawRect(side)
        drawRect(floor)
    }
}

@Composable
private fun HeroBackdrop(heroes: List<HomeCard>, state: HomeHeroState, serverOrigin: String, requestHeaders: Map<String, String>, modifier: Modifier) {
    val page = MaterialTheme.colorScheme.background
    Box(
        modifier
            .width(HomeDimens.HeroBackdropWidth)
            .requiredHeight(HomeDimens.HeroBackdropHeight)
            .offset(y = -HomeDimens.EdgeTop)
            .heroBackdropShade(page),
    ) {
        val from = heroes.getOrNull(state.backdropFrom)?.backdropUrl
        val to = heroes.getOrNull(state.backdropTo)?.backdropUrl
        TvArtwork(from, serverOrigin, requestHeaders, contentDescription = null, modifier = Modifier.matchParentSize())
        if (to != from) {
            TvArtwork(to, serverOrigin, requestHeaders, contentDescription = null, modifier = Modifier.matchParentSize().graphicsLayer { alpha = state.mix.value })
        }
    }
}

@Composable
private fun HeroText(
    heroes: List<HomeCard>,
    remembered: Map<Long, Boolean>,
    canRemember: Boolean,
    firstButton: FocusRequester?,
    details: FocusRequester,
    actions: HomeHeroActions,
    state: HomeHeroState,
    onPlayFocus: (Boolean) -> Unit,
    onFocused: () -> Unit,
    modifier: Modifier,
) {
    val scheme = MaterialTheme.colorScheme
    val card = heroes.getOrNull(state.shown) ?: heroes.first()
    val count = heroes.size
    val next = if (count > 1) ({ state.turnTo((state.shown + 1) % count) }) else null
    // A press acts on the title that was fully shown when its key went down, whatever has turned since.
    fun act(run: (HomeCard) -> Unit) = heroes.getOrNull(state.takePressed())?.let(run)
    Column(modifier.padding(start = HomeDimens.ContentStart, bottom = HomeDimens.HeroTextBottom).width(HomeDimens.HeroTextWidth)) {
        Column(Modifier.graphicsLayer { alpha = state.textAlpha.value }) {
            Text(
                card.title,
                color = scheme.onSurface,
                fontSize = HomeDimens.HeroTitleSize,
                lineHeight = HomeDimens.HeroTitleLine,
                fontWeight = FontWeight.Medium,
                maxLines = HomeDimens.HeroTitleLines,
                overflow = TextOverflow.Ellipsis,
                modifier = Modifier.padding(bottom = HomeDimens.HeroTitleGap),
            )
            HeroFacts(card)
            Text(
                card.overview.orEmpty(),
                color = scheme.onSurface.copy(alpha = OVERVIEW_ALPHA),
                fontSize = HomeDimens.HeroOverviewSize,
                lineHeight = HomeDimens.HeroOverviewLine,
                minLines = HomeDimens.HeroOverviewLines,
                maxLines = HomeDimens.HeroOverviewLines,
                overflow = TextOverflow.Ellipsis,
            )
        }
        Row(Modifier.padding(top = HomeDimens.HeroButtonsGap), horizontalArrangement = Arrangement.spacedBy(HomeDimens.ButtonSpacing)) {
            val first = if (firstButton != null) Modifier.focusRequester(firstButton) else Modifier
            if (card.inLibrary) {
                HeroButton(
                    tvString(R.string.tv_home_hero_play), Icons.Filled.PlayArrow, { act(actions.onPlay) },
                    first.onFocusChanged { onPlayFocus(it.isFocused) }, state, null, onFocused,
                )
            }
            HeroButton(
                tvString(R.string.tv_home_hero_details), Icons.Outlined.Info, { act(actions.onDetails) },
                (if (card.inLibrary) Modifier else first).focusRequester(details), state, next.takeIf { !canRemember }, onFocused,
            )
            if (canRemember) {
                val done = remembered[(card.target as? HomeTarget.Work)?.workId] == true
                HeroButton(
                    tvString(if (done) R.string.tv_home_hero_remembered else R.string.tv_home_hero_remember),
                    if (done) Icons.Filled.Bookmark else Icons.Outlined.BookmarkBorder,
                    { act(actions.onRemember) }, Modifier, state, next, onFocused,
                )
            }
        }
    }
}

/** A hero button; the last one of the row turns to the next title on RIGHT, and the focus stays where it is. */
@Composable
private fun HeroButton(
    label: String, icon: ImageVector, onClick: () -> Unit, modifier: Modifier,
    state: HomeHeroState, onRight: (() -> Unit)?, onFocused: () -> Unit,
) = TvPill(
    label, onClick,
    modifier.onPreviewKeyEvent { event ->
        when {
            event.type != KeyEventType.KeyDown -> false
            event.key in SELECT_KEYS -> { state.selectDown(); false }
            event.key == Key.DirectionRight && onRight != null -> { onRight(); true }
            else -> false
        }
    },
    TvPillKind.Button, icon = icon, onFocused = onFocused,
)

private val SELECT_KEYS = setOf(Key.DirectionCenter, Key.Enter, Key.NumPadEnter)
