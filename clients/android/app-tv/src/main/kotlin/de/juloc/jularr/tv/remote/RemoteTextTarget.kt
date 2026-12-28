package de.juloc.jularr.tv.remote

import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.SideEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState

/**
 * Offers a text field to a phone while it has the focus. Only the search field does this: what stands in a server address
 * or a sign-in field must never leave the TV.
 */
@Composable
internal fun RemoteTextTarget(focused: Boolean, value: String, onType: (String) -> Unit, onSubmit: () -> Unit) {
    val type by rememberUpdatedState(onType)
    val submit by rememberUpdatedState(onSubmit)
    val port = remember {
        object : RemoteTextPort {
            override fun type(text: String) = type.invoke(text)
            override fun submit() = submit.invoke()
        }
    }
    DisposableEffect(port, focused) { onDispose { tvRemoteBoard.leaveText(port) } }
    if (focused) SideEffect { tvRemoteBoard.showText(port, value) }
}
