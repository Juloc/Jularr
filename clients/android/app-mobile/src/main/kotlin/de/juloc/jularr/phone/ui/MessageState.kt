package de.juloc.jularr.phone.ui

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp

/** Empty, offline and failed: an icon, a sentence, maybe a second one and one way on, in the middle. */
@Composable
internal fun MessageState(
    title: String,
    modifier: Modifier = Modifier,
    icon: ImageVector? = null,
    text: String? = null,
    action: String? = null,
    onAction: () -> Unit = {},
) {
    Column(
        // It scrolls where the height is short, as with the phone on its side, so the button stays in reach.
        modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(horizontal = 40.dp, vertical = 12.dp),
        horizontalAlignment = Alignment.CenterHorizontally,
        verticalArrangement = Arrangement.Center,
    ) {
        if (icon != null) {
            Icon(icon, contentDescription = null, tint = Phone.colors.muted, modifier = Modifier.padding(bottom = 14.dp).size(38.dp))
        }
        Text(title, fontSize = 19.sp, lineHeight = 25.sp, fontWeight = FontWeight.Medium, textAlign = TextAlign.Center)
        if (text != null) {
            Text(
                text, color = Phone.colors.muted, fontSize = 14.5.sp, lineHeight = 21.sp, textAlign = TextAlign.Center,
                modifier = Modifier.padding(top = 8.dp).widthIn(max = 300.dp),
            )
        }
        if (action != null) MainButton(action, onAction, Modifier.padding(top = 22.dp))
    }
}
