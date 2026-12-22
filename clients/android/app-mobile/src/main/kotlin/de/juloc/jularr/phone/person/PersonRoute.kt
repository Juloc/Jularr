package de.juloc.jularr.phone.person

import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import de.juloc.jularr.core.app.person.PersonRole
import de.juloc.jularr.phone.session.CurrentAccount
import de.juloc.jularr.phone.session.MenuTitle

@Composable
internal fun PersonRoute(account: CurrentAccount, personId: Long, roleId: Int, onBack: () -> Unit) {
    val model = remember(account, personId) { account.pages.person(personId) }
    val titles = account.titles
    val state by model.state.collectAsState()
    val callbacks = remember(model, titles, onBack) {
        PersonCallbacks(
            onBack = onBack,
            onRetry = model::load,
            onPlay = { titles.play(it.workId) },
            onDetails = { titles.openDetails(it.workId) },
            onMenu = { titles.openMenu(MenuTitle(it.workId, it.title, null, it.imageUrl, wide = false, playable = it.available)) },
        )
    }
    PersonScreen(state, PersonRole.of(roleId), callbacks)
}
