package de.juloc.jularr.tv.home

import androidx.activity.compose.BackHandler
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.focusGroup
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Bookmark
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.outlined.BookmarkBorder
import androidx.compose.material.icons.outlined.Close
import androidx.compose.material.icons.outlined.Download
import androidx.compose.material.icons.outlined.Info
import androidx.compose.runtime.Composable
import androidx.compose.ui.ExperimentalComposeUiApi
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.Stable
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.withFrameNanos
import kotlinx.coroutines.launch
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusProperties
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Rect
import androidx.compose.ui.graphics.ClipOp
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.drawscope.clipPath
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.input.key.Key
import androidx.compose.ui.input.key.KeyEventType
import androidx.compose.ui.input.key.key
import androidx.compose.ui.input.key.onPreviewKeyEvent
import androidx.compose.ui.input.key.type
import androidx.compose.ui.platform.LocalDensity
import de.juloc.jularr.tv.TvCardMark
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.dp
import androidx.tv.material3.MaterialTheme
import de.juloc.jularr.tv.R
import de.juloc.jularr.tv.TvCardSize
import de.juloc.jularr.tv.TvPill
import de.juloc.jularr.tv.TvPillKind
import de.juloc.jularr.tv.grid.FAVORITES_PAGE
import de.juloc.jularr.tv.tvString
import kotlin.math.roundToInt

/** A long press on a card: which one, where it is on screen, and the requester that gives the remote back to it. */
internal class HomeMenuRequest(val card: HomeCard, val rowKey: String, val bounds: Rect, val back: FocusRequester)

private val MenuWidth = 250.dp
private val MenuGap = 17.dp
private val MenuPadding = 7.dp
private val MenuLineGap = 2.dp
private val MenuLineHeight = 36.dp
private val MenuCorner = 14.dp
private val ScreenMargin = 8.dp
private const val SCRIM = 0.65f
private const val CONTINUE_ROW = "v1-continue"

/** What the menu of a card can do; the screen answers each. */
internal data class HomeMenuActions(
    val onPlay: (HomeCard) -> Unit,
    val onDetails: (HomeCard) -> Unit,
    val onRemember: (HomeCard) -> Unit,
    val onRemove: (HomeCard) -> Unit,
    val onClose: () -> Unit,
    val onLoad: (HomeCard, andPlay: Boolean) -> Unit,
)

/**
 * The menu of a card, beside it: the page dims except for the card, the first line has the remote, BACK closes. The key that
 * opened it is still held when it appears, so lines ignore keys until a fresh press starts.
 */
@OptIn(ExperimentalComposeUiApi::class)
@Composable
internal fun HomeCardMenu(
    request: HomeMenuRequest, remembered: Boolean?, canRemember: Boolean, actions: HomeMenuActions, canRequest: Boolean = false,
) {
    val card = request.card
    val resume = card.target is HomeTarget.Resume
    val first = remember { FocusRequester() }
    var armed by remember { mutableStateOf(false) }
    val lines = buildList<MenuLine> {
        val missing = canRequest && !card.inLibrary && card.mark == TvCardMark.Download && card.target is HomeTarget.Work
        if (missing) {
            add(MenuLine(tvString(R.string.tv_home_menu_load_play), Icons.Outlined.Download) { actions.onLoad(card, true) })
            add(MenuLine(tvString(R.string.tv_home_menu_load), Icons.Outlined.Download) { actions.onLoad(card, false) })
        } else if (card.inLibrary || card.request == null) {
            // A title that is still on its way has nothing to play.
            add(MenuLine(tvString(if (resume) R.string.tv_home_menu_continue else R.string.tv_home_hero_play), Icons.Filled.PlayArrow) { actions.onPlay(card) })
        }
        add(MenuLine(tvString(R.string.tv_home_hero_details), Icons.Outlined.Info) { actions.onDetails(card) })
        if (canRemember && card.target.workId() != null) {
            val done = remembered == true
            // On the Favorites page a remembered title is removed; elsewhere the line shows that it is remembered.
            val removes = done && request.rowKey == FAVORITES_PAGE
            add(
                MenuLine(
                    tvString(
                        when {
                            removes -> R.string.tv_favorites_remove
                            done -> R.string.tv_home_hero_remembered
                            else -> R.string.tv_home_hero_remember
                        },
                    ),
                    when {
                        removes -> Icons.Outlined.Close
                        done -> Icons.Filled.Bookmark
                        else -> Icons.Outlined.BookmarkBorder
                    },
                ) { actions.onRemember(card) },
            )
        }
        if (request.rowKey == CONTINUE_ROW) add(MenuLine(tvString(R.string.tv_home_menu_remove), Icons.Outlined.Close) { actions.onRemove(card) })
    }
    BackHandler { actions.onClose() }
    LaunchedEffect(Unit) { runCatching { first.requestFocus() } }
    val scheme = MaterialTheme.colorScheme
    val density = LocalDensity.current
    BoxWithConstraints(Modifier.fillMaxSize()) {
        Canvas(Modifier.fillMaxSize()) {
            val hole = Path().apply { addRoundRect(androidx.compose.ui.geometry.RoundRect(request.bounds, CornerRadius(TvCardSize.Corner.toPx() * 1.07f))) }
            clipPath(hole, ClipOp.Difference) { drawRect(scheme.background.copy(alpha = SCRIM)) }
        }
        val menuHeight = MenuLineHeight * lines.size + MenuLineGap * (lines.size - 1) + MenuPadding * 2
        val (x, y) = with(density) {
            val box = request.bounds
            val room = maxWidth - MenuWidth - ScreenMargin
            val right = (box.right.toDp() + MenuGap)
            val left = box.left.toDp() - MenuGap - MenuWidth
            val atX = when {
                right <= room -> right
                left >= ScreenMargin -> left
                else -> room
            }
            val atY = box.top.toDp().coerceIn(ScreenMargin, maxHeight - menuHeight - ScreenMargin)
            atX to atY
        }
        Column(
            Modifier
                .offset { IntOffset(x.roundToPx(), y.roundToPx()) }
                .width(MenuWidth)
                .clip(RoundedCornerShape(MenuCorner))
                .background(scheme.surfaceVariant)
                .padding(MenuPadding)
                .focusProperties { exit = { FocusRequester.Cancel } }
                .focusGroup()
                .onPreviewKeyEvent { event ->
                    when {
                        event.key !in SELECT_KEYS -> false
                        event.type == KeyEventType.KeyDown -> if (event.nativeKeyEvent.repeatCount == 0) { armed = true; false } else true
                        event.type == KeyEventType.KeyUp -> !armed
                        else -> false
                    }
                },
            verticalArrangement = Arrangement.spacedBy(MenuLineGap),
        ) {
            lines.forEachIndexed { index, line ->
                TvPill(line.text, line.onClick, Modifier.fillMaxWidth().then(if (index == 0) Modifier.focusRequester(first) else Modifier), TvPillKind.MenuLine, icon = line.icon)
            }
        }
    }
}

