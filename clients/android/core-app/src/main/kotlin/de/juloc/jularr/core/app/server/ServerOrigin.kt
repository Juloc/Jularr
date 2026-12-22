package de.juloc.jularr.core.app.server

import java.net.URI

/** The rules of a server address: http or https, a host, maybe a port, nothing else. */
object ServerOrigin {
    fun normalize(input: String): String {
        val trimmed = input.trim()
        require(trimmed.isNotEmpty()) { "Enter the Jularr server address." }

        val uri = URI(trimmed)
        require(uri.scheme.equals("http", true) || uri.scheme.equals("https", true)) {
            "The Jularr server address must start with http:// or https://."
        }
        require(!uri.host.isNullOrBlank()) { "The Jularr server address must include a host." }
        require(uri.userInfo == null && uri.query == null && uri.fragment == null) {
            "The Jularr server address cannot contain credentials, query parameters or a fragment."
        }
        require(uri.path.isNullOrBlank() || uri.path == "/") {
            "Enter only the Jularr server origin, without an application path."
        }

        return URI(uri.scheme.lowercase(), null, uri.host.lowercase(), uri.port, null, null, null).toString()
    }

    /**
     * What a person types, as the addresses to try in this order. Without a scheme https comes first; plain http follows only
     * for a server at home, never for a public name, so a token does not leave the house unprotected by accident.
     */
    fun fromInput(input: String): List<String> {
        val trimmed = input.trim()
        if (trimmed.isEmpty() || "://" in trimmed) return listOf(normalize(trimmed))
        val secure = normalize("https://$trimmed")
        return if (isAtHome(URI(secure).host)) listOf(secure, normalize("http://$trimmed")) else listOf(secure)
    }

    /** A private or link-local IPv4 address, or a name that only a home network knows. */
    internal fun isAtHome(host: String): Boolean {
        val parts = host.split('.')
        val numbers = parts.mapNotNull(String::toIntOrNull)
        if (parts.size == 4 && numbers.size == 4) {
            val (a, b) = numbers
            return a == 10 || a == 127 || (a == 172 && b in 16..31) || (a == 192 && b == 168) || (a == 169 && b == 254)
        }
        return parts.size == 1 && ':' !in host || HomeSuffixes.any { host.endsWith(it) }
    }

    private val HomeSuffixes = listOf(".local", ".lan", ".home", ".internal", ".home.arpa", ".fritz.box")

    /** The address as a person reads it: without the scheme. */
    fun display(origin: String): String = origin.substringAfter("://")
}
