package de.juloc.jularr.phone.player

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.material3.minimumInteractiveComponentSize
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.R
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.PhoneSettings
import de.juloc.jularr.phone.ui.phoneString

/** A round button with an icon; [size] is what is drawn, the target is at least 48 dp. */
@Composable
internal fun RoundButton(
    icon: ImageVector,
    label: String,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    size: Dp = 44.dp,
    iconSize: Dp = 22.dp,
    fill: Color = Color.Transparent,
    tint: Color = Color.White,
) {
    Box(
        modifier.minimumInteractiveComponentSize().size(size).clip(CircleShape).background(fill)
            .clickable(role = Role.Button, onClick = onClick)
            .semantics { contentDescription = label },
        contentAlignment = Alignment.Center,
    ) {
        Icon(icon, contentDescription = null, tint = tint, modifier = Modifier.size(iconSize))
    }
}

/** The skip buttons: the arc with its number of seconds inside. */
@Composable
internal fun SkipButton(forward: Boolean, size: Dp, onClick: () -> Unit) {
    val seconds = if (forward) PhoneSettings.jump.forward else PhoneSettings.jump.back
    val label = phoneString(if (forward) R.string.mobile_player_forward else R.string.mobile_player_rewind, seconds)
    Box(
        Modifier.minimumInteractiveComponentSize().size(size).clip(CircleShape).background(PlayerShade.Button)
            .clickable(role = Role.Button, onClick = onClick)
            .semantics { contentDescription = label },
        contentAlignment = Alignment.Center,
    ) {
        Icon(
            if (forward) PlayerIcons.Forward else PlayerIcons.Rewind, contentDescription = null,
            tint = Color.White, modifier = Modifier.size(28.dp),
        )
        Text(seconds.toString(), color = Color.White, fontSize = 8.sp, fontWeight = FontWeight.Bold, modifier = Modifier.padding(top = 2.dp))
    }
}

/** A pill with an icon or a flag before its word. */
@Composable
internal fun Chip(
    text: String?,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    fill: Color = Color.Transparent,
    content: Color = Phone.colors.text,
    height: Dp = 36.dp,
    padding: Dp = 15.dp,
    label: String? = null,
    leading: (@Composable () -> Unit)? = null,
) {
    Row(
        modifier.minimumInteractiveComponentSize().height(height).clip(CircleShape).background(fill)
            .clickable(role = Role.Button, onClick = onClick)
            .semantics { if (label != null) contentDescription = label }
            .padding(horizontal = padding),
        horizontalArrangement = Arrangement.spacedBy(7.dp, Alignment.CenterHorizontally),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        leading?.invoke()
        if (text != null) Text(text, color = content, fontSize = 14.5.sp, fontWeight = FontWeight.Medium, maxLines = 1)
    }
}

@Composable
internal fun ChipIcon(icon: ImageVector, tint: Color = Phone.colors.text) =
    Icon(icon, contentDescription = null, tint = tint, modifier = Modifier.size(19.dp))

/** The back button with the title and the episode line, at the top left. */
@Composable
internal fun PlayerTitle(title: String, line: String, onBack: () -> Unit, modifier: Modifier = Modifier) {
    Row(modifier, horizontalArrangement = Arrangement.spacedBy(12.dp), verticalAlignment = Alignment.CenterVertically) {
        RoundButton(PhoneIcons.Back, phoneString(R.string.mobile_back), onBack)
        Column {
            Text(title, color = Color.White, fontSize = 16.5.sp, fontWeight = FontWeight.Medium, maxLines = 1, overflow = TextOverflow.Ellipsis)
            if (line.isNotEmpty()) {
                Text(line, color = Phone.colors.meta, fontSize = 13.sp, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.padding(top = 2.dp))
            }
        }
    }
}
