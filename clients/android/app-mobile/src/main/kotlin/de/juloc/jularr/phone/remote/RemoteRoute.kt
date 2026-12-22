package de.juloc.jularr.phone.remote

import android.content.res.Configuration
import androidx.activity.compose.BackHandler
import androidx.compose.foundation.background
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawingPadding
import androidx.compose.foundation.layout.width
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.unit.dp
import de.juloc.jularr.R
import de.juloc.jularr.core.app.remote.RemoteSession
import de.juloc.jularr.phone.player.PreviewSheets
import de.juloc.jularr.phone.session.CurrentAccount
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.SegmentedChoice
import de.juloc.jularr.phone.ui.StatusPicture
import de.juloc.jularr.phone.ui.ToastLine
import de.juloc.jularr.phone.ui.phoneString

private const val PLAYBACK = 0
private const val CONTROL = 1

/** Connects the remote page with the account. */
@Composable
internal fun RemoteRoute(account: CurrentAccount, session: RemoteSession) {
    val remote = account.remote
    val playback = session.playback
    val state = playback?.state
    var chosen by rememberSaveable { mutableStateOf<Int?>(null) }
    var typing by rememberSaveable { mutableStateOf(false) }
    var switching by remember { mutableStateOf(false) }
    var panel by remember { mutableStateOf<RemotePanel?>(null) }
    val textValue = state?.textValue
    // Chosen once the TV's state is known, so the tab does not jump later; a new start shows the playback.
    LaunchedEffect(playback != null, remote.launching) {
        if (remote.launching) chosen = PLAYBACK
        else if (chosen == null && playback != null) chosen = if (playback.state.onPlayer) PLAYBACK else CONTROL
    }
    LaunchedEffect(textValue == null) { if (textValue == null) typing = false }
    BackHandler { if (typing) typing = false else remote.closePage() }
    DisposableEffect(Unit) {
        StatusPicture.cover()
        onDispose { StatusPicture.uncover() }
    }
    val assetId = state?.mediaAssetId
    val previews by produceState<PreviewSheets?>(null, assetId) { value = assetId?.let { remote.previews(it) } }

    Box(Modifier.fillMaxSize().background(Phone.colors.background).pointerInput(Unit) { detectTapGestures { } }) {
        Column(Modifier.fillMaxSize().safeDrawingPadding()) {
            val typingNow = typing && textValue != null
            val landscape = LocalConfiguration.current.orientation == Configuration.ORIENTATION_LANDSCAPE
            val tab = chosen ?: CONTROL
            val tabs: @Composable (Modifier) -> Unit = { place ->
                SegmentedChoice(
                    listOf(phoneString(R.string.mobile_remote_playback), phoneString(R.string.mobile_remote_control)),
                    tab, { chosen = it }, place,
                )
            }
            RemoteHeader(
                session.followed?.name.orEmpty(), onClose = remote::closePage, onSwitch = { switching = true },
                tabs = if (landscape && !typingNow) ({ tabs(Modifier.width(320.dp)) }) else null,
            )
            if (typing && textValue != null) {
                TypingRoute(account, textValue)
            } else {
                if (!landscape) tabs(Modifier.padding(horizontal = 40.dp))
                if (tab == PLAYBACK) {
                    PlaybackTab(remote, playback?.takeIf { it.state.onPlayer }, previews) { panel = it }
                } else {
                    ControlTab(
                        paused = state?.onPlayer == true && !state.isPlaying,
                        canType = textValue != null,
                        onKey = { remote.send("key", key = it) },
                        onType = { typing = true },
                    )
                }
            }
        }
        val trouble = when {
            session.unreachable -> R.string.mobile_remote_unreachable
            session.followed?.isAllowed == false -> R.string.mobile_remote_turned_off
            else -> null
        }
        if (trouble != null) {
            ToastLine(phoneString(trouble), Modifier.align(Alignment.BottomCenter).safeDrawingPadding(), PhoneIcons.Offline)
        }
    }
    if (switching) {
        TvSheet(remote, onDismiss = { switching = false }, onPick = {
            remote.openPage(it)
            chosen = null
            typing = false
        })
    }
    val open = panel
    if (open != null && state != null && state.onPlayer) {
        RemotePanelSheet(remote, open, playback, previews) { panel = null }
    }
}
