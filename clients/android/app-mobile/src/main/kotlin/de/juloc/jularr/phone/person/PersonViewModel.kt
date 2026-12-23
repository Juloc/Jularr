package de.juloc.jularr.phone.person

import de.juloc.jularr.core.api.catalog.TvCatalogV1Client
import de.juloc.jularr.core.app.media.Answer
import de.juloc.jularr.core.app.media.Languages
import de.juloc.jularr.core.app.media.ask
import de.juloc.jularr.core.app.person.PersonData
import de.juloc.jularr.core.app.person.loadPerson
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch

/** [data] is null until the person arrived; [failed] with no rows is a load that did not work. */
internal data class PersonState(val data: PersonData? = null, val failed: Boolean = false)

internal class PersonViewModel(
    private val personId: Long,
    private val catalog: TvCatalogV1Client,
    private val languages: suspend () -> Languages,
) {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private val mutable = MutableStateFlow(PersonState())
    val state: StateFlow<PersonState> = mutable.asStateFlow()
    private var job: Job? = null

    init {
        load()
    }

    fun load() {
        job?.cancel()
        mutable.update { it.copy(failed = false) }
        job = scope.launch {
            val answer = ask {
                loadPerson(catalog, personId, { ask { languages() }.valueOrNull() }) { data ->
                    mutable.update { it.copy(data = data) }
                }
            }
            if (answer is Answer.Failed) mutable.update { it.copy(failed = true) }
        }
    }

    fun close() = scope.cancel()
}
