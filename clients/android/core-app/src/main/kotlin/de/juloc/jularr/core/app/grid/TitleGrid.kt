package de.juloc.jularr.core.app.grid

import de.juloc.jularr.core.app.home.HomeCard
import de.juloc.jularr.core.app.media.Answer
import de.juloc.jularr.core.app.media.Languages
import de.juloc.jularr.core.app.media.LoadError
import de.juloc.jularr.core.app.media.ask
import de.juloc.jularr.core.app.media.cardMark
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch

/** One page of titles as the server answered it. */
data class TitlePage(val cards: List<HomeCard>, val hasMore: Boolean)

data class GridState(
    val cards: List<HomeCard> = emptyList(),
    /** The first page is on its way. */
    val loading: Boolean = true,
    val loadingMore: Boolean = false,
    /** The last question failed; known cards stay. */
    val error: LoadError? = null,
    val hasMore: Boolean = false,
)

/**
 * A list of titles that is read page by page. A new question cancels the running one; a title two pages name is shown once.
 * Use on one thread.
 */
class TitleGrid(private val scope: CoroutineScope, private val load: suspend (page: Int) -> Answer<TitlePage>) {
    private val mutable = MutableStateFlow(GridState())
    val state: StateFlow<GridState> = mutable.asStateFlow()

    private var pages = 0
    private var job: Job? = null

    /** The cards before the page being appended; null while none is. */
    private var before: List<HomeCard>? = null

    /** Asks from the first page; with [keepCards] the old cards stay until the answer is there. */
    fun restart(keepCards: Boolean = false) {
        job?.cancel()
        pages = 0
        before = null
        mutable.update { GridState(cards = if (keepCards) it.cards else emptyList()) }
        job = scope.launch { append(1, replace = true) }
    }

    fun loadMore() {
        if (job?.isActive == true || !mutable.value.hasMore) return
        mutable.update { it.copy(loadingMore = true, error = null) }
        job = scope.launch { append(pages + 1, replace = false) }
    }

    fun retry() {
        if (pages == 0) restart() else loadMore()
    }

    /** Reads the shown pages again and swaps them in only when all answered. */
    fun refresh() {
        if (job?.isActive == true) return
        if (pages == 0) return restart(keepCards = true)
        job = scope.launch {
            val cards = mutableListOf<HomeCard>()
            var hasMore = false
            for (page in 1..pages) {
                when (val answer = load(page)) {
                    is Answer.Failed -> return@launch mutable.update { it.copy(error = answer.error) }
                    is Answer.Ok -> {
                        cards += answer.value.cards
                        hasMore = answer.value.hasMore
                    }
                }
                if (!hasMore) break
            }
            mutable.value = GridState(cards.distinctBy { it.workId }, loading = false, hasMore = hasMore)
        }
    }

    /** For [load]: what of its page is there already. The rest follows behind it. */
    fun show(part: List<HomeCard>) {
        val kept = before ?: return
        mutable.update {
            it.copy(cards = (kept + part).distinctBy { card -> card.workId }, loading = false, loadingMore = true)
        }
    }

    fun cancel() {
        job?.cancel()
    }

    private suspend fun append(page: Int, replace: Boolean) {
        val kept = if (replace) emptyList() else mutable.value.cards
        before = kept
        val answer = load(page)
        before = null
        when (answer) {
            is Answer.Failed -> mutable.update { it.copy(loading = false, loadingMore = false, error = answer.error) }
            is Answer.Ok -> {
                pages = page
                mutable.value = GridState(
                    (kept + answer.value.cards).distinctBy { card -> card.workId },
                    loading = false, hasMore = answer.value.hasMore,
                )
            }
        }
    }
}

/** The viewer's wanted languages; null when the server did not tell. */
suspend fun wantedLanguages(languages: suspend () -> Languages): Languages? = ask { languages() }.valueOrNull()

fun HomeCard.marked(wanted: Languages?): HomeCard =
    copy(mark = cardMark(inLibrary, audioLanguages, subtitleLanguages, wanted))
