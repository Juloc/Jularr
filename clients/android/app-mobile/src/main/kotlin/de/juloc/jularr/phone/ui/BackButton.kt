package de.juloc.jularr.phone.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material3.Icon
import androidx.compose.material3.minimumInteractiveComponentSize
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.unit.dp
import de.juloc.jularr.R

/** The round way back in the top left corner; [onPicture] makes it dark and white. */
@Composable
internal fun BackButton(onBack: () -> Unit, modifier: Modifier = Modifier, onPicture: Boolean = false) {
    Box(
        modifier.statusBarsPadding().padding(start = 14.dp, top = 6.dp).minimumInteractiveComponentSize()
            .size(44.dp).clip(CircleShape).background(if (onPicture) Color(0xA60F1013) else Phone.colors.soft)
            .clickable(onClick = onBack),
        contentAlignment = Alignment.Center,
    ) {
        Icon(
            PhoneIcons.Back, contentDescription = phoneString(R.string.mobile_back),
            tint = if (onPicture) Color.White else Phone.colors.text, modifier = Modifier.size(22.dp),
        )
    }
}
