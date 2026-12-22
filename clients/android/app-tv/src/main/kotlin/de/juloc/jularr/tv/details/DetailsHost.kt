package de.juloc.jularr.tv.details

import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.remember
import de.juloc.jularr.core.api.catalog.TvCatalogV1Client
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackExtrasClient
import de.juloc.jularr.core.model.InstanceCapabilities
import de.juloc.jularr.tv.TvLanguages
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel

/**
 * The pages of the titles the viewer has just been on, so coming back from the player, a person or a related title shows the page
 * as it was and only refreshes progress. The oldest is dropped past [MAX_KEPT]; all go with the server, account or rights.
 */
internal class DetailsModels(private val repository: DetailsRepository) {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private val kept = LinkedHashMap<Long, DetailsViewModel>()

    fun of(workId: Long): DetailsViewModel {
        val known = kept.remove(workId) ?: DetailsViewModel(workId, repository, scope)
        kept[workId] = known
        while (kept.size > MAX_KEPT) {
            val oldest = kept.keys.first()
            kept.remove(oldest)?.close()
        }
        return known
    }

    /** What "play" on a card starts, without building the page. */
    suspend fun toPlay(workId: Long): DetailsState = repository.toPlay(workId)

    /** "Load only" and "load and play" of a card's menu; false when the server did not take the request. */
    suspend fun request(workId: Long): Boolean = repository.requestDefault(workId) is DetailsPart.Requested

    fun close() {
        kept.values.forEach(DetailsViewModel::close)
        kept.clear()
        scope.cancel()
    }

    private companion object {
        const val MAX_KEPT = 6
    }
}

@Composable
internal fun rememberDetailsModels(
    serverOrigin: String,
    account: String?,
    catalog: TvCatalogV1Client,
    capabilities: InstanceCapabilities,
    playbackExtras: TvV1PlaybackExtrasClient,
): DetailsModels {
    val models = remember(serverOrigin, account, capabilities, catalog) {
        DetailsModels(
            DetailsRepository(
                catalog, capabilities,
                languages = {
                    val preferences = playbackExtras.preferences()
                    TvLanguages.of(preferences.audioLanguage, preferences.subtitleLanguage, preferences.profileLanguage)
                },
            ),
        )
    }
    DisposableEffect(models) { onDispose { models.close() } }
    return models
}
