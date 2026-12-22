package de.juloc.jularr.tv.details

import de.juloc.jularr.tv.tryFocus
import de.juloc.jularr.tv.tvScrollTo
import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.background
import androidx.compose.foundation.gestures.LocalBringIntoViewSpec
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.runtime.Composable
import androidx.lifecycle.repeatOnLifecycle
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.Lifecycle
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.runtime.snapshotFlow
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.input.key.KeyEventType
import androidx.compose.ui.input.key.onPreviewKeyEvent
import androidx.compose.ui.input.key.type
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.Text
import de.juloc.jularr.tv.R
import de.juloc.jularr.tv.TvFocusMemory
import de.juloc.jularr.tv.TvPill
import de.juloc.jularr.tv.TvPillKind
import de.juloc.jularr.tv.TvTexts
import de.juloc.jularr.tv.home.HomeDimens
import de.juloc.jularr.tv.home.NoAutomaticScroll
import de.juloc.jularr.tv.tvString
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.drop
import kotlinx.coroutines.launch

/** What the page asks of the app around it. */
internal class DetailsNavigation(
    val onPlay: (mediaAssetId: Long, episodeId: Long?) -> Unit,
    val onOpenWork: (Long) -> Unit,
    val onOpenPerson: (Long) -> Unit,
) {
    fun start(play: DetailsPlay) = when (play) {
        is DetailsPlay.Movie -> onPlay(play.assetId, null)
        is DetailsPlay.Episode -> play.episode.mediaAssetId?.let { onPlay(it, play.episode.id) } ?: Unit
        DetailsPlay.Nothing -> Unit
    }
}

@Composable
internal fun DetailsRoute(
    model: DetailsViewModel,
    workId: Long,
    serverOrigin: String,
    requestHeaders: Map<String, String>,
    focusMemory: TvFocusMemory,
    navigation: DetailsNavigation,
) {
    val state by model.state.collectAsStateWithLifecycle()
    LaunchedEffect(model) { model.onShown() }
    val owner = LocalLifecycleOwner.current
    LaunchedEffect(model, owner) { owner.lifecycle.repeatOnLifecycle(Lifecycle.State.STARTED) { model.watchRequest() } }
    // "Load and play" counts only while the viewer stays on the page.
    DisposableEffect(model) { onDispose { model.stopWaiting() } }
    LaunchedEffect(state.playWhenReady, state.play) {
        if (state.playWhenReady && (state.action == DetailsMainAction.Play || state.action == DetailsMainAction.Resume)) {
            val play = state.play ?: return@LaunchedEffect
            model.stopWaiting()
            navigation.start(play)
        }
    }
    DetailsScreen(model, state, workId, serverOrigin, requestHeaders, focusMemory, navigation)
}

private const val HEAD = "head"
private const val EPISODES = "episodes"
private const val PEOPLE = "people"
private const val RELATED = "related"
private const val FALLBACK_MS = 1500L
private const val FOCUS_FRAMES = 10

private fun sectionOf(key: String) = when {
    key.startsWith("season:") || key.startsWith("episode:") -> EPISODES
    key.startsWith("person:") -> PEOPLE
    key.startsWith("related:") -> RELATED
    else -> HEAD
}

/**
 * The page opens at the top with the remote on the main button; scrolling is done here, section by section, and never by the
 * focused card alone. Where the remote was when the page was left is restored once, until the viewer presses a key.
 */
