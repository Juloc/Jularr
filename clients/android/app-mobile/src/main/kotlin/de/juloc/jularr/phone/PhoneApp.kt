package de.juloc.jularr.phone

import androidx.activity.compose.BackHandler
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.ui.Modifier
import de.juloc.jularr.phone.account.AccountsScreen
import de.juloc.jularr.phone.connect.ConnectScreen
import de.juloc.jularr.phone.connect.SignInScreen
import de.juloc.jularr.phone.nav.Shell
import de.juloc.jularr.phone.ui.ArtworkServer
import de.juloc.jularr.phone.ui.Covers
import de.juloc.jularr.phone.ui.LocalArtworkServer
import de.juloc.jularr.phone.ui.LocalCovers
import de.juloc.jularr.phone.ui.Phone

@Composable
internal fun PhoneApp(model: AppViewModel, onOpenBrowser: (origin: String, code: String) -> Unit) {
    Box(Modifier.fillMaxSize().background(Phone.colors.background)) {
        when (val stage = model.stage) {
            Stage.Starting -> Unit
            Stage.Connect -> {
                LaunchedEffect(Unit) { model.connect.discover() }
                ConnectScreen(
                    model.connect.servers, model.connect.busy, model.connect.unreachable,
                    model.connect::edited, model.connect::connect,
                )
            }
            is Stage.SignIn -> SignInScreen(
                stage.origin, model.signIn.code, model.signIn.failed,
                onOpenBrowser = { onOpenBrowser(stage.origin, it) },
                onRetry = model::retrySignIn,
                onBack = model::leaveSignIn,
            )
            Stage.Accounts -> {
                BackHandler(enabled = model.canLeaveAccounts(), onBack = model::leaveAccounts)
                AccountsScreen(remember { model.session.accounts() }, model::chooseAccount, model::addAccount)
            }
            Stage.Ready -> model.session.current?.let { account ->
                val server = remember(account) { ArtworkServer(account.origin) { account.tokens.current } }
                val units by account.covers.units.collectAsState()
                val favourites by account.titles.remembered.collectAsState()
                val covers = Covers(
                    units, favourites, account.rights.canRemember, account.titles::tapHeart, account.covers::see,
                )
                CompositionLocalProvider(LocalArtworkServer provides server, LocalCovers provides covers) {
                    Shell(account, onSwitchAccount = model::switchAccount, onSignOut = model::signOut, onReload = model.session::reload)
                }
            }
        }
    }
}
