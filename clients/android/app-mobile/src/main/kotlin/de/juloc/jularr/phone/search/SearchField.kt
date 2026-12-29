package de.juloc.jularr.phone.search

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.platform.LocalFocusManager
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.R
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.phoneString

/** The field with the magnifier; it gets the keyboard only when the viewer asks for it. */
@Composable
internal fun SearchField(
    text: String,
    focus: FocusRequester,
    onChange: (String) -> Unit,
    onSubmit: (String) -> Unit,
    onFocus: (Boolean) -> Unit,
    modifier: Modifier = Modifier,
    /** The button at the end of the field. */
    trailing: @Composable () -> Unit,
) {
    val manager = LocalFocusManager.current
    val hint = phoneString(R.string.mobile_search_hint)
    Row(
        modifier.padding(start = 16.dp, end = 16.dp, top = 10.dp).fillMaxWidth().height(52.dp)
            // The fill alone is round: a clip would cut the number on the filter button.
            .background(Phone.colors.soft, CircleShape).padding(start = 18.dp, end = 4.dp),
        horizontalArrangement = Arrangement.spacedBy(12.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Icon(PhoneIcons.Search, contentDescription = null, tint = Phone.colors.muted, modifier = Modifier.size(20.dp))
        BasicTextField(
            value = text,
            onValueChange = onChange,
            modifier = Modifier.weight(1f).focusRequester(focus).onFocusChanged { onFocus(it.isFocused) }
                .semantics { contentDescription = hint },
            textStyle = TextStyle(color = Phone.colors.text, fontSize = 16.sp),
            cursorBrush = SolidColor(Phone.colors.accent),
            singleLine = true,
            keyboardOptions = KeyboardOptions(imeAction = ImeAction.Search),
            keyboardActions = KeyboardActions(
                onSearch = {
                    manager.clearFocus()
                    onSubmit(text)
                },
            ),
            decorationBox = { field ->
                Box(contentAlignment = Alignment.CenterStart) {
                    if (text.isEmpty()) Text(hint, color = Phone.colors.muted, fontSize = 16.sp)
                    field()
                }
            },
        )
        // The two buttons stand together, without the gap of the field.
        Row(verticalAlignment = Alignment.CenterVertically) {
            if (text.isNotEmpty()) {
                val clear = phoneString(R.string.mobile_search_clear)
                Box(Modifier.size(48.dp).clip(CircleShape).clickable { onChange("") }, contentAlignment = Alignment.Center) {
                    Icon(PhoneIcons.Close, contentDescription = clear, modifier = Modifier.size(20.dp))
                }
            }
            trailing()
        }
    }
}