@OptIn(ExperimentalFoundationApi::class)
@Composable
private fun DetailsScreen(
    model: DetailsViewModel,
    state: DetailsState,
    workId: Long,
    serverOrigin: String,
    requestHeaders: Map<String, String>,
    focusMemory: TvFocusMemory,
    navigation: DetailsNavigation,
) {
    val memory = "details:$workId"
    var restoring by remember { mutableStateOf(focusMemory.recall(memory)) }
    val listState = rememberLazyListState()
    val sectionTop = with(LocalDensity.current) { DetailsDimens.SectionTop.roundToPx() }
    val buttons = remember { DetailsButtons() }
    val castFirst = remember { FocusRequester() }
    val scope = rememberCoroutineScope()
    var menu by remember { mutableStateOf<DetailsMenuRequest?>(null) }
    val head = state.head
    val seasons = state.seasons.orEmpty()
    val showEpisodes = head?.kind == DetailsKind.SERIES && seasons.isNotEmpty()
    val sections = buildList {
        add(HEAD)
        if (showEpisodes) add(EPISODES)
        if (state.people.isNotEmpty()) add(PEOPLE)
        if (state.related.isNotEmpty()) add(RELATED)
    }
    val currentSections by rememberUpdatedState(sections)
    val focusedSection = remember { mutableStateOf(HEAD) }
    LaunchedEffect(listState) {
        snapshotFlow { focusedSection.value }.drop(1).collectLatest { section ->
            val at = currentSections.indexOf(section).coerceAtLeast(0)
            listState.tvScrollTo(at, if (at > 0) -sectionTop else 0)
        }
    }
    val onFocused = remember(focusMemory) {
        { key: String ->
            focusMemory.remember(memory, key)
            focusedSection.value = sectionOf(key)
        }
    }

    val restoringRow = restoring?.let { sectionOf(it) != HEAD } == true
    LaunchedEffect(head != null) {
        if (head == null) return@LaunchedEffect
        if (restoringRow) {
            // The row takes the remote when its data is there; if it never is, the page falls back to the top.
            delay(FALLBACK_MS)
            if (restoring == null) return@LaunchedEffect
            restoring = null
        }
        val wanted = restoring?.let(buttons::byKey)
        repeat(FOCUS_FRAMES) {
            withFrameNanos { }
            val order = listOfNotNull(wanted, buttons.main, buttons.remember, buttons.cast)
            if (order.any { it.tryFocus() }) {
                restoring = null
                return@LaunchedEffect
            }
        }
    }
    val restoreSection = restoring?.let(::sectionOf)
    LaunchedEffect(restoreSection, sections.size) {
        val at = sections.indexOf(restoreSection)
        if (at > 0) listState.scrollToItem(at, -sectionTop)
    }

    fun closeMenu() {
        val back = menu?.back
        menu = null
        if (back != null) scope.launch {
            withFrameNanos { }
            runCatching { back.requestFocus() }
        }
    }

    val headActions = DetailsHeadActions(
        onMain = {
            when (state.action) {
                DetailsMainAction.Play, DetailsMainAction.Resume -> state.play?.let(navigation::start)
                DetailsMainAction.Request -> model.request()
                DetailsMainAction.LoadLanguage -> state.own?.offered?.firstOrNull()?.let(model::loadInLanguage)
                DetailsMainAction.Notify -> model.notifyWhenFound()
                DetailsMainAction.Requested, DetailsMainAction.Searching, DetailsMainAction.Downloading, DetailsMainAction.None -> Unit
            }
        },
        onLanguage = { bounds ->
            val chosen = requestLocale(state.locales, state.chosenLocale, state.languages)?.id
            menu = DetailsMenuRequest(state.locales.map { DetailsMenuLine(it.name, it.id == chosen) { model.chooseLocale(it.id) } }, bounds, buttons.language)
        },
        onRemember = model::toggleRemembered,
        // The pressed button goes away with the answer, so the remote moves to the main one first.
        onLoadLanguage = { code ->
            buttons.main.tryFocus()
            model.loadInLanguage(code)
        },
        onCancel = {
            buttons.main.tryFocus()
            model.cancelRequest()
        },
        onCast = {
            scope.launch {
                listState.tvScrollTo(currentSections.indexOf(PEOPLE).coerceAtLeast(0), -sectionTop)
                repeat(FOCUS_FRAMES) {
                    withFrameNanos { }
                    if (castFirst.tryFocus()) return@launch
                }
            }
        },
        onVersions = { bounds ->
            val playing = (state.play as? DetailsPlay.Movie)?.assetId
            menu = DetailsMenuRequest(
                state.editions.orEmpty().map { edition -> DetailsMenuLine(editionText(edition), edition.assetId == playing) { navigation.onPlay(edition.assetId, null) } },
                bounds, buttons.versions,
            )
        },
        onFocused = onFocused,
    )
    val episodeActions = DetailsEpisodeActions(
        onSeason = model::chooseSeason,
        onPlay = { episode -> episode.mediaAssetId?.let { navigation.onPlay(it, episode.id) } },
        onFocused = onFocused,
        onRestored = { restoring = null },
    )

    Box(
        Modifier.fillMaxSize().background(MaterialTheme.colorScheme.background).onPreviewKeyEvent { event ->
            if (event.type == KeyEventType.KeyDown) restoring = null
            false
        },
    ) {
        if (head != null) {
            CompositionLocalProvider(LocalBringIntoViewSpec provides NoAutomaticScroll) {
                LazyColumn(state = listState, modifier = Modifier.fillMaxSize(), contentPadding = PaddingValues(bottom = DetailsDimens.EndSpace)) {
                    item(key = HEAD, contentType = HEAD) {
                        DetailsHeadSection(state, head, buttons, headActions, serverOrigin, requestHeaders)
                    }
                    if (showEpisodes) item(key = EPISODES, contentType = EPISODES) {
                        Column(Modifier.padding(bottom = DetailsDimens.SectionGap)) {
                            DetailsEpisodesSection(state, seasons, restoring, serverOrigin, requestHeaders, episodeActions)
                        }
                    }
                    if (state.people.isNotEmpty()) item(key = PEOPLE, contentType = "row") {
                        Column(Modifier.padding(bottom = DetailsDimens.SectionGap)) {
                            DetailsPosterRow(
                                tvString(R.string.tv_credits_title), state.people.personEntries(), restoring, castFirst, serverOrigin, requestHeaders,
                                onRestored = { restoring = null }, onFocused = onFocused,
                                onOpen = { key -> key.removePrefix("person:").toLongOrNull()?.let(navigation.onOpenPerson) },
                            )
                        }
                    }
                    if (state.related.isNotEmpty()) item(key = RELATED, contentType = "row") {
                        Column(Modifier.padding(bottom = DetailsDimens.SectionGap)) {
                            DetailsPosterRow(
                                tvString(R.string.tv_details_related), state.related.relatedEntries(), restoring, null, serverOrigin, requestHeaders,
                                onRestored = { restoring = null }, onFocused = onFocused,
                                onOpen = { key -> key.removePrefix("related:").toLongOrNull()?.let(navigation.onOpenWork) },
                            )
                        }
                    }
                }
            }
        } else if (state.error != null) {
            DetailsMessage(state.error, model::retry)
        }
        menu?.let { DetailsMenu(it) { closeMenu() } }
    }
}

