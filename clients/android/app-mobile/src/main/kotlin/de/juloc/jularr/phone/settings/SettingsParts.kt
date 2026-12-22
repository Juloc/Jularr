package de.juloc.jularr.phone.settings

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.R
import de.juloc.jularr.phone.ui.BottomSheet
import de.juloc.jularr.phone.ui.Flag
import de.juloc.jularr.phone.ui.ListRow
import de.juloc.jularr.phone.ui.MainButton
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.PhoneSwitch
import de.juloc.jularr.phone.ui.SoftButton
import de.juloc.jularr.phone.ui.phoneString
import de.juloc.jularr.phone.ui.sideBarsPadding

/** A settings page: back, its title and cards that scroll. */
@Composable
internal fun SettingsPage(title: String, onBack: () -> Unit, content: @Composable ColumnScope.() -> Unit) {
    Column(
        Modifier.fillMaxSize().statusBarsPadding().sideBarsPadding().verticalScroll(rememberScrollState()).navigationBarsPadding(),
    ) {
        Row(
            Modifier.padding(start = 8.dp, top = 8.dp, end = 16.dp, bottom = 8.dp),
            horizontalArrangement = Arrangement.spacedBy(6.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            val back = phoneString(R.string.mobile_back)
            Box(Modifier.size(48.dp).clip(CircleShape).clickable(onClick = onBack), contentAlignment = Alignment.Center) {
                Icon(PhoneIcons.Back, contentDescription = back)
            }
            Text(title, fontSize = 20.sp, fontWeight = FontWeight.Medium)
        }
        Column(
            Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 8.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
            content = content,
        )
    }
}

/** A row with what is set standing at the end. */
@Composable
internal fun ValueRow(
    title: String,
    value: String?,
    onClick: () -> Unit,
    icon: ImageVector? = null,
    subtitle: String? = null,
    leading: (@Composable () -> Unit)? = null,
) {
    ListRow(title, onClick, icon = icon, subtitle = subtitle) {
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
            leading?.invoke()
            if (value != null) Text(value, color = Phone.colors.muted, fontSize = 13.sp)
        }
    }
}

/** The flag before a value, or nothing when no language is set. */
internal fun flagFor(code: String?): (@Composable () -> Unit)? = if (code == null) null else { { Flag(code) } }

@Composable
internal fun SwitchRow(title: String, checked: Boolean, onChange: (Boolean) -> Unit) {
    ListRow(title, { onChange(!checked) }) { PhoneSwitch(checked, onChange) }
}

/** Asks before something that cannot be taken back. */
@Composable
internal fun ConfirmSheet(question: String, confirm: String, onConfirm: () -> Unit, onDismiss: () -> Unit) {
    BottomSheet(onDismiss) {
        Text(
            question, Modifier.padding(start = 10.dp, end = 10.dp, bottom = 18.dp),
            fontSize = 17.sp, fontWeight = FontWeight.Medium,
        )
        MainButton(
            confirm,
            {
                onDismiss()
                onConfirm()
            },
            Modifier.fillMaxWidth(),
        )
        SoftButton(phoneString(R.string.mobile_details_cancel), onDismiss, Modifier.fillMaxWidth().padding(top = 8.dp))
    }
}
