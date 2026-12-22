package de.juloc.jularr.tv.grid

import de.juloc.jularr.core.api.AppApiException
import kotlinx.coroutines.CancellationException
import org.json.JSONException
import java.io.IOException

private const val UNAUTHORIZED = 401

/** Turns what the API client can throw into the one error a list page shows. */
internal suspend fun <T> gridRequest(block: suspend () -> T): T = try {
    block()
} catch (cancel: CancellationException) {
    throw cancel
} catch (failed: GridException) {
    throw failed
} catch (failure: AppApiException) {
    throw GridException(if (failure.statusCode == UNAUTHORIZED) GridError.Unauthorized else GridError.Unreachable, failure)
} catch (failure: IOException) {
    throw GridException(GridError.Unreachable, failure)
} catch (failure: JSONException) {
    throw GridException(GridError.Unreachable, failure)
} catch (failure: IllegalStateException) {
    throw GridException(GridError.Unreachable, failure)
} catch (failure: IllegalArgumentException) {
    throw GridException(GridError.Unreachable, failure)
}
