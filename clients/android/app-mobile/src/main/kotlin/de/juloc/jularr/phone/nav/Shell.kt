package de.juloc.jularr.phone.nav

import androidx.activity.compose.BackHandler
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.Saver
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.saveable.rememberSaveableStateHolder
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.repeatOnLifecycle
import de.juloc.jularr.core.app.session.avatarLetter
import de.juloc.jularr.phone.details.DetailsRoute
import de.juloc.jularr.phone.home.HomeGate
import de.juloc.jularr.phone.person.PersonRoute
import de.juloc.jularr.phone.remote.RemoteBar
import de.juloc.jularr.phone.remote.RemoteOverlay
import de.juloc.jularr.phone.grid.PageGate
import de.juloc.jularr.phone.library.LibraryRoute
import de.juloc.jularr.phone.search.SearchRoute
import de.juloc.jularr.phone.session.CurrentAccount
import de.juloc.jularr.phone.settings.SettingsScreen
import de.juloc.jularr.phone.settings.SettingsSectionPage
import de.juloc.jularr.phone.watchlist.WatchlistRoute

private val NavSaver = Saver<NavState, ArrayList<String>>(
    save = { ArrayList(it.save()) },
    restore = { NavState.restore(it) },
)

/** The four tabs with their pages; a page above a tab covers the tab bar. */
@Composable
internal fun Shell(account: CurrentAccount, onSwitchAccount: () -> Unit, onSignOut: () -> Unit, onReload: () -> Unit) {
    var nav by rememberSaveable(stateSaver = NavSaver) { mutableStateOf(NavState()) }
    val pages = rememberSaveableStateHolder()
    // True from a second tap on the search tab until the field has taken the keyboard.
    var focusSearch by remember { mutableStateOf(false) }
    fun back() {
        val next = nav.back() ?: return
        if (nav.top != null) pages.removeState(nav.pageKey)
        nav = next
    }
    BackHandler(enabled = nav.back() != null, onBack = ::back)
    // The TVs are only asked while the app is in front.
    val owner = LocalLifecycleOwner.current
    LaunchedEffect(account, owner) {
        owner.lifecycle.repeatOnLifecycle(Lifecycle.State.STARTED) { account.remote.runWhileShown() }
    }

    Column(Modifier.fillMaxSize()) {
        Box(Modifier.weight(1f).fillMaxWidth()) {
            pages.SaveableStateProvider(nav.pageKey) {
                when (val top = nav.top) {
                    Route.Settings -> SettingsScreen(
                        account, ::back, { nav = nav.push(Route.Section(it)) }, onSwitchAccount, onSignOut,
                    )
                    is Route.Section -> SettingsSectionPage(
                        account, top.section, ::back, { nav = nav.push(Route.Section(it)) },
                        { nav = nav.push(Route.Details(it)) }, onSignOut,
                    )
                    is Route.Details -> {
                        DetailsRoute(account, top.workId, ::back) { id, role -> nav = nav.push(Route.Person(id, role)) }
                    }
                    is Route.Person -> {
                        PersonRoute(account, top.personId, top.roleId, ::back)
                    }
                    null -> when (nav.tab) {
                        Tab.HOME -> HomeGate(
                            account, avatarLetter(account.name), onReload,
                            onAccount = { nav = nav.push(Route.Settings) },
                            onSearch = { nav = nav.select(Tab.SEARCH) },
                        )
                        Tab.SEARCH -> PageGate(account, onReload) {
                            SearchRoute(account, focusSearch) { focusSearch = false }
                        }
                        Tab.LIBRARY -> PageGate(account, onReload) { LibraryRoute(account) }
                        Tab.WATCHLIST -> PageGate(account, onReload) { WatchlistRoute(account) }
                    }
                }
            }
        }
        if (nav.top == null) {
            RemoteBar(account.remote)
            TabBar(nav.tab) {
                if (it == Tab.SEARCH && nav.tab == Tab.SEARCH) focusSearch = true
                nav = nav.select(it)
            }
        }
    }
    RemoteOverlay(account)
    TitleOverlays(account) {
        // Details are on the phone: the remote makes room for them.
        account.remote.closePage()
        nav = nav.push(Route.Details(it))
    }
}
