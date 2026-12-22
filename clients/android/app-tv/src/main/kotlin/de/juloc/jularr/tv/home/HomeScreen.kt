package de.juloc.jularr.tv.home

import de.juloc.jularr.tv.tryFocus
import de.juloc.jularr.tv.tvScrollTo
import androidx.activity.compose.BackHandler
import androidx.activity.compose.ReportDrawnWhen
import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.background
import androidx.compose.foundation.gestures.BringIntoViewSpec
import androidx.compose.foundation.gestures.LocalBringIntoViewSpec
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.SideEffect
import androidx.compose.runtime.derivedStateOf
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.runtime.snapshotFlow
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.layout.onGloballyPositioned
import androidx.compose.ui.layout.positionInRoot
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.focus.focusRestorer
import androidx.compose.ui.input.key.KeyEventType
import androidx.compose.ui.input.key.onPreviewKeyEvent
import androidx.compose.ui.input.key.type
import androidx.compose.ui.text.style.TextAlign
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleEventObserver
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.tv.material3.Button
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.Text
import de.juloc.jularr.tv.R
import de.juloc.jularr.tv.TvContentFilter
import de.juloc.jularr.tv.TvFocusMemory
import de.juloc.jularr.tv.TvUpdateHint
import de.juloc.jularr.tv.tvString
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.drop
import kotlinx.coroutines.launch
import kotlinx.coroutines.delay
import de.juloc.jularr.tv.request.TvReadyToast
import androidx.lifecycle.repeatOnLifecycle
import androidx.compose.ui.unit.dp
import androidx.compose.foundation.layout.padding

private const val FIRST_FOCUS_FRAMES = 10
private const val FOCUS_MEMORY_KEY = "home"
private const val MEMORY_SEPARATOR = '|'
private const val HERO_ITEM = 0
private const val READY_TOAST_MS = 6_000L
private val READY_TOP = 22.dp
private val READY_END = 28.dp
private const val FIRST_ROW_ITEM = 1

/** Collects Home's state for as long as it is on screen and hands the stateless [HomeScreen] what it needs. */
@Composable
internal fun HomeRoute(
    viewModel: HomeViewModel,
    serverOrigin: String,
    requestHeaders: Map<String, String>,
    focusMemory: TvFocusMemory,
    notice: String?,
    updateHint: TvUpdateHint?,
    onOpenUpdate: () -> Unit,
    onOpen: (HomeTarget) -> Unit,
    onPlay: (Long) -> Unit,
    onLoad: (workId: Long, andPlay: Boolean) -> Unit,
) {
    val state by viewModel.state.collectAsStateWithLifecycle()
    LaunchedEffect(viewModel) { viewModel.onShown() }
    val owner = LocalLifecycleOwner.current
    var ready by remember { mutableStateOf<HomeCard?>(null) }
    viewModel.requests?.let { requests ->
        LaunchedEffect(requests, owner) { owner.lifecycle.repeatOnLifecycle(Lifecycle.State.STARTED) { requests.watch() } }
        LaunchedEffect(requests) {
            requests.ready.collectLatest {
                ready = it
                delay(READY_TOAST_MS)
                ready = null
            }
        }
    }
    Box(Modifier.fillMaxSize()) {
    HomeScreen(
        state = state,
        serverOrigin = serverOrigin,
        requestHeaders = requestHeaders,
        focusMemory = focusMemory,
        notice = notice,
        updateHint = updateHint,
        onOpenUpdate = onOpenUpdate,
        onFilter = viewModel::setFilter,
        onLoadMore = viewModel::loadMore,
        onRetry = viewModel::retry,
        onRemember = viewModel::toggleRemembered,
        onKnowRemembered = viewModel::loadRemembered,
        onHideContinue = viewModel::hideContinue,
        onOpen = onOpen,
        onPlay = onPlay,
        onLoad = onLoad,
    )
    ready?.let { card ->
        TvReadyToast(card, serverOrigin, requestHeaders, Modifier.align(Alignment.TopEnd).padding(top = READY_TOP, end = READY_END))
    }
    }
}

/** Whether the viewer has pressed a key yet, and where the remote starts. */
private class HomeFocus(var userMoved: Boolean) {
    val start = FocusRequester()
}

/** Vertical scrolling is done by [HomeScreen] itself, row by row; the focused card alone never moves the list. */
@OptIn(ExperimentalFoundationApi::class)
internal val NoAutomaticScroll = object : BringIntoViewSpec {
    override fun calculateScrollDistance(offset: Float, size: Float, containerSize: Float): Float = 0f
}

/**
 * Home works like a streaming service: the hero (filters and the recommended title) is the first item of one list,
 * rows of cards follow, and the remote starts on the hero's first button. Until the viewer presses a key the list stays
 * at the top, whatever arrives later; after that, late rows never move what they look at.
 */
