package de.juloc.jularr.core.app.media

import de.juloc.jularr.core.model.InstanceCapabilities

/** What the account may do, read from what the server said about it; nothing while that is not known. */
class Rights(private val capabilities: InstanceCapabilities?) {
    val canRead: Boolean get() = has("Library", "profile.media.read")
    val canRemember: Boolean get() = has("Library", "profile.watchlist.update")
    val canPlay: Boolean get() = has("Playback", "profile.playback")
    val canRequest: Boolean get() = has("Requests", "profile.requests.update")
    val canReadRequests: Boolean get() = has("Requests", "profile.requests.read")
    val canRelate: Boolean get() = capabilities?.hasModule("Franchises") == true

    private fun has(module: String, permission: String): Boolean =
        capabilities?.let { it.hasModule(module) && it.hasPermission(permission) } == true
}
