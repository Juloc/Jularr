package de.juloc.jularr.tv.account

import de.juloc.jularr.tv.TvV1SavedAccount

/** The label an older app gave a stored account before it knew the account's name. */
private const val OLD_UNNAMED_PREFIX = "Anmeldung "

/** The accounts "Who is watching?" offers: those this TV can still sign in as. */
internal fun pickerAccounts(accounts: List<TvV1SavedAccount>): List<TvV1SavedAccount> = accounts.filter { it.hasToken }

/** The account's name; null while the TV has never read it. */
internal fun accountName(account: TvV1SavedAccount): String? =
    account.label.trim().takeUnless { it.isEmpty() || it.startsWith(OLD_UNNAMED_PREFIX) }

/** The stored account the TV uses after [removed] is forgotten; null when none is left. One with a token comes first. */
internal fun nextActiveAccount(remaining: List<Pair<String, Boolean>>, removed: String, active: String): String? {
    val left = remaining.filter { it.first != removed }
    if (active != removed && left.any { it.first == active }) return active
    return (left.firstOrNull { it.second } ?: left.firstOrNull())?.first
}

/** The first letter of a name for a round avatar. */
internal fun avatarLetter(name: String): String = name.trim().take(1).uppercase()

/** A six-digit code in two groups, as it is easier to type over: 123·456. */
internal fun groupedCode(code: String): String = if (code.length == 6) code.take(3) + "·" + code.drop(3) else code
