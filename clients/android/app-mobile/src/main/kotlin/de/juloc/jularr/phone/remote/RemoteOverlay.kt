package de.juloc.jularr.phone.remote

import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.repeatOnLifecycle
import de.juloc.jularr.phone.player.PlayerBinding
import de.juloc.jularr.phone.session.CurrentAccount
import de.juloc.jularr.phone.ui.ToastLine
import de.juloc.jularr.phone.ui.phoneString

/** The remote page when it is open, and the line that something with a TV did not work. */
@Composable
internal fun RemoteOverlay(account: CurrentAccount) {
    val session by account.remote.session.collectAsState()
    if (session.pageOpen) RemoteRoute(account, session)
    RemoteNotice(account.remote)
}

@Composable
internal fun RemoteNotice(remote: RemoteHolder) {
    val notice = remote.notice ?: return
    Box(Modifier.fillMaxSize()) {
        ToastLine(phoneString(notice), Modifier.align(Alignment.BottomCenter).navigationBarsPadding().padding(bottom = 64.dp))
    }
}

/** The player's side of the remote: the TVs for its button, and starting the running file on one of them. */
@Composable
internal fun PlayerRemote(binding: PlayerBinding) {
    val remote = binding.controller.account.remote
    val hasTv by remote.hasTv.collectAsState(false)
    LaunchedEffect(hasTv) { binding.screen.hasTv = hasTv }
    val owner = LocalLifecycleOwner.current
    LaunchedEffect(remote, owner) { owner.lifecycle.repeatOnLifecycle(Lifecycle.State.STARTED) { remote.keepTvs() } }
    if (binding.screen.tvSheet) {
        TvSheet(
            remote,
            onDismiss = { binding.screen.tvSheet = false },
            onThisPhone = {},
            onPick = {
                binding.controller.pause()
                remote.playOn(it, binding.state.assetId, onStarted = binding.host.close)
            },
        )
    }
}
