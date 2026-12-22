package de.juloc.jularr.phone.home

import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.pulltorefresh.PullToRefreshBox
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import de.juloc.jularr.R
import de.juloc.jularr.core.app.home.HomeCard
import de.juloc.jularr.core.app.media.ContentFilter
import de.juloc.jularr.phone.ui.MessageState
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.PictureUnderStatusBar
import de.juloc.jularr.phone.ui.StatusScrim
import de.juloc.jularr.phone.ui.ToastLine
import de.juloc.jularr.phone.ui.phoneString
import de.juloc.jularr.phone.ui.rememberScrolled

/** Everything Home can ask for; a card is named by its row's key so the menu knows where it came from. */
internal class HomeCallbacks(
    val onFilter: (ContentFilter) -> Unit,
    val onAccount: () -> Unit,
    val onSearch: () -> Unit,
    val onRetry: () -> Unit,
    val onRefresh: () -> Unit,
    val onMore: () -> Unit,
    val onPlay: (HomeCard) -> Unit,
    val onDetails: (HomeCard) -> Unit,
    val onMenu: (HomeCard, rowKey: String, subtitle: String?) -> Unit,
    val onRemember: (HomeCard) -> Unit,
    val onHeroShown: (HomeCard) -> Unit,
)

/** The account circle of the pills' line. */
internal data class HomeAccount(val letter: String, val colorIndex: Int)

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun HomeScreen(
    state: HomeUiState,
    account: HomeAccount,
    remembered: Map<Long, Boolean>,
    canRemember: Boolean,
    callbacks: HomeCallbacks,
) {
    val empty = state.rows.isEmpty() && state.heroes.isEmpty()
    val list = rememberLazyListState()
    val scrolled = rememberScrolled(list)
    Box(Modifier.fillMaxSize()) {
        when {
            empty && state.loading && !state.refreshing -> HomeSkeleton()
            empty && state.offline -> MessageState(
                phoneString(R.string.mobile_state_offline), icon = PhoneIcons.Offline,
                action = phoneString(R.string.mobile_state_retry), onAction = callbacks.onRetry,
            )
            else -> PullToRefreshBox(state.refreshing, callbacks.onRefresh, Modifier.fillMaxSize()) {
                PictureUnderStatusBar(state.heroes.isNotEmpty() && !scrolled)
                LazyColumn(Modifier.fillMaxSize(), list, contentPadding = PaddingValues(bottom = 16.dp)) {
                    if (state.heroes.isNotEmpty()) {
                        item(key = "hero", contentType = "hero") {
                            HomeHero(state.heroes, state.filter, account, remembered, canRemember, callbacks)
                        }
                    } else {
                        item(key = "pills") { HomePills(state.filter, account, callbacks, Modifier.statusBarsPadding()) }
                    }
                    if (empty) {
                        item(key = "empty") {
                            MessageState(
                                phoneString(R.string.mobile_home_empty_title), Modifier.fillParentMaxHeight(0.8f),
                                icon = PhoneIcons.Library, text = phoneString(R.string.mobile_home_empty_text),
                                action = phoneString(R.string.mobile_home_empty_action), onAction = callbacks.onSearch,
                            )
                        }
                    }
                    items(state.rows, key = { it.key }, contentType = { it.style }) { HomeRowView(it, callbacks) }
                }
            }
        }
        StatusScrim(scrolled)
        if (state.offline && !empty) {
            ToastLine(
                phoneString(R.string.mobile_state_offline), Modifier.align(Alignment.BottomCenter),
                icon = PhoneIcons.Offline, action = phoneString(R.string.mobile_home_retry), onAction = callbacks.onRetry,
            )
        }
    }
}
