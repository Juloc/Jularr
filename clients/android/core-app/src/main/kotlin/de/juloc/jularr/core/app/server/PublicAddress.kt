package de.juloc.jularr.core.app.server

import kotlinx.coroutines.CancellationException
import java.net.URI

/**
 * A server found at home is also reached from outside when its administrator set a public address. The app then keeps that
 * one, so it works at home and away.
 */
object PublicAddress {
    /**
     * The public address of the server at [found], or null to stay with [found]: none is set, it does not answer from here,
     * or another server answers there. [publicUrl] asks the server at an address for its public address.
     */
    suspend fun of(found: String, publicUrl: suspend (String) -> String?): String? {
        if (!ServerOrigin.isAtHome(URI(found).host)) return null
        return try {
            val public = publicUrl(found)?.let(::usable)?.takeIf { it != found } ?: return null
            public.takeIf { publicUrl(it)?.let(::usable) == it }
        } catch (cancel: CancellationException) {
            throw cancel
        } catch (_: Exception) {
            null
        }
    }

    /** Never plain http to a public name: the token would leave the house unprotected. */
    private fun usable(address: String): String? =
        ServerOrigin.normalize(address).takeIf { it.startsWith("https://") || ServerOrigin.isAtHome(URI(it).host) }
}
