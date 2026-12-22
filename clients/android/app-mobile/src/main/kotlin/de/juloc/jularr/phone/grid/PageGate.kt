package de.juloc.jularr.phone.grid

import androidx.compose.runtime.Composable
import de.juloc.jularr.R
import de.juloc.jularr.phone.session.CurrentAccount
import de.juloc.jularr.phone.ui.MessageState
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.phoneString

/** A page needs to know what the account may do; until then it waits, or says that the server is away. */
@Composable
internal fun PageGate(account: CurrentAccount, onReload: () -> Unit, content: @Composable () -> Unit) {
    when {
        account.capabilities != null -> content()
        account.unreachable -> MessageState(
            phoneString(R.string.mobile_state_offline), icon = PhoneIcons.Offline,
            action = phoneString(R.string.mobile_state_retry), onAction = onReload,
        )
    }
}
