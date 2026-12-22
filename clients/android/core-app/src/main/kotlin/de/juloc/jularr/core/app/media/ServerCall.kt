package de.juloc.jularr.core.app.media

import de.juloc.jularr.core.api.AppApiException
import kotlinx.coroutines.CancellationException
import org.json.JSONException
import java.io.IOException

/** Why something could not be shown. */
enum class LoadError { Unauthorized, NotAllowed, Unreachable, Unavailable }

/** What the server said to one question. */
sealed interface Answer<out T> {
    data class Ok<T>(val value: T) : Answer<T>
    data class Failed(val error: LoadError) : Answer<Nothing>

    fun valueOrNull(): T? = (this as? Ok<T>)?.value
}

/** Asks the server; a cancellation passes on, everything that can go wrong becomes an [Answer.Failed]. */
suspend fun <T> ask(block: suspend () -> T): Answer<T> = try {
    Answer.Ok(block())
} catch (cancel: CancellationException) {
    throw cancel
} catch (failure: AppApiException) {
    Answer.Failed(if (failure.statusCode == UNAUTHORIZED) LoadError.Unauthorized else LoadError.Unreachable)
} catch (_: IOException) {
    Answer.Failed(LoadError.Unreachable)
} catch (_: JSONException) {
    Answer.Failed(LoadError.Unreachable)
} catch (_: IllegalStateException) {
    Answer.Failed(LoadError.Unreachable)
} catch (_: IllegalArgumentException) {
    Answer.Failed(LoadError.Unreachable)
}

private const val UNAUTHORIZED = 401
