package de.juloc.jularr.phone.ui

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.R
import de.juloc.jularr.phone.session.MenuTitle

/** The menu of a held card: play or continue, load, details, favorites and, in the continue row, remove. */
@Composable
internal fun CardMenuSheet(
    title: MenuTitle,
    remembered: Boolean?,
    canRemember: Boolean,
    onDismiss: () -> Unit,
    onPlay: () -> Unit,
    onDetails: () -> Unit,
    onRemember: () -> Unit,
    /** Set when the title can be asked for. */
    onLoad: (() -> Unit)? = null,
) {
    BottomSheet(onDismiss) {
        Row(
            Modifier.padding(start = 10.dp, end = 10.dp, bottom = 14.dp),
            horizontalArrangement = Arrangement.spacedBy(13.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Artwork(
                title.imageUrl, null,
                Modifier.size(if (title.wide) 104.dp else 46.dp, if (title.wide) 59.dp else 68.dp).clip(RoundedCornerShape(10.dp)),
            )
            Column {
                Text(title.title, fontSize = 16.sp, fontWeight = FontWeight.Medium, maxLines = 2, overflow = TextOverflow.Ellipsis)
                title.subtitle?.let { Text(it, color = Phone.colors.muted, fontSize = 13.sp, modifier = Modifier.padding(top = 3.dp)) }
            }
        }
        fun act(action: () -> Unit): () -> Unit = {
            onDismiss()
            action()
        }
        if (title.playable) {
            val label = if (title.assetId != null) R.string.mobile_resume else R.string.mobile_play
            SheetLine(PhoneIcons.Play, phoneString(label), act(onPlay))
        }
        onLoad?.let { SheetLine(PhoneIcons.Download, phoneString(R.string.mobile_details_load), act(it)) }
        SheetLine(PhoneIcons.Info, phoneString(R.string.mobile_details), act(onDetails))
        if (canRemember && remembered != null) {
            val label = if (remembered) R.string.mobile_menu_favorite_remove else R.string.mobile_menu_favorite_add
            SheetLine(if (remembered) PhoneIcons.HeartFilled else PhoneIcons.Heart, phoneString(label), act(onRemember))
        }
        title.onRemove?.let { SheetLine(PhoneIcons.Close, phoneString(R.string.mobile_menu_remove), act(it)) }
    }
}

@Composable
private fun SheetLine(icon: ImageVector, text: String, onClick: () -> Unit) {
    Row(
        Modifier.fillMaxWidth().height(50.dp).clip(CircleShape).clickable(onClick = onClick).padding(horizontal = 16.dp),
        horizontalArrangement = Arrangement.spacedBy(12.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Icon(icon, contentDescription = null, modifier = Modifier.size(20.dp))
        Text(text, fontSize = 15.sp)
    }
}
