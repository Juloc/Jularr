package de.juloc.jularr.core.player

import androidx.media3.common.C
import androidx.media3.common.util.UnstableApi
import androidx.media3.datasource.HttpDataSource
import androidx.media3.exoplayer.upstream.DefaultLoadErrorHandlingPolicy
import androidx.media3.exoplayer.upstream.LoadErrorHandlingPolicy

/** Waits about a minute for a lost connection or a 503; every other error keeps Media3's own, quick verdict. */
@UnstableApi
internal class PatientLoadErrorPolicy : DefaultLoadErrorHandlingPolicy() {
    // The loader asks this without the error, so it allows the long case; [getRetryDelayMsFor] ends the others early.
    override fun getMinimumLoadableRetryCount(dataType: Int): Int = CONNECTION_RETRIES

    override fun getRetryDelayMsFor(loadErrorInfo: LoadErrorHandlingPolicy.LoadErrorInfo): Long {
        val usual = super.getRetryDelayMsFor(loadErrorInfo)
        if (usual == C.TIME_UNSET) return usual
        val error = loadErrorInfo.exception
        val patient = when (error) {
            is HttpDataSource.InvalidResponseCodeException -> error.responseCode == 503
            is HttpDataSource.InvalidContentTypeException -> false
            else -> error is HttpDataSource.HttpDataSourceException
        }
        if (patient) return connectionRetryDelayMs(loadErrorInfo.errorCount) ?: C.TIME_UNSET
        val usualRetries = super.getMinimumLoadableRetryCount(loadErrorInfo.mediaLoadData.dataType)
        return if (loadErrorInfo.errorCount > usualRetries) C.TIME_UNSET else usual
    }
}
