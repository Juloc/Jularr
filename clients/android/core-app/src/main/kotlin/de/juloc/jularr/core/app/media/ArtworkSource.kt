package de.juloc.jularr.core.app.media

import java.net.URI

/** Where a picture comes from; [authenticated] only for the server's own, which alone may get the device token. */
data class ArtworkSource(val url: String, val authenticated: Boolean)

fun resolveArtworkSource(serverOrigin: String, rawUrl: String?): ArtworkSource? {
    val value = rawUrl?.trim()?.takeIf { it.isNotEmpty() } ?: return null
    return runCatching {
        val candidate = URI(value)
        val base = serverOrigin.trim().takeIf { it.isNotEmpty() }?.let { URI(it.trimEnd('/') + "/") }
        val resolved = when {
            candidate.isAbsolute -> candidate
            base != null -> base.resolve(candidate)
            else -> return null
        }
        ArtworkSource(url = resolved.toString(), authenticated = base != null && sameOrigin(base, resolved))
    }.getOrNull()
}

private fun sameOrigin(left: URI, right: URI): Boolean =
    left.scheme.equals(right.scheme, ignoreCase = true) &&
        left.host.equals(right.host, ignoreCase = true) &&
        effectivePort(left) == effectivePort(right)

private fun effectivePort(uri: URI): Int = when {
    uri.port >= 0 -> uri.port
    uri.scheme.equals("https", ignoreCase = true) -> 443
    uri.scheme.equals("http", ignoreCase = true) -> 80
    else -> -1
}