@OptIn(ExperimentalFoundationApi::class)
@Composable
internal fun HomeScreen(
    state: HomeUiState,
    serverOrigin: String,
    requestHeaders: Map<String, String>,
    focusMemory: TvFocusMemory,
    notice: String?,
    updateHint: TvUpdateHint?,
    onOpenUpdate: () -> Unit,
    onFilter: (TvContentFilter) -> Unit,
    onLoadMore: () -> Unit,
    onRetry: () -> Unit,
    onRemember: (Long) -> Unit,
    onKnowRemembered: (Long) -> Unit,
    onHideContinue: (Long) -> Unit,
    onOpen: (HomeTarget) -> Unit,
    onPlay: (Long) -> Unit,
    onLoad: (workId: Long, andPlay: Boolean) -> Unit = { _, _ -> },
) {
    val rows = state.rows
    val heroes = state.heroes
    val heroState = remember { HomeHeroState() }
    // Where the remote was when Home was left; forgotten with the first key, so a later filter never jumps back to it.
    var restoring by remember { mutableStateOf(focusMemory.recall(FOCUS_MEMORY_KEY)) }
    val restoringRow = restoring?.substringBefore(MEMORY_SEPARATOR)
    val restoringCard = restoring?.substringAfter(MEMORY_SEPARATOR)
    val focus = remember { HomeFocus(userMoved = restoring != null) }
    val listState = rememberLazyListState()
    val scope = rememberCoroutineScope()
    val restoreRow = rows.indexOfFirst { it.key == restoringRow }
    val hasContent = rows.isNotEmpty() || heroes.isNotEmpty()
    val failed = state.error == HomeError.Unreachable || state.error == HomeError.NotAllowed

    ReportDrawnWhen { listState.layoutInfo.visibleItemsInfo.any { it.index > HERO_ITEM } || (!hasContent && !state.loading) }

    val focusedItem = remember { mutableIntStateOf(HERO_ITEM) }
    LaunchedEffect(listState) {
        // The latest focus wins, and a scroll another one interrupts ends alone instead of ending the collection.
        snapshotFlow { focusedItem.intValue }.drop(1).collectLatest { item ->
            if (focus.userMoved) listState.tvScrollTo(if (item <= FIRST_ROW_ITEM) 0 else item)
        }
    }
    // The hero turns only while it is on screen and the app is in front.
    val heroVisible by remember { derivedStateOf { listState.firstVisibleItemIndex == HERO_ITEM } }
    val turning = heroVisible && rememberInFront()
    val scrolledDown by remember { derivedStateOf { listState.firstVisibleItemIndex > 0 || listState.firstVisibleItemScrollOffset > 0 } }
    BackHandler(enabled = scrolledDown) {
        scope.launch {
            listState.scrollToItem(0)
            focusedItem.intValue = HERO_ITEM
            focus.requestStart()
        }
    }

    SideEffect { if (!focus.userMoved && restoreRow < 0) listState.requestScrollToItem(0) }
    LaunchedEffect(restoreRow) {
        if (restoreRow >= 0) listState.scrollToItem((restoreRow + FIRST_ROW_ITEM).let { if (it <= FIRST_ROW_ITEM) 0 else it })
    }

    val startKey = heroes.firstOrNull()?.key ?: if (failed && !hasContent) "retry" else rows.firstOrNull()?.cards?.firstOrNull()?.key
    LaunchedEffect(startKey) {
        if (startKey != null && !focus.userMoved) focus.requestStart()
    }

    val onCardFocused = remember(focusMemory) {
        { item: Int, rowKey: String, card: HomeCard ->
            focusMemory.remember(FOCUS_MEMORY_KEY, "$rowKey$MEMORY_SEPARATOR${card.key}")
            focusedItem.intValue = item
        }
    }
    val onHeroFocused = remember { { focusedItem.intValue = HERO_ITEM } }
    val actions = remember(onOpen, onPlay, onRemember) {
        HomeHeroActions(
            onPlay = { card -> (card.target as? HomeTarget.Work)?.let { onPlay(it.workId) } },
            onDetails = { card -> onOpen(card.target) },
            onRemember = { card -> (card.target as? HomeTarget.Work)?.let { onRemember(it.workId) } },
        )
    }

    val currentRows by rememberUpdatedState(rows)
    val removeCard = remember(onHideContinue) {
        { card: HomeCard ->
            // The remote moves to the neighbour before the card goes; with none left it returns to the top.
            val row = currentRows.firstOrNull { card in it.cards }
            val at = row?.cards?.indexOf(card) ?: -1
            val neighbour = row?.cards?.let { it.getOrNull(at + 1) ?: it.getOrNull(at - 1) }
            if (neighbour != null) restoring = "${row.key}$MEMORY_SEPARATOR${neighbour.key}" else scope.launch { focus.requestStart() }
            card.target.workId()?.let(onHideContinue)
            Unit
        }
    }
    val menu = rememberHomeMenu(onOpen, onPlay, onRemember, onKnowRemembered, removeCard, onLoad)

    val quietLine = notice ?: when {
        !hasContent -> null
        state.error == HomeError.NotAllowed -> tvString(R.string.tv_home_error_not_allowed)
        state.error == HomeError.Unreachable -> tvString(R.string.tv_home_error_unreachable_stale)
        else -> null
    }
    val message: (@Composable BoxScope.() -> Unit)? = when {
        hasContent || state.loading -> null
        state.error == HomeError.Unreachable -> {
            { HomeMessage(tvString(R.string.tv_home_error_unreachable), onRetry, focus.start) }
        }
        state.error == HomeError.NotAllowed -> {
            { HomeMessage(tvString(R.string.tv_home_error_not_allowed), null, null) }
        }
        else -> {
            { HomeMessage(tvString(if (state.libraryEmpty) R.string.tv_home_empty else R.string.tv_home_no_media_of_type), null, null) }
        }
    }

    Box(
        Modifier.fillMaxSize().background(MaterialTheme.colorScheme.background)
            .onGloballyPositioned { menu.pageOrigin = it.positionInRoot() }
            .onPreviewKeyEvent { event ->
                if (event.type == KeyEventType.KeyDown) {
                    heroState.keyPressed()
                    focus.userMoved = true
                    restoring = null
                }
                false
            }
            .focusRestorer(),
    ) {
        CompositionLocalProvider(LocalBringIntoViewSpec provides NoAutomaticScroll) {
            LazyColumn(
                state = listState,
                modifier = Modifier.fillMaxSize(),
                contentPadding = PaddingValues(top = HomeDimens.EdgeTop, bottom = HomeDimens.EdgeBottom),
            ) {
                item(key = "hero", contentType = "hero") {
                    HomeHeroSection(
                        heroes = heroes,
                        remembered = state.remembered,
                        canRemember = state.canRemember,
                        filter = state.filter,
                        quietLine = quietLine,
                        updateHint = updateHint,
                        serverOrigin = serverOrigin,
                        requestHeaders = requestHeaders,
                        firstButton = focus.start.takeIf { heroes.isNotEmpty() },
                        actions = actions,
                        state = heroState,
                        turning = turning && menu.current == null,
                        onFilter = onFilter,
                        onOpenUpdate = onOpenUpdate,
                        onFocused = onHeroFocused,
                        message = message,
                    )
                }
                itemsIndexed(rows, key = { _, row -> row.key }, contentType = { _, row -> row.style }) { index, row ->
                    HomeCardRow(
                        row = row,
                        rowItem = index + FIRST_ROW_ITEM,
                        restoringCard = restoringCard.takeIf { index == restoreRow },
                        startFocus = focus.start.takeIf { index == 0 && heroes.isEmpty() },
                        upFocus = focus.start.takeIf { index == 0 && heroes.isNotEmpty() },
                        serverOrigin = serverOrigin,
                        requestHeaders = requestHeaders,
                        onLoadMore = onLoadMore.takeIf { row.paged && state.canLoadMore },
                        onFocused = onCardFocused,
                        onOpen = onOpen,
                        heldKey = menu.current?.card?.key,
                        onMenu = menu::open,
                    )
                }
            }
        }
        menu.current?.let { request ->
            HomeCardMenu(request, request.card.target.workId()?.let { state.remembered[it] }, state.canRemember, menu.actions, state.canRequest)
        }
    }
}