private class MenuLine(val text: String, val icon: ImageVector, val onClick: () -> Unit)

private val SELECT_KEYS = setOf(Key.DirectionCenter, Key.Enter, Key.NumPadEnter)

internal fun HomeTarget.workId(): Long? = when (this) {
    is HomeTarget.Work -> workId
    is HomeTarget.Resume -> workId
}

/** The open menu, if any, and what its lines do; shared by the screen so cards only need to say "open this one". */
@Stable
internal class HomeMenuState(val actions: HomeMenuActions, private val know: (Long) -> Unit) {
    var current by mutableStateOf<HomeMenuRequest?>(null)

    /** Where the page begins on the screen: right of the side menu. Cards report their place on the whole screen. */
    var pageOrigin = Offset.Zero

    fun open(request: HomeMenuRequest) {
        current = HomeMenuRequest(request.card, request.rowKey, request.bounds.translate(-pageOrigin), request.back)
        request.card.target.workId()?.let(know)
    }
}

@Composable
internal fun rememberHomeMenu(
    onOpen: (HomeTarget) -> Unit,
    onPlay: (Long) -> Unit,
    onRemember: (Long) -> Unit,
    onKnowRemembered: (Long) -> Unit,
    onHideContinue: (HomeCard) -> Unit,
    onLoad: (workId: Long, andPlay: Boolean) -> Unit = { _, _ -> },
): HomeMenuState {
    val scope = rememberCoroutineScope()
    val holder = remember { arrayOfNulls<HomeMenuState>(1) }
    fun close(giveBack: Boolean) {
        val request = holder[0]?.current ?: return
        holder[0]?.current = null
        if (giveBack) scope.launch {
            withFrameNanos { }
            runCatching { request.back.requestFocus() }
        }
    }
    return remember(onOpen, onPlay, onRemember, onKnowRemembered, onHideContinue, onLoad) {
        HomeMenuState(
            HomeMenuActions(
                onPlay = { card ->
                    close(false)
                    when (val target = card.target) {
                        is HomeTarget.Work -> onPlay(target.workId)
                        is HomeTarget.Resume -> onOpen(target)
                    }
                },
                onDetails = { card ->
                    close(false)
                    card.target.workId()?.let { onOpen(HomeTarget.Work(it)) }
                },
                onRemember = { card -> card.target.workId()?.let(onRemember) },
                onRemove = { card ->
                    close(false)
                    onHideContinue(card)
                },
                onClose = { close(true) },
                onLoad = { card, andPlay ->
                    close(!andPlay)
                    card.target.workId()?.let { onLoad(it, andPlay) }
                },
            ),
            onKnowRemembered,
        ).also { holder[0] = it }
    }
}
