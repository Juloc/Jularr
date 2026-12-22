package de.juloc.jularr.tv

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.setValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.focus.FocusDirection
import androidx.compose.ui.input.key.Key
import androidx.compose.ui.input.key.KeyEventType
import androidx.compose.ui.input.key.key
import androidx.compose.ui.input.key.onPreviewKeyEvent
import androidx.compose.ui.input.key.type
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.Surface
import androidx.tv.material3.SurfaceDefaults
import androidx.tv.material3.Text
import coil3.compose.AsyncImage
import coil3.network.NetworkHeaders
import coil3.network.httpHeaders
import coil3.request.ImageRequest
import java.net.URI

@Composable
internal fun TvCenteredPanel(
    title: String,
    description: String,
    content: @Composable () -> Unit,
) {
    Surface(modifier = Modifier.fillMaxSize(), colors = SurfaceDefaults.colors(containerColor = MaterialTheme.colorScheme.background)) {
        Box(
            modifier = Modifier
                .fillMaxSize()
                .padding(48.dp),
            contentAlignment = Alignment.Center,
        ) {
            Column(
                modifier = Modifier.width(620.dp),
                verticalArrangement = Arrangement.spacedBy(18.dp),
            ) {
                Text(title, style = MaterialTheme.typography.headlineLarge)
                Text(description, style = MaterialTheme.typography.bodyLarge)
                content()
            }
        }
    }
}

@Composable
internal fun TvInput(
    value: String,
    onValueChange: (String) -> Unit,
    label: String,
    placeholder: String,
) {
    var focused by remember { mutableStateOf(false) }
    val focusManager = androidx.compose.ui.platform.LocalFocusManager.current

    Column(verticalArrangement = Arrangement.spacedBy(7.dp)) {
        Text(label, style = MaterialTheme.typography.labelLarge)
        BasicTextField(
            value = value,
            onValueChange = onValueChange,
            singleLine = true,
            textStyle = TextStyle(
                color = if (focused) MaterialTheme.colorScheme.inverseOnSurface else MaterialTheme.colorScheme.onSurface,
                fontSize = 20.sp,
            ),
            cursorBrush = SolidColor(MaterialTheme.colorScheme.primary),
            // A quiet pill that turns bright while the remote is on it, like the search field; no frame.
            modifier = Modifier
                .fillMaxWidth()
                .onFocusChanged { focused = it.isFocused }
                // A text field keeps the D-pad for its cursor; up and down must still leave it.
                .onPreviewKeyEvent { event ->
                    if (event.type != KeyEventType.KeyDown) return@onPreviewKeyEvent false
                    when (event.key) {
                        Key.DirectionDown -> focusManager.moveFocus(FocusDirection.Down)
                        Key.DirectionUp -> focusManager.moveFocus(FocusDirection.Up)
                        else -> false
                    }
                }
                .background(
                    color = if (focused) MaterialTheme.colorScheme.inverseSurface else MaterialTheme.colorScheme.surfaceVariant,
                    shape = RoundedCornerShape(26.dp),
                )
                .padding(horizontal = 22.dp, vertical = 14.dp),
            decorationBox = { inner ->
                if (value.isEmpty()) {
                    Text(
                        placeholder,
                        color = (if (focused) MaterialTheme.colorScheme.inverseOnSurface else MaterialTheme.colorScheme.onSurface)
                            .copy(alpha = 0.5f),
                    )
                }
                inner()
            },
        )
    }
}

internal data class TvArtworkSource(
    val url: String,
    val authenticated: Boolean,
)

@Composable
internal fun TvArtwork(
    url: String?,
    serverOrigin: String,
    requestHeaders: Map<String, String>,
    contentDescription: String?,
    modifier: Modifier = Modifier,
    contentScale: ContentScale = ContentScale.Crop,
) {
    val context = LocalContext.current
    val source = remember(url, serverOrigin) {
        resolveArtworkSource(serverOrigin, url)
    }

    Box(
        modifier = modifier.background(MaterialTheme.colorScheme.surfaceVariant),
        contentAlignment = Alignment.Center,
    ) {
        // A picture that cannot be loaded shows the first letter too, never an empty box.
        var failed by remember(source) { mutableStateOf(false) }
        if (source == null || failed) {
            Text(
                text = contentDescription
                    ?.trim()
                    ?.take(1)
                    ?.uppercase()
                    .orEmpty(),
                style = MaterialTheme.typography.headlineLarge,
                color = MaterialTheme.colorScheme.onSurface.copy(alpha = 0.45f),
            )
            return@Box
        }

        val request = remember(source, requestHeaders) { artworkRequest(context, source, requestHeaders) }

        AsyncImage(
            model = request,
            contentDescription = contentDescription,
            modifier = Modifier.fillMaxSize(),
            contentScale = contentScale,
            onError = { failed = true },
        )
    }
}

/** The image request for [source], with the device's token where the picture is the server's own. */
internal fun artworkRequest(context: android.content.Context, source: TvArtworkSource, requestHeaders: Map<String, String>): ImageRequest {
    val builder = ImageRequest.Builder(context).data(source.url)
    if (source.authenticated && requestHeaders.isNotEmpty()) {
        val headers = NetworkHeaders.Builder().also { network ->
            requestHeaders.forEach { (name, value) -> network.set(name, value) }
        }.build()
        builder.httpHeaders(headers)
    }
    return builder.build()
}

internal fun resolveArtworkSource(
    serverOrigin: String,
    rawUrl: String?,
): TvArtworkSource? {
    val value = rawUrl?.trim()?.takeIf { it.isNotEmpty() } ?: return null
    return runCatching {
        val candidate = URI(value)
        val base = serverOrigin
            .trim()
            .takeIf { it.isNotEmpty() }
            ?.let { URI(it.trimEnd('/') + "/") }

        val resolved = when {
            candidate.isAbsolute -> candidate
            base != null -> base.resolve(candidate)
            else -> return null
        }

        TvArtworkSource(
            url = resolved.toString(),
            authenticated = base != null && sameOrigin(base, resolved),
        )
    }.getOrNull()
}

private fun sameOrigin(
    left: URI,
    right: URI,
): Boolean =
    left.scheme.equals(right.scheme, ignoreCase = true) &&
        left.host.equals(right.host, ignoreCase = true) &&
        effectivePort(left) == effectivePort(right)

private fun effectivePort(uri: URI): Int =
    when {
        uri.port >= 0 -> uri.port
        uri.scheme.equals("https", ignoreCase = true) -> 443
        uri.scheme.equals("http", ignoreCase = true) -> 80
        else -> -1
    }
