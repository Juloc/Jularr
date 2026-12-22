package de.juloc.jularr.phone.details

import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.repeatOnLifecycle
import de.juloc.jularr.core.app.details.DetailsRelated
import de.juloc.jularr.phone.session.CurrentAccount
import de.juloc.jularr.phone.session.MenuTitle

/** Connects a title's page with the account. */
@Composable
internal fun DetailsRoute(account: CurrentAccount, workId: Long, onBack: () -> Unit, onPerson: (Long, Int) -> Unit) {
    val model = remember(account, workId) { account.pages.details(workId) }
    val titles = account.titles
    val state by model.state.collectAsState()
    val remembered by titles.remembered.collectAsState()
    val owner = LocalLifecycleOwner.current
    LaunchedEffect(model, owner) {
        owner.lifecycle.repeatOnLifecycle(Lifecycle.State.STARTED) {
            model.onShown()
            model.requests.watch()
        }
    }
    DisposableEffect(model) { onDispose { model.stopWaiting() } }
    val callbacks = remember(model, titles, onBack, onPerson) {
        DetailsCallbacks(
            onBack = onBack,
            onRetry = model::retry,
            onPlay = { asset -> titles.play(workId, asset) },
            onRequest = model::request,
            onLoadLanguage = model::loadInLanguage,
            onNotify = model::notifyWhenFound,
            onCancel = model::cancelRequest,
            onRemember = { titles.toggleRemembered(workId) },
            onSeason = model::chooseSeason,
            onLocale = model::chooseLocale,
            onPerson = onPerson,
            onRelatedPlay = { related: DetailsRelated ->
                if (related.available) titles.play(related.workId) else titles.openDetails(related.workId)
            },
            onRelatedDetails = { titles.openDetails(it.workId) },
            onRelatedMenu = {
                titles.openMenu(MenuTitle(it.workId, it.title, null, it.imageUrl, wide = false, playable = it.available))
            },
        )
    }
    DetailsScreen(state, remembered[workId] ?: state.head?.remembered == true, callbacks)
}
