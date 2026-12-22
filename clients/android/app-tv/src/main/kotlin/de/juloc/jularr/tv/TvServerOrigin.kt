package de.juloc.jularr.tv

import androidx.annotation.StringRes
import java.net.URI

object TvServerOrigin {
    /** An address that cannot be a server's; [textRes] is what the viewer is told. */
    class Refused(@StringRes val textRes: Int) : IllegalArgumentException()

    fun normalize(input: String): String {
        val trimmed = input.trim()
        if (trimmed.isEmpty()) throw Refused(R.string.tv_setup_description)

        val uri = URI(trimmed)
        if (!(uri.scheme.equals("http", true) || uri.scheme.equals("https", true))) throw Refused(R.string.tv_setup_address_scheme)
        if (uri.host.isNullOrBlank()) throw Refused(R.string.tv_setup_address_host)
        if (!(uri.userInfo == null && uri.query == null && uri.fragment == null)) throw Refused(R.string.tv_setup_address_extra)
        if (!(uri.path.isNullOrBlank() || uri.path == "/")) throw Refused(R.string.tv_setup_address_path)

        return URI(
            uri.scheme.lowercase(),
            null,
            uri.host.lowercase(),
            uri.port,
            null,
            null,
            null,
        ).toString()
    }
}
