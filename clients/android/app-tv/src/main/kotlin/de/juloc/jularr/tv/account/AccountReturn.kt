package de.juloc.jularr.tv.account

import de.juloc.jularr.tv.TvFocusMemory
import de.juloc.jularr.tv.TvV1NavigationState

/** Where an account was when "Who's watching?" opened, so BACK leads there again. Another account starts on its home screen. */
internal class AccountReturn {
    class Place(val navigation: TvV1NavigationState, val focus: TvFocusMemory)

    private var kept: Pair<String, Place>? = null

    fun keep(accountKey: String?, place: Place) {
        kept = accountKey?.let { it to place }
    }

    /** The place of this account, once. */
    fun take(accountKey: String?): Place? = kept?.takeIf { it.first == accountKey }?.second.also { kept = null }
}
