package de.juloc.jularr.phone.player

import de.juloc.jularr.phone.session.CurrentAccount
import kotlinx.coroutines.flow.MutableStateFlow

/**
 * The account of the running session, for the player's own activity. Null after the process was ended, a sign-out or a switch:
 * the player then ends.
 */
internal object PlayerAccount {
    val current = MutableStateFlow<CurrentAccount?>(null)
}
