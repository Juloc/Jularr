package de.juloc.jularr.phone.player

import androidx.compose.runtime.Composable
import de.juloc.jularr.R
import de.juloc.jularr.phone.settings.qualityName
import de.juloc.jularr.phone.ui.phoneString

/** The server's quality ids; 1 is "as the device is set" and shows as the original. */
private const val AUTOMATIC = 1
private const val ORIGINAL = 2
private const val HIGH = 3
private const val SAVER = 4

/** What this file plays in: the choice of this visit, else what the session applies. */
internal val PlayerState.shownQuality: Int
    get() = quality ?: appliedQuality.takeIf { it > AUTOMATIC } ?: ORIGINAL

@Composable
internal fun qualityText(state: PlayerState): String = phoneString(qualityName(state.shownQuality))

@Composable
internal fun QualityPanel(binding: PlayerBinding) {
    val chosen = binding.state.shownQuality
    listOf(
        ORIGINAL to R.string.mobile_player_quality_original_note,
        HIGH to null,
        SAVER to R.string.mobile_player_quality_saver_note,
    ).forEach { (id, note) ->
        PanelRow(
            phoneString(qualityName(id)), { binding.choices.quality(id) },
            value = note?.let { phoneString(it) }, checked = chosen == id,
        )
    }
}
