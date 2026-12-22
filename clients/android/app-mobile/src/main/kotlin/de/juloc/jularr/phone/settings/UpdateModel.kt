package de.juloc.jularr.phone.settings

import android.content.Context
import de.juloc.jularr.BuildConfig
import de.juloc.jularr.core.update.AppVariant
import de.juloc.jularr.core.update.UpdateCheckResult
import de.juloc.jularr.core.update.UpdateDownloadResult
import de.juloc.jularr.core.update.UpdateInstall
import de.juloc.jularr.core.update.UpdateManager
import de.juloc.jularr.core.update.UpdatePreferences
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.io.File

/** The FileProvider of the manifest that hands the downloaded app to the installer. */
private const val FILE_PROVIDER = "de.juloc.jularr.fileprovider"

internal sealed interface UpdateState {
    data object Idle : UpdateState
    data object Checking : UpdateState
    data object UpToDate : UpdateState
    data class Available(val info: UpdateCheckResult.UpdateAvailable) : UpdateState
    data class Downloading(val info: UpdateCheckResult.UpdateAvailable, val percent: Int) : UpdateState
    data class Ready(val info: UpdateCheckResult.UpdateAvailable, val file: File) : UpdateState
    /** The check or the download did not work; [info] is set when the download can be tried again. */
    data class Failed(val info: UpdateCheckResult.UpdateAvailable?) : UpdateState
}

/** The app's self-update. One for the process, so a download goes on while the viewer is elsewhere. */
internal class UpdateModel(private val context: Context) {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private val manager = UpdateManager()
    private val preferences = UpdatePreferences(context)
    private val mutable = MutableStateFlow<UpdateState>(UpdateState.Idle)
    val state: StateFlow<UpdateState> = mutable.asStateFlow()
    private val mutableChecked = MutableStateFlow(preferences.lastCheckedAtMillis)
    val lastChecked: StateFlow<Long> = mutableChecked.asStateFlow()
    private val mutableAutomatic = MutableStateFlow(preferences.checksEnabled)
    val automatic: StateFlow<Boolean> = mutableAutomatic.asStateFlow()
    private var job: Job? = null

    fun setAutomatic(on: Boolean) {
        preferences.checksEnabled = on
        mutableAutomatic.value = on
    }

    /** Once a day by itself, when switched on. */
    fun checkIfDue() {
        if (preferences.checksEnabled && UpdatePreferences.isCheckDue(preferences.lastCheckedAtMillis)) check()
    }

    fun check() {
        if (job?.isActive == true) return
        mutable.value = UpdateState.Checking
        val now = System.currentTimeMillis()
        preferences.lastCheckedAtMillis = now
        mutableChecked.value = now
        job = scope.launch {
            val result = try {
                withContext(Dispatchers.IO) { manager.checkForUpdate(BuildConfig.VERSION_NAME, AppVariant.Mobile) }
            } catch (cancel: CancellationException) {
                throw cancel
            } catch (_: Exception) {
                null
            }
            mutable.value = when (result) {
                is UpdateCheckResult.UpdateAvailable -> UpdateState.Available(result)
                UpdateCheckResult.UpToDate -> UpdateState.UpToDate
                else -> UpdateState.Failed(null)
            }
        }
    }

    /** Downloads and checks the file; it is offered to the installer only if it is this app, signed by the same key. */
    fun download(info: UpdateCheckResult.UpdateAvailable) {
        if (job?.isActive == true) return
        mutable.value = UpdateState.Downloading(info, 0)
        job = scope.launch {
            val destination = File(context.cacheDir, "updates/${info.apkAsset.name}")
            val result = withContext(Dispatchers.IO) {
                val downloaded = manager.downloadAndVerify(info, destination) { read, total ->
                    val percent = if (total > 0) (read * 100 / total).toInt().coerceIn(0, 100) else 0
                    mutable.value = UpdateState.Downloading(info, percent)
                }
                if (downloaded is UpdateDownloadResult.Success &&
                    !UpdateInstall.matchesInstalledPackageAndSigner(context, downloaded.file)
                ) {
                    downloaded.file.delete()
                    UpdateDownloadResult.ChecksumMismatch
                } else {
                    downloaded
                }
            }
            mutable.value = when (result) {
                is UpdateDownloadResult.Success -> UpdateState.Ready(info, result.file)
                else -> UpdateState.Failed(info)
            }
        }
    }

    /** Android asks once to allow installs from this app; after that the installer opens. */
    fun install(file: File, from: Context) {
        val intent = if (UpdateInstall.canInstallPackages(from)) {
            UpdateInstall.installIntent(from, file, FILE_PROVIDER)
        } else {
            UpdateInstall.manageUnknownAppSourcesIntent(from)
        }
        from.startActivity(intent)
    }

    companion object {
        private var instance: UpdateModel? = null

        fun of(context: Context): UpdateModel =
            instance ?: UpdateModel(context.applicationContext).also { instance = it }
    }
}
