package de.juloc.jularr.phone.details

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.unit.dp
import de.juloc.jularr.R
import de.juloc.jularr.core.app.details.DetailsKind
import de.juloc.jularr.core.app.details.DetailsState
import de.juloc.jularr.core.app.details.MainAction
import de.juloc.jularr.core.app.details.PlayChoice
import de.juloc.jularr.core.app.details.action
import de.juloc.jularr.phone.ui.Flag
import de.juloc.jularr.phone.player.RoundButton
import de.juloc.jularr.phone.ui.MainButton
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.SoftButton
import de.juloc.jularr.phone.ui.Spinner
import de.juloc.jularr.phone.ui.languageName
import de.juloc.jularr.phone.ui.phoneString

/** The main button, and the second one beside it where the pictures have one. */
@Composable
internal fun DetailsButtons(state: DetailsState, callbacks: DetailsCallbacks) {
    val action = state.action
    if (action == MainAction.None) return
    val asked = state.canRequest && !state.sending
    Row(Modifier.fillMaxWidth().padding(top = 16.dp), horizontalArrangement = Arrangement.spacedBy(10.dp)) {
        val wide = Modifier.weight(1f)
        val colors = Phone.colors
        when (action) {
            MainAction.Play, MainAction.Resume -> {
                MainButton(playLabel(state), { callbacks.onPlay(state.play?.asset) }, wide, PhoneIcons.Play)
                val onTv = callbacks.onPlayOnTv
                val asset = state.play?.asset
                if (onTv != null && asset != null) TvButton { onTv(asset) }
            }
            MainAction.Request -> {
                MainButton(phoneString(R.string.mobile_details_load), { callbacks.onRequest(false) }, wide, PhoneIcons.Download, asked)
                if (state.canPlay) {
                    SoftButton(
                        phoneString(R.string.mobile_details_load_play), { callbacks.onRequest(true) },
                        Modifier.weight(1.7f), PhoneIcons.Play, asked,
                    )
                }
            }
            MainAction.Requested -> MainButton(phoneString(R.string.mobile_mark_requested), {}, wide, PhoneIcons.Check)
            MainAction.Searching -> MainButton(
                phoneString(R.string.mobile_mark_searching), {}, wide, leading = { Spinner(color = colors.onAccent) },
            )
            MainAction.Downloading -> {
                val percent = state.own?.percent ?: 0
                MainButton(
                    phoneString(R.string.mobile_details_downloading, percent), {}, wide, leading = { ProgressRing(percent) },
                )
            }
            MainAction.LoadLanguage -> state.own?.offered.orEmpty().forEachIndexed { index, code ->
                val label = phoneString(R.string.mobile_details_load_language, languageName(code))
                val flag: @Composable () -> Unit = { Flag(code, 21.dp, 14.dp) }
                if (index == 0) MainButton(label, { callbacks.onLoadLanguage(code) }, wide, enabled = asked, leading = flag)
                else SoftButton(label, { callbacks.onLoadLanguage(code) }, wide, enabled = asked, leading = flag)
            }
            MainAction.Notify -> MainButton(
                phoneString(R.string.mobile_details_notify), callbacks.onNotify, wide,
                if (state.own?.keptSearching == true) PhoneIcons.Check else PhoneIcons.Bell, asked,
            )
            MainAction.None -> Unit
        }
    }
}

/** "Weiter · S1 F3" for a series, "Weiter · noch 88 Min." for a film. */
@Composable
private fun playLabel(state: DetailsState): String {
    if (state.action != MainAction.Resume) return phoneString(R.string.mobile_play)
    val choice = state.play
    if (state.head?.kind == DetailsKind.SERIES && choice is PlayChoice.Episode) {
        val number = choice.episode.number.stripTrailingZeros().toPlainString()
        return phoneString(R.string.mobile_details_resume_place, choice.episode.season.toString(), number)
    }
    val left = state.resume?.minutesLeft ?: return phoneString(R.string.mobile_details_resume)
    return phoneString(R.string.mobile_details_resume_left, left)
}

@Composable
private fun ProgressRing(percent: Int) {
    val color = Phone.colors.onAccent
    Canvas(Modifier.size(20.dp)) {
        val stroke = Stroke(3.5.dp.toPx())
        val inset = stroke.width / 2
        val arc = androidx.compose.ui.geometry.Size(size.width - stroke.width, size.height - stroke.width)
        val at = androidx.compose.ui.geometry.Offset(inset, inset)
        drawArc(color.copy(alpha = 0.25f), 0f, 360f, false, at, arc, style = stroke)
        drawArc(color, -90f, 3.6f * percent, false, at, arc, style = stroke)
    }
}

/** The round button beside the main one: play it on a TV. */
@Composable
private fun TvButton(onClick: () -> Unit) {
    RoundButton(
        PhoneIcons.Tv, phoneString(R.string.mobile_remote_play_on), onClick, size = 46.dp,
        fill = Phone.colors.soft, tint = Phone.colors.text,
    )
}
