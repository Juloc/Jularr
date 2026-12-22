package de.juloc.jularr.tv.settings

import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.platform.LocalContext
import de.juloc.jularr.core.update.AppVariant
import de.juloc.jularr.core.update.UpdateCheckResult
import de.juloc.jularr.core.update.UpdateDownloadResult
import de.juloc.jularr.core.update.UpdateInstall
import de.juloc.jularr.core.update.UpdateManager
import de.juloc.jularr.core.update.UpdatePreferences
import de.juloc.jularr.tv.BuildConfig
import de.juloc.jularr.tv.R
import de.juloc.jularr.tv.tvString
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.io.File

/** What the Updates section shows and can do. */
internal class TvUpdates(
    val state: TvUpdateState,
    val checksEnabled: Boolean,
    val lastCheckedAtMillis: Long,
    val canInstallPackages: Boolean,
    val toggleChecks: () -> Unit,
    val check: () -> Unit,
    val download: () -> Unit,
    val cancel: () -> Unit,
    val later: () -> Unit,
    val install: () -> Unit,
)

/** The app's self-update, held by the settings page so a download goes on while the viewer changes sections. */
@Composable
internal fun rememberTvUpdates(checkOnOpen: Boolean): TvUpdates {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    val manager = remember { UpdateManager() }
    val preferences = remember { UpdatePreferences(context.applicationContext) }
    var checksEnabled by remember { mutableStateOf(preferences.checksEnabled) }
    var lastChecked by remember { mutableStateOf(preferences.lastCheckedAtMillis) }
    var state by remember { mutableStateOf<TvUpdateState>(TvUpdateState.Idle) }
    var downloadJob by remember { mutableStateOf<Job?>(null) }
    val installPermission = rememberLauncherForActivityResult(ActivityResultContracts.StartActivityForResult()) {
        // Installation permission is checked again after the user returns.
    }
    val checkFailed = tvString(R.string.tv_settings_update_check_failed)
    val downloadFailed = tvString(R.string.tv_settings_update_download_failed)
    val checksum = tvString(R.string.tv_update_failed_checksum)
    val rejected = tvString(R.string.tv_settings_update_rejected)

    fun check() {
        val next = state.on(TvUpdateEvent.Check)
        if (next == state) return
        state = next
        lastChecked = System.currentTimeMillis()
        preferences.lastCheckedAtMillis = lastChecked
        scope.launch {
            state = try {
                val result = withContext(Dispatchers.IO) { manager.checkForUpdate(BuildConfig.VERSION_NAME, AppVariant.Tv) }
                state.on(TvUpdateEvent.Checked(result))
            } catch (cancel: CancellationException) {
                throw cancel
            } catch (failure: Exception) {
                state.on(TvUpdateEvent.Failed(failure.message ?: checkFailed))
            }
        }
    }

    // The per-device toggle is respected: check once when Settings opens if the last answer is old. Never download or install unasked.
    LaunchedEffect(checksEnabled) {
        // Opened from the home screen's update hint: look at once, so the update is ready to download.
        if (checkOnOpen || checksEnabled && UpdatePreferences.isCheckDue(preferences.lastCheckedAtMillis)) check()
    }

    fun download() {
        val info = (state as? TvUpdateState.Available)?.info ?: return
        state = state.on(TvUpdateEvent.Download)
        val destination = File(context.cacheDir, "updates/${info.apkAsset.name}")
        downloadJob = scope.launch {
            val event = try {
                val result = withContext(Dispatchers.IO) {
                    val job = currentCoroutineContext()
                    manager.downloadAndVerify(info, destination) { bytesRead, totalBytes ->
                        // The download reads in one blocking loop; this is where a cancel reaches it.
                        if (!job.isActive) throw CancellationException()
                        state = state.on(TvUpdateEvent.Progress(bytesRead, totalBytes))
                    }
                }
                when (result) {
                    is UpdateDownloadResult.Success -> TvUpdateEvent.Downloaded(result.file)
                    UpdateDownloadResult.ChecksumMismatch -> TvUpdateEvent.Failed(checksum)
                    is UpdateDownloadResult.Failed -> TvUpdateEvent.Failed(result.message)
                }
            } catch (cancel: CancellationException) {
                throw cancel
            } catch (failure: Exception) {
                TvUpdateEvent.Failed(failure.message ?: downloadFailed)
            }
            state = state.on(event)
        }
    }

    fun install() {
        val ready = state as? TvUpdateState.ReadyToInstall ?: return
        if (!UpdateInstall.matchesInstalledPackageAndSigner(context, ready.apkFile)) {
            ready.apkFile.delete()
            state = state.on(TvUpdateEvent.Failed(rejected))
            return
        }
        if (UpdateInstall.canInstallPackages(context)) {
            context.startActivity(UpdateInstall.installIntent(context, ready.apkFile, TvUpdateFileProviderAuthority))
        } else {
            installPermission.launch(UpdateInstall.manageUnknownAppSourcesIntent(context))
        }
    }

    return TvUpdates(
        state = state,
        checksEnabled = checksEnabled,
        lastCheckedAtMillis = lastChecked,
        canInstallPackages = UpdateInstall.canInstallPackages(context),
        toggleChecks = {
            checksEnabled = !checksEnabled
            preferences.checksEnabled = checksEnabled
        },
        check = ::check,
        download = ::download,
        cancel = {
            downloadJob?.cancel()
            state = state.on(TvUpdateEvent.Cancel)
        },
        later = {
            // "Later" is kept, so this version is not offered again on the home screen.
            (state as? TvUpdateState.Available)?.let { preferences.dismissedVersion = it.info.version }
            state = state.on(TvUpdateEvent.Later)
        },
        install = ::install,
    )
}