@Composable
private fun DetailsMessage(error: DetailsError, onRetry: () -> Unit) {
    val retry = remember { FocusRequester() }
    val canRetry = error == DetailsError.Unreachable
    LaunchedEffect(canRetry) {
        if (canRetry) repeat(FOCUS_FRAMES) {
            withFrameNanos { }
            if (retry.tryFocus()) return@LaunchedEffect
        }
    }
    Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
        Column(Modifier.width(HomeDimens.MessageWidth), horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(HomeDimens.MessageGap)) {
            Text(
                tvString(
                    when (error) {
                        DetailsError.NotAllowed -> R.string.tv_home_error_not_allowed
                        DetailsError.Unavailable -> R.string.tv_details_unavailable
                        else -> R.string.tv_details_error
                    },
                ),
                style = MaterialTheme.typography.bodyLarge, color = MaterialTheme.colorScheme.onSurfaceVariant, textAlign = TextAlign.Center,
            )
            if (canRetry) TvPill(tvString(R.string.tv_home_retry), onRetry, Modifier.focusRequester(retry), TvPillKind.Button)
        }
    }
}

/** "1080p · Deutsch · 4.2 GB" for a line of the versions menu. */
private fun editionText(edition: DetailsEdition): String = editionLine(
    edition.height, edition.audio.firstOrNull(), edition.sizeBytes,
)

internal fun editionLine(height: Int?, audio: String?, sizeBytes: Long): String {
    val language = audio?.let { code ->
        val short = de.juloc.jularr.tv.TvLanguage.code(code)
        java.util.Locale(short).getDisplayLanguage(TvTexts.locale).ifBlank { short }
    }
    val size = sizeBytes.takeIf { it > 0 }?.let { "%.1f GB".format(TvTexts.locale, it / BYTES_PER_GB) }
    return listOfNotNull(height?.let { "${it}p" }, language, size).joinToString(" · ").ifEmpty { "-" }
}

private const val BYTES_PER_GB = 1_000_000_000.0
