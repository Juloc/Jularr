package de.juloc.jularr.phone.nav

import androidx.activity.compose.BackHandler
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.Saver
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.saveable.rememberSaveableStateHolder
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import de.juloc.jularr.core.app.session.avatarLetter
import de.juloc.jularr.phone.home.HomeScreen
import de.juloc.jularr.phone.library.LibraryScreen
import de.juloc.jularr.phone.search.SearchScreen
import de.juloc.jularr.phone.session.CurrentAccount
import de.juloc.jularr.phone.settings.SettingsScreen
import de.juloc.jularr.phone.watchlist.WatchlistScreen

private val NavSaver = Saver<NavState, ArrayList<String>>(
    save = { ArrayList(it.save()) },
    restore = { NavState.restore(it) },
)

/** The four tabs with their pages; a page above a tab covers the tab bar. */
@Composable
internal fun Shell(account: CurrentAccount, onSwitchAccount: () -> Unit, onSignOut: () -> Unit) {
    var nav by rememberSaveable(stateSaver = NavSaver) { mutableStateOf(NavState()) }
    val pages = rememberSaveableStateHolder()
    fun back() {
        val next = nav.back() ?: return
        if (nav.top != null) pages.removeState(nav.pageKey)
        nav = next
    }
    BackHandler(enabled = nav.back() != null, onBack = ::back)

    Column(Modifier.fillMaxSize()) {
        Box(Modifier.weight(1f).fillMaxWidth()) {
            pages.SaveableStateProvider(nav.pageKey) {
                when (nav.top) {
                    Route.Settings -> SettingsScreen(account, ::back, onSwitchAccount, onSignOut)
                    null -> when (nav.tab) {
                        Tab.HOME -> HomeScreen(avatarLetter(account.name), account.colorIndex) { nav = nav.push(Route.Settings) }
                        Tab.SEARCH -> SearchScreen()
                        Tab.LIBRARY -> LibraryScreen()
                        Tab.WATCHLIST -> WatchlistScreen()
                    }
                }
            }
        }
        if (nav.top == null) TabBar(nav.tab) { nav = nav.select(it) }
    }
}
