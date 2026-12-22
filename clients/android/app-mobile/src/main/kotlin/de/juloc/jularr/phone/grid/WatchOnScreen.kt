package de.juloc.jularr.phone.grid

import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.repeatOnLifecycle
import de.juloc.jularr.core.app.request.RequestsStore

/** Runs [onShown] when the page comes to the front, and follows the requests while it is there. */
@Composable
internal fun WatchOnScreen(key: Any, requests: RequestsStore, onShown: () -> Unit) {
    val owner = LocalLifecycleOwner.current
    LaunchedEffect(key, owner) {
        owner.lifecycle.repeatOnLifecycle(Lifecycle.State.STARTED) {
            onShown()
            requests.watch()
        }
    }
}
