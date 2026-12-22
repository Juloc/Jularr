package de.juloc.jularr.phone.settings

import de.juloc.jularr.core.api.catalog.TvCatalogV1Client
import de.juloc.jularr.core.api.tvlegacy.TvV1LegacyFeaturesClient
import de.juloc.jularr.core.app.media.Answer
import de.juloc.jularr.core.app.media.ask
import de.juloc.jularr.core.app.settings.StatisticsRange
import de.juloc.jularr.core.app.settings.WatchNumbers
import de.juloc.jularr.core.app.settings.watchNumbers
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitAll
import kotlinx.coroutines.cancel
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch

internal data class TopTitle(val workId: Long, val title: String, val imageUrl: String?)

internal data class StatisticsUi(
    val range: StatisticsRange = StatisticsRange.WEEK,
    val loading: Boolean = true,
    val failed: Boolean = false,
    val numbers: WatchNumbers? = null,
    val top: List<TopTitle> = emptyList(),
)

internal class StatisticsViewModel(private val api: TvV1LegacyFeaturesClient, private val catalog: TvCatalogV1Client) {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private val mutable = MutableStateFlow(StatisticsUi())
    val state: StateFlow<StatisticsUi> = mutable.asStateFlow()
    private var job: Job? = null

    fun show(range: StatisticsRange) {
        job?.cancel()
        mutable.value = StatisticsUi(range)
        job = scope.launch {
            val answer = ask { api.statistics(range.days) }
            if (answer !is Answer.Ok) {
                mutable.value = StatisticsUi(range, loading = false, failed = true)
                return@launch
            }
            val numbers = watchNumbers(answer.value)
            // The statistics carry no pictures; a title that cannot be read shows without one.
            val top = coroutineScope {
                answer.value.topWorks.map { work ->
                    async {
                        TopTitle(work.workId, work.title, ask { catalog.work(work.workId).posterUrl }.valueOrNull())
                    }
                }.awaitAll()
            }
            mutable.value = StatisticsUi(range, loading = false, numbers = numbers, top = top)
        }
    }

    fun close() = scope.cancel()
}
