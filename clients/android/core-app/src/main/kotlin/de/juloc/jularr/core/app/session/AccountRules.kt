package de.juloc.jularr.core.app.session

/** The accounts "Who is watching?" offers: those this phone can still sign in as. */
fun pickerAccounts(accounts: List<SavedAccount>): List<SavedAccount> = accounts.filter { it.hasToken }

/** The account's name; null while the app has never read it. */
fun accountName(account: SavedAccount): String? = account.label.trim().takeUnless { it.isEmpty() }

/** The stored account used after [removed] is forgotten; null when none is left. One with a token comes first. */
fun nextActiveAccount(remaining: List<Pair<String, Boolean>>, removed: String, active: String): String? {
    val left = remaining.filter { it.first != removed }
    if (active != removed && left.any { it.first == active }) return active
    return (left.firstOrNull { it.second } ?: left.firstOrNull())?.first
}

/** The first letter of a name for a round avatar. */
fun avatarLetter(name: String): String = name.trim().take(1).uppercase()

/** A six-digit code in two groups, as it is easier to type over: 123 456. */
fun groupedCode(code: String): String = if (code.length == 6) code.take(3) + " " + code.drop(3) else code
