package de.juloc.jularr.phone.settings

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import de.juloc.jularr.R
import de.juloc.jularr.phone.ui.Accents
import de.juloc.jularr.phone.ui.GroupLabel
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.PhoneAccent
import de.juloc.jularr.phone.ui.PhoneCard
import de.juloc.jularr.phone.ui.PhoneSettings
import de.juloc.jularr.phone.ui.SegmentedChoice
import de.juloc.jularr.phone.ui.ThemeChoice
import de.juloc.jularr.phone.ui.ThemeMode
import de.juloc.jularr.phone.ui.isLightLook
import de.juloc.jularr.phone.ui.phoneString

/** The order of the segmented choice. */
private val Modes = listOf(ThemeMode.PHONE, ThemeMode.DARK, ThemeMode.LIGHT)

internal fun modeName(mode: ThemeMode): Int = when (mode) {
    ThemeMode.PHONE -> R.string.mobile_look_phone
    ThemeMode.DARK -> R.string.mobile_look_dark
    ThemeMode.LIGHT -> R.string.mobile_look_light
}

private fun accentName(index: Int): Int = when (index) {
    0 -> R.string.mobile_accent_white
    1 -> R.string.mobile_accent_blue
    2 -> R.string.mobile_accent_violet
    3 -> R.string.mobile_accent_teal
    4 -> R.string.mobile_accent_pink
    else -> R.string.mobile_accent_amber
}

/** Colour of the app on this phone; a change shows at once. */
@Composable
internal fun AppearancePage(onBack: () -> Unit) {
    val context = LocalContext.current
    val look = ThemeChoice.look
    val light = isLightLook(look)
    SettingsPage(phoneString(R.string.mobile_settings_appearance), onBack) {
        GroupLabel(phoneString(R.string.mobile_look_mode))
        SegmentedChoice(
            Modes.map { phoneString(modeName(it)) },
            Modes.indexOf(look.mode),
            { ThemeChoice.save(context, look.copy(mode = Modes[it])) },
        )
        GroupLabel(phoneString(R.string.mobile_look_accent))
        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
            Accents.forEachIndexed { index, hex ->
                val chosen = hex == look.accent
                val color: Color = PhoneAccent.of(hex, light)
                val name = phoneString(accentName(index))
                Box(
                    Modifier.size(48.dp).clip(CircleShape)
                        .selectable(chosen, role = Role.RadioButton) { ThemeChoice.save(context, look.copy(accent = hex)) }
                        .semantics { contentDescription = name },
                    contentAlignment = Alignment.Center,
                ) {
                    Box(
                        Modifier.size(48.dp).border(2.dp, if (chosen) color else Color.Transparent, CircleShape)
                            .padding(5.dp).clip(CircleShape).background(color).border(1.dp, Phone.colors.soft, CircleShape),
                    )
                }
            }
        }
        PhoneCard {
            SwitchRow(phoneString(R.string.mobile_look_less_motion), PhoneSettings.lessMotion) {
                PhoneSettings.chooseLessMotion(context, it)
            }
        }
    }
}
