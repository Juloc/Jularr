package de.juloc.jularr.core.app.session

/** A slot is local and opaque: it is NOT an account identity invented from a device token. */
data class SavedAccount(val id: String, val label: String, val hasToken: Boolean)

/**
 * Storage of the accounts per server and their device tokens. Implementations must encrypt credentials at rest; app code
 * never places them anywhere else.
 */
interface AccountPersistence {
    fun listAccounts(serverOrigin: String): List<SavedAccount>
    fun ensureAccount(serverOrigin: String): String
    fun createAccount(serverOrigin: String): String
    fun activateAccount(serverOrigin: String, id: String)
    fun renameAccount(serverOrigin: String, id: String, label: String)
    /** Deletes the slot with its token. */
    fun removeAccount(serverOrigin: String, id: String)
    fun loadToken(serverOrigin: String, id: String): String?
    fun storeToken(serverOrigin: String, id: String, token: String?)

    /**
     * Records which user slot [id] is signed in as. Another slot of this server with the same user is the same account
     * paired twice: [id], with its token, takes the older place and the others are dropped. Returns the dropped ids.
     */
    fun identifyAccount(serverOrigin: String, id: String, userId: Long): List<String>
}
