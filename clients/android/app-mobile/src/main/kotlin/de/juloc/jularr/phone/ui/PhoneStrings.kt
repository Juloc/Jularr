package de.juloc.jularr.phone.ui

import androidx.annotation.StringRes
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import de.juloc.jularr.core.app.texts.TextFormat
import de.juloc.jularr.core.app.texts.Texts

/** A text: the server's version when it has one, else the app's own. Use this instead of stringResource. */
@Composable
internal fun phoneString(@StringRes id: Int, vararg args: Any): String {
    val texts by Texts.current.collectAsState()
    val resources = LocalContext.current.resources
    val server = texts.texts[TextFormat.keyOf(resources.getResourceEntryName(id))] ?: return stringResource(id, *args)
    return TextFormat.format(server, resources.getString(id), args, texts.locale)
}
