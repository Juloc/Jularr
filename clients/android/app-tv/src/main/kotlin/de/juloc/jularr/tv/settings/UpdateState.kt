package de.juloc.jularr.tv.settings

import de.juloc.jularr.core.update.UpdateCheckResult
import java.io.File

/** FileProvider authority declared for app-tv in AndroidManifest.xml. */
internal const val TvUpdateFileProviderAuthority = "de.juloc.jularr.tv.fileprovider"

/** Where the TV self-update (#490) stands, on top of the shared `core-update` results. */
internal sealed interface TvUpdateState {
    data object Idle : TvUpdateState
    data object Checking : TvUpdateState
    data object UpToDate : TvUpdateState
    data class Available(val info: UpdateCheckResult.UpdateAvailable) : TvUpdateState
    data class Downloading(val info: UpdateCheckResult.UpdateAvailable, val bytesRead: Long, val totalBytes: Long) : TvUpdateState
    data class ReadyToInstall(val info: UpdateCheckResult.UpdateAvailable, val apkFile: File) : TvUpdateState
    data class Failed(val message: String) : TvUpdateState
}

internal sealed interface TvUpdateEvent {
    data object Check : TvUpdateEvent
    data class Checked(val result: UpdateCheckResult) : TvUpdateEvent
    data object Download : TvUpdateEvent
    data class Progress(val bytesRead: Long, val totalBytes: Long) : TvUpdateEvent
    data class Downloaded(val apkFile: File) : TvUpdateEvent
    data class Failed(val message: String) : TvUpdateEvent
    data object Cancel : TvUpdateEvent
    data object Later : TvUpdateEvent
}

/** The one place the update moves on; an event that does not fit the state changes nothing. */
internal fun TvUpdateState.on(event: TvUpdateEvent): TvUpdateState = when (event) {
    TvUpdateEvent.Check -> if (this is TvUpdateState.Checking || this is TvUpdateState.Downloading) this else TvUpdateState.Checking
    is TvUpdateEvent.Checked -> if (this != TvUpdateState.Checking) this else when (val result = event.result) {
        UpdateCheckResult.UpToDate -> TvUpdateState.UpToDate
        is UpdateCheckResult.UpdateAvailable -> TvUpdateState.Available(result)
        is UpdateCheckResult.Error -> TvUpdateState.Failed(result.message)
    }
    TvUpdateEvent.Download -> if (this is TvUpdateState.Available) TvUpdateState.Downloading(info, 0L, info.apkAsset.sizeBytes) else this
    is TvUpdateEvent.Progress -> if (this is TvUpdateState.Downloading) copy(bytesRead = event.bytesRead, totalBytes = event.totalBytes) else this
    is TvUpdateEvent.Downloaded -> if (this is TvUpdateState.Downloading) TvUpdateState.ReadyToInstall(info, event.apkFile) else this
    is TvUpdateEvent.Failed -> if (this is TvUpdateState.Idle) this else TvUpdateState.Failed(event.message)
    TvUpdateEvent.Cancel -> if (this is TvUpdateState.Downloading) TvUpdateState.Available(info) else this
    TvUpdateEvent.Later -> if (this is TvUpdateState.Available) TvUpdateState.Idle else this
}

/** Share of the download done, 0 to 1; 0 while the size is unknown. */
internal fun downloadShare(bytesRead: Long, totalBytes: Long): Float =
    if (totalBytes <= 0) 0f else (bytesRead.toFloat() / totalBytes).coerceIn(0f, 1f)

internal fun megabytes(bytes: Long): Long = (bytes + 512 * 1024) / (1024 * 1024)

/** The first line of the release notes that says something, without Markdown marks. */
internal fun releaseNote(body: String?): String? = body?.lineSequence()
    ?.map { it.trim() }
    ?.filterNot { it.startsWith("#") }
    ?.map { it.trimStart('-', '*', ' ') }
    ?.firstOrNull { it.isNotBlank() }
