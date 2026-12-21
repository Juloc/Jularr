package de.juloc.jularr.tv

import androidx.compose.ui.focus.FocusDirection
import androidx.compose.ui.focus.FocusRequester

/**
 * Asks for the remote and says whether it really moved. A card that is not laid out yet, or cannot take focus, answers false,
 * so the caller can try again a frame later instead of believing it worked.
 */
internal fun FocusRequester.tryFocus(): Boolean = runCatching { requestFocus(FocusDirection.Enter) }.getOrDefault(false)