private suspend fun HomeFocus.requestStart() {
    repeat(FIRST_FOCUS_FRAMES) {
        withFrameNanos { }
        if (start.tryFocus()) return
    }
}

/** A quiet centred line, with a "Try again" button that has the remote when there is something to retry. */
@Composable
private fun BoxScope.HomeMessage(text: String, onRetry: (() -> Unit)?, retryFocus: FocusRequester?) {
    Column(
        Modifier.align(Alignment.Center).width(HomeDimens.MessageWidth),
        horizontalAlignment = Alignment.CenterHorizontally,
        verticalArrangement = Arrangement.spacedBy(HomeDimens.MessageGap),
    ) {
        Text(text, style = MaterialTheme.typography.bodyLarge, color = MaterialTheme.colorScheme.onSurfaceVariant, textAlign = TextAlign.Center, modifier = Modifier.fillMaxWidth())
        if (onRetry != null) {
            Button(onClick = onRetry, modifier = if (retryFocus != null) Modifier.focusRequester(retryFocus) else Modifier) {
                Text(tvString(R.string.tv_home_retry))
            }
        }
    }
}

/** Whether the app is in front; the hero does not turn behind another screen or with the TV off. */
@Composable
private fun rememberInFront(): Boolean {
    val owner = LocalLifecycleOwner.current
    var front by remember(owner) { mutableStateOf(owner.lifecycle.currentState.isAtLeast(Lifecycle.State.RESUMED)) }
    DisposableEffect(owner) {
        val observer = LifecycleEventObserver { _, _ -> front = owner.lifecycle.currentState.isAtLeast(Lifecycle.State.RESUMED) }
        owner.lifecycle.addObserver(observer)
        onDispose { owner.lifecycle.removeObserver(observer) }
    }
    return front
}
