package de.juloc.jularr.core.app.session

import de.juloc.jularr.core.api.AppApiClient
import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.DeviceTokenStore
import de.juloc.jularr.core.api.HttpAppApiClient
import de.juloc.jularr.core.app.server.ServerOrigin
import de.juloc.jularr.core.model.DevicePairingClaim
import de.juloc.jularr.core.model.DevicePairingRequest
import de.juloc.jularr.core.model.DevicePairingStarted
import de.juloc.jularr.core.model.DevicePlatform
import de.juloc.jularr.core.model.InstanceCapabilities

/**
 * Pairing and bearer tokens of the selected server and account. Every client of the account must share
 * [authenticatedTokenStore], so a renewed token is kept and a revoked one is forgotten.
 */
class DeviceSession(
    private val persistence: AccountPersistence,
    private val deviceName: String,
    private val devicePlatform: DevicePlatform,
    private val apiFactory: (String, DeviceTokenStore) -> AppApiClient = { origin, tokens ->
        HttpAppApiClient(origin, tokens)
    },
) {
    /** Told the slot whose token the server no longer accepts. Called on the thread of the request. */
    var onTokenLost: (String) -> Unit = {}

    var origin: String? = null
        private set

    /** Names the saved account in use on the selected server. */
    var accountKey: String? = null
        private set

    private var tokens: DeviceTokenStore? = null
    private var api: AppApiClient? = null

    val hasDeviceToken: Boolean
        get() = tokens?.current != null

    fun authenticatedTokenStore(): DeviceTokenStore {
        check(hasDeviceToken) { "The phone must be paired before requesting media." }
        return requireNotNull(tokens)
    }

    /** Selects the active account slot on one server, never another account's bearer. */
    fun selectServer(rawOrigin: String) {
        val normalized = ServerOrigin.normalize(rawOrigin)
        val slot = persistence.ensureAccount(normalized)
        if (origin == normalized && accountKey == slot && api != null) return
        // The callback captures its slot, so a late answer for a previous account cannot write into the selected one.
        val store = DeviceTokenStore(
            initialToken = persistence.loadToken(normalized, slot),
            onChanged = { token ->
                persistence.storeToken(normalized, slot, token)
                if (token == null) onTokenLost(slot)
            },
        )
        origin = normalized
        accountKey = slot
        tokens = store
        api = apiFactory(normalized, store)
    }

    fun accounts(): List<SavedAccount> = origin?.let(persistence::listAccounts).orEmpty()

    fun selectAccount(id: String) {
        val server = requireNotNull(origin)
        persistence.activateAccount(server, id)
        selectServer(server)
    }

    /** Selects an empty, never named slot for the next pairing, reusing one a cancelled pairing left behind. */
    fun beginNewAccount() {
        val server = requireNotNull(origin)
        val empty = persistence.listAccounts(server).firstOrNull { !it.hasToken && accountName(it) == null }
        if (empty != null) persistence.activateAccount(server, empty.id) else persistence.createAccount(server)
        selectServer(server)
    }

    /** Keeps the account's name beside its token, for the account picker. */
    fun nameAccount(slot: String, name: String) {
        val server = origin ?: return
        val clean = name.trim()
        if (clean.isNotEmpty()) persistence.renameAccount(server, slot, clean)
    }

    /** Keeps who the account is, and drops other slots of this server for the same user. Returns the dropped ids. */
    fun identifyAccount(slot: String, userId: Long): List<String> =
        origin?.let { persistence.identifyAccount(it, slot, userId) }.orEmpty()

    /** Forgets an account and its token on this phone. */
    fun removeAccount(id: String) {
        val server = requireNotNull(origin)
        persistence.removeAccount(server, id)
        // Drop the token store, so nothing of the removed account stays in use.
        origin = null
        accountKey = null
        tokens = null
        api = null
        selectServer(server)
    }

    /**
     * Leaves a pairing for another account that can still sign in; an unnamed empty slot is removed. False, changing nothing,
     * when there is no other account to go back to.
     */
    fun leavePairing(): Boolean {
        val current = accounts().firstOrNull { it.id == accountKey } ?: return false
        if (current.hasToken) return true
        val other = accounts().firstOrNull { it.id != current.id && it.hasToken } ?: return false
        if (accountName(current) == null) removeAccount(current.id)
        selectAccount(other.id)
        return true
    }

    /** Verifies a stored token; a revoked token is cleared by the HTTP client on 401. */
    suspend fun restore(): InstanceCapabilities? {
        if (!hasDeviceToken) return null
        return try {
            client().capabilities()
        } catch (failure: AppApiException) {
            if (failure.statusCode != 401) throw failure
            null
        }
    }

    /** Starts a code pairing. The six-digit code is public, but the pairing id stays on the phone. */
    suspend fun startPairing(replacesPairingId: String? = null): DevicePairingStarted =
        client().startPairing(DevicePairingRequest(deviceName, devicePlatform, replacesPairingId))

    /** The token is persisted by the HTTP response. */
    suspend fun claimPairing(pairingId: String): DevicePairingClaim {
        val claim = client().claimPairing(pairingId)
        if (claim.isPaired) check(hasDeviceToken) { "Pairing returned no persisted device token." }
        return claim
    }

    private fun client(): AppApiClient = api ?: error("Select a Jularr server before device pairing.")
}
