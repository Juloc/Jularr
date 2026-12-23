package de.juloc.jularr.phone.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import coil3.compose.AsyncImage
import coil3.network.NetworkHeaders
import coil3.network.httpHeaders
import coil3.request.ImageRequest
import de.juloc.jularr.core.app.media.resolveArtworkSource

/** The server pictures come from and the token it wants for them. */
internal class ArtworkServer(val origin: String, val token: () -> String?)

internal val LocalArtworkServer = staticCompositionLocalOf<ArtworkServer?> { null }

/** A picture on a quiet fill of the same size, so nothing moves when it arrives. Only the server's own gets the token. */
@Composable
internal fun Artwork(url: String?, contentDescription: String?, modifier: Modifier = Modifier, fill: Color = Phone.colors.high) {
    val server = LocalArtworkServer.current
    val context = LocalContext.current
    Box(modifier.background(fill)) {
        val source = remember(url, server) { server?.let { resolveArtworkSource(it.origin, url) } } ?: return@Box
        val token = server?.token?.invoke().takeIf { source.authenticated }
        val request = remember(source, token) {
            ImageRequest.Builder(context).data(source.url)
                .also { if (token != null) it.httpHeaders(NetworkHeaders.Builder().set("Authorization", "Bearer $token").build()) }
                .build()
        }
        AsyncImage(request, contentDescription, Modifier.fillMaxSize(), contentScale = ContentScale.Crop)
    }
}
