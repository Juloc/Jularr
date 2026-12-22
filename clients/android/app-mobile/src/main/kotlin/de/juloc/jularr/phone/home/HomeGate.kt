package de.juloc.jularr.phone.home

import androidx.compose.runtime.Composable
import de.juloc.jularr.R
import de.juloc.jularr.phone.session.CurrentAccount
import de.juloc.jularr.phone.ui.MessageState
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.phoneString

/** Home needs to know what the account may do; until then it shows its placeholders, or that the server is away. */
@Composable
internal fun HomeGate(
    account: CurrentAccount,
    letter: String,
    onReload: () -> Unit,
    onAccount: () -> Unit,
    onSearch: () -> Unit,
) {
    when {
        account.capabilities != null -> HomeRoute(account, letter, onAccount, onSearch)
        account.unreachable -> MessageState(
            phoneString(R.string.mobile_state_offline), icon = PhoneIcons.Offline,
            action = phoneString(R.string.mobile_state_retry), onAction = onReload,
        )
        else -> HomeSkeleton()
    }
}
