package de.juloc.jularr.phone.nav

import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import de.juloc.jularr.R
import de.juloc.jularr.phone.player.PlayRequest
import de.juloc.jularr.phone.player.PlayerLauncher
import de.juloc.jularr.phone.session.CurrentAccount
import de.juloc.jularr.phone.session.TitleEvent
import de.juloc.jularr.phone.ui.CardMenuSheet
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.ToastLine
import de.juloc.jularr.phone.ui.phoneString

/** What lies over every page: the card menu, the line that says how an action went, and the way into the player and details. */
@Composable
internal fun TitleOverlays(account: CurrentAccount, onDetails: (Long) -> Unit) {
    val titles = account.titles
    val context = LocalContext.current
    val details by rememberUpdatedState(onDetails)
    LaunchedEffect(titles) {
        titles.events.collect { event ->
            when (event) {
                is TitleEvent.Play -> PlayerLauncher.play(context, PlayRequest(event.assetId, event.workId))
                is TitleEvent.Details -> details(event.workId)
            }
        }
    }
    val menu = titles.menu
    if (menu != null) {
        val remembered by titles.remembered.collectAsState()
        val loadable = titles.loadable
        CardMenuSheet(
            title = menu,
            remembered = remembered[menu.workId],
            canRemember = account.rights.canRemember,
            onDismiss = titles::closeMenu,
            onPlay = { titles.play(menu.workId, menu.assetId) },
            onDetails = { titles.openDetails(menu.workId) },
            onRemember = { titles.toggleRemembered(menu.workId) },
            onLoad = loadable?.let { { titles.load(it) } },
        )
    }
    if (titles.failed || titles.asked) {
        Box(Modifier.fillMaxSize()) {
            ToastLine(
                phoneString(if (titles.failed) R.string.mobile_action_failed else R.string.mobile_mark_requested),
                Modifier.align(Alignment.BottomCenter).navigationBarsPadding().padding(bottom = 64.dp),
                icon = if (titles.failed) PhoneIcons.Error else PhoneIcons.Check,
            )
        }
    }
}
