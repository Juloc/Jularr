package de.juloc.jularr.tv.remote

import android.os.SystemClock
import androidx.activity.ComponentActivity
import androidx.activity.compose.LocalActivity
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.ui.platform.LocalContext
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.repeatOnLifecycle
import de.juloc.jularr.core.api.playback.HttpTvRemoteV1Client
import de.juloc.jularr.core.api.playback.TvCompanionV1Client
import de.juloc.jularr.core.api.playback.TvLaunchV1
import de.juloc.jularr.tv.TvV1DeviceSession

/** The link to the phones of this account, for as long as the signed-in app is in the foreground. */
@Composable
internal fun TvRemoteHost(
    serverOrigin: String,
    deviceSession: TvV1DeviceSession,
    launches: TvCompanionV1Client,
    onLaunch: (TvLaunchV1) -> Unit,
    onHome: () -> Unit,
    onUnauthorized: () -> Unit,
) {
    val context = LocalContext.current
    val remote = remember(serverOrigin, deviceSession) { HttpTvRemoteV1Client(serverOrigin, deviceSession.authenticatedTokenStore()) }
    val allowed = remember(context) { RemoteSwitch.also { it.restore(context.applicationContext) }.allowed }
    val isAllowed by allowed.collectAsState()
    val launch by rememberUpdatedState(onLaunch)
    val unauthorized by rememberUpdatedState(onUnauthorized)
    val home by rememberUpdatedState(onHome)
    val activity = LocalActivity.current as ComponentActivity
    val steer = remember(activity) { RemoteSteer(RemoteKeys(activity) { home() }, tvRemoteBoard) }
    val owner = LocalLifecycleOwner.current
    LaunchedEffect(remote, launches, steer, isAllowed, owner) {
        val link = RemoteLink(
            remote = remote,
            oldLaunch = launches::nextLaunch,
            onCommand = steer::run,
            onLaunch = { launch(it) },
            onUnauthorized = { unauthorized() },
            now = SystemClock::elapsedRealtime,
        )
        val reporter = RemoteReporter(remote::report, onUnauthorized = { unauthorized() }, now = SystemClock::elapsedRealtime)
        owner.lifecycle.repeatOnLifecycle(Lifecycle.State.STARTED) { runRemote(isAllowed, link, reporter, tvRemoteBoard.state) }
    }
}
