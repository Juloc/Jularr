package de.juloc.jularr.tv.search

import androidx.compose.foundation.background
import androidx.compose.foundation.focusable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.Search
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.FocusDirection
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusProperties
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.input.key.Key
import androidx.compose.ui.input.key.KeyEventType
import androidx.compose.ui.input.key.key
import androidx.compose.ui.input.key.onPreviewKeyEvent
import androidx.compose.ui.input.key.type
import androidx.compose.ui.platform.LocalFocusManager
import androidx.compose.ui.platform.LocalSoftwareKeyboardController
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.style.TextOverflow
import androidx.tv.material3.Icon
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.Text
import de.juloc.jularr.tv.R
import de.juloc.jularr.tv.remote.RemoteTextTarget
import de.juloc.jularr.tv.tvString

private val SelectKeys = setOf(Key.DirectionCenter, Key.Enter, Key.NumPadEnter)

/**
 * The search field. It is a plain focusable pill the remote can rest on without any keyboard; OK turns it into a text field and
 * opens the system keyboard, and the keyboard's search key (or the remote moving away) turns it back.
 */
@Composable
internal fun SearchField(
    query: String,
    onQueryChange: (String) -> Unit,
    focus: FocusRequester,
    down: FocusRequester?,
    onSearch: () -> Unit,
    onFocused: () -> Unit,
    modifier: Modifier = Modifier,
) {
    val scheme = MaterialTheme.colorScheme
    val focusManager = LocalFocusManager.current
    val keyboard = LocalSoftwareKeyboardController.current
    val typing = remember { FocusRequester() }
    var editing by remember { mutableStateOf(false) }
    var focused by remember { mutableStateOf(false) }
    var gained by remember { mutableStateOf(false) }
    // The field owns what is typed: a value that comes back a frame later through the view model doubles or drops letters on a slow TV.
    var typed by remember(editing) { mutableStateOf(query) }
    val lit = focused || editing
    val content = if (lit) scheme.inverseOnSurface else scheme.onSurface
    val style = TextStyle(color = content, fontSize = SearchDimens.FieldTextSize)
    val hint = tvString(R.string.tv_search_placeholder)

    LaunchedEffect(editing) {
        if (!editing) return@LaunchedEffect
        withFrameNanos { }
        runCatching { typing.requestFocus() }
        keyboard?.show()
    }

    fun type(text: String) {
        typed = text
        onQueryChange(text)
    }

    fun search() {
        keyboard?.hide()
        focus.requestFocus()
        onSearch()
    }
    RemoteTextTarget(lit, if (editing) typed else query, ::type, ::search)

    Row(
        modifier
            .width(SearchDimens.FieldWidth)
            .height(SearchDimens.FieldHeight)
            .clip(CircleShape)
            .background(if (lit) scheme.inverseSurface else scheme.onSurface.copy(alpha = FILL))
            .onFocusChanged {
                focused = it.isFocused
                if (it.isFocused) onFocused()
            }
            .focusRequester(focus)
            .focusProperties { if (down != null) this.down = down }
            .focusable()
            .onPreviewKeyEvent { event ->
                val open = event.key in SelectKeys && !editing
                if (open && event.type == KeyEventType.KeyDown && event.nativeKeyEvent.repeatCount == 0) editing = true
                open
            }
            .padding(horizontal = SearchDimens.FieldPadding),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(SearchDimens.FieldGap),
    ) {
        Icon(Icons.Outlined.Search, contentDescription = null, tint = content, modifier = Modifier.size(SearchDimens.FieldIcon))
        Box(Modifier.weight(1f)) {
            if (editing) {
                BasicTextField(
                    value = typed,
                    onValueChange = ::type,
                    singleLine = true,
                    textStyle = style,
                    cursorBrush = SolidColor(content),
                    keyboardOptions = KeyboardOptions(imeAction = ImeAction.Search),
                    keyboardActions = KeyboardActions(onSearch = { search() }),
                    modifier = Modifier
                        .onFocusChanged {
                            if (it.isFocused) gained = true else if (gained) { gained = false; editing = false }
                        }
                        .focusRequester(typing)
                        .focusProperties { if (down != null) this.down = down }
                        // A text field keeps the D-pad for its cursor; up and down must still leave it, and OK brings the keyboard back.
                        .onPreviewKeyEvent { event ->
                            if (event.type != KeyEventType.KeyDown) return@onPreviewKeyEvent false
                            when (event.key) {
                                Key.DirectionDown -> focusManager.moveFocus(FocusDirection.Down)
                                Key.DirectionUp -> focusManager.moveFocus(FocusDirection.Up)
                                in SelectKeys -> { keyboard?.show(); true }
                                else -> false
                            }
                        },
                )
            } else {
                Text(
                    query.ifEmpty { hint },
                    style = style,
                    color = if (query.isEmpty()) content.copy(alpha = HINT) else content,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
            }
        }
    }
}

private const val FILL = 0.12f
private const val HINT = 0.6f
