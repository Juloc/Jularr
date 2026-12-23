package de.juloc.jularr.core.app.search

import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.catalog.TvCatalogV1Client
import de.juloc.jularr.core.api.catalog.TvDiscoverFilterQueryV1
import de.juloc.jularr.core.app.grid.marked
import de.juloc.jularr.core.app.grid.wantedLanguages
import de.juloc.jularr.core.app.home.HomeCard
import de.juloc.jularr.core.app.home.catalogCard
import de.juloc.jularr.core.app.home.discoverCard
import de.juloc.jularr.core.app.home.libraryCard
import de.juloc.jularr.core.app.library.videoFilters
import de.juloc.jularr.core.app.media.Answer
import de.juloc.jularr.core.app.media.ContentFilter
import de.juloc.jularr.core.app.media.Languages
import de.juloc.jularr.core.app.media.LoadError
import de.juloc.jularr.core.app.media.MediaTypes
import de.juloc.jularr.core.app.media.Rights
import de.juloc.jularr.core.app.media.TitleFormat
import de.juloc.jularr.core.app.media.ask
import de.juloc.jularr.core.app.media.includes
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitAll
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.joinAll
import kotlinx.coroutines.selects.select
import kotlinx.coroutines.withTimeoutOrNull

private const val PAGE_SIZE = 42
/** A type that answers later than this is left out of the popular page. */
private const val PATIENCE_MS = 8_000L
/** Types that answer within this time of each other are shown mixed. */
private const val GATHER_MS = 300L
private const val UNAUTHORIZED = 401

data class SearchResults(
    val cards: List<HomeCard>,
    val hasMore: Boolean,
    /** No catalog outside answered: these are only the viewer's own titles. */
    val onlyOwn: Boolean = false,
)

/**
 * Without a text it reads the popular titles through Discover's filter; with a text the server only has a text search, so
 * that is read and narrowed by year. What is in the library comes first, and it is still found when the catalogs outside do
 * not answer.
 */
class SearchRepository(
    private val api: TvCatalogV1Client,
    private val rights: () -> Rights,
    private val languages: suspend () -> Languages,
    private val patienceMs: Long = PATIENCE_MS,
) {
    private var libraryLanguages: Map<Long, HomeCard>? = null

    /** A scope that does not say is simply asked. */
    suspend fun genres(): ScopeGenres = coroutineScope {
        SearchScope.entries.map { scope ->
            async { ask { api.discoverFilterOptions(scope.slug)?.genreIds }.valueOrNull()?.let { scope to it } }
        }.awaitAll().filterNotNull().toMap()
    }

    /**
     * Without a text, [onPart] is told the page so far as the types answer; what it was told stays in place and later types
     * follow behind.
     */
    suspend fun page(
        query: String,
        filters: SearchFilters,
        page: Int,
        genres: ScopeGenres,
        onPart: (List<HomeCard>) -> Unit = {},
    ): Answer<SearchResults> {
        if (!rights().canRead) return Answer.Failed(LoadError.NotAllowed)
        return ask {
            coroutineScope {
                val text = query.trim()
                val own = async { if (text.isEmpty()) emptyList() else libraryCards(text, filters.type) }
                val known = async { knownByWork() }
                val wanted = async { wantedLanguages(languages) }
                suspend fun marked(cards: List<HomeCard>): List<HomeCard> {
                    val byWork = known.await() + own.await().associateBy { it.workId }
                    val wantedNow = wanted.await()
                    return cards.map { card ->
                        val source = byWork[card.workId] ?: card
                        card.copy(audioLanguages = source.audioLanguages, subtitleLanguages = source.subtitleLanguages)
                            .marked(wantedNow)
                    }
                }
                val found = if (text.isEmpty()) {
                    popular(filters, page, genres) { onPart(marked(it)) }
                } else {
                    textSearch(text, filters, page, own.await())
                }
                found.copy(cards = marked(found.cards))
            }
        }
    }

    private suspend fun popular(
        filters: SearchFilters,
        page: Int,
        genres: ScopeGenres,
        onPart: suspend (List<HomeCard>) -> Unit,
    ): SearchResults = coroutineScope {
        val asked = scopesFor(filters, genres).map { scope ->
            async { within(patienceMs) { scopePage(scope, filters, page) } }
        }
        // What arrives nearly together is mixed; a later type follows behind and never moves what is on screen.
        var outside = emptyList<HomeCard>()
        var waiting = asked
        while (waiting.isNotEmpty()) {
            select { waiting.forEach { answer -> answer.onJoin {} } }
            withTimeoutOrNull(GATHER_MS) { waiting.joinAll() }
            val (ready, late) = waiting.partition { it.isCompleted }
            waiting = late
            val cards = interleave(ready.map { it.await().getOrDefault(emptyList()) })
            if (cards.isNotEmpty()) {
                outside = (outside + cards).distinctBy { it.workId }
                onPart(outside)
            }
        }
        val answers = asked.awaitAll()
        val parts = answers.map { it.getOrDefault(emptyList()) }
        rethrowSignedOut(answers)
        // A server without a catalog outside, or one that does not answer, still has its own titles.
        if (outside.isEmpty() && page == 1 && filters.genre == null) {
            val own = inYear(libraryCards(null, filters.type), filters.year)
            if (own.isNotEmpty()) return@coroutineScope SearchResults(own, hasMore = false, onlyOwn = true)
        }
        if (answers.isNotEmpty() && answers.all { it.isFailure }) throw answers.first().exceptionOrNull()!!
        SearchResults(outside, hasMore = parts.any { it.isNotEmpty() })
    }

    private suspend fun scopePage(scope: SearchScope, filters: SearchFilters, page: Int): List<HomeCard> {
        val result = api.discoverFiltered(
            TvDiscoverFilterQueryV1(
                scopeSlug = scope.slug, page = page, genreIds = listOfNotNull(filters.genre),
                yearFrom = filters.year, yearTo = filters.year,
            ),
        )
        return result.items.map { discoverCard("search:${scope.slug}:${it.workId}", it, scope.format) } +
            result.catalogItems.map { catalogCard("search:${scope.slug}:${it.workId}:${it.seasonNumber}", it, scope.format) }
    }

    private suspend fun textSearch(text: String, filters: SearchFilters, page: Int, library: List<HomeCard>): SearchResults =
        coroutineScope {
            val type = filters.type
            val video = if (type == ContentFilter.ANIME) null else async {
                runCatching {
                    api.discoverSearch(text, mediaType(type), page)
                        .filter { MediaTypes.isVideo(it.mediaTypeId) }
                        .map { discoverCard("search:${it.mediaTypeId}:${it.workId}", it, TitleFormat.of(it.mediaTypeId, null)) }
                }
            }
            // The anime search has no pages: it answers once.
            val anime = if (page == 1 && (type == ContentFilter.ALL || type == ContentFilter.ANIME)) async {
                runCatching {
                    api.discoverCatalogSearch(MediaTypes.SERIES, text, MediaTypes.ANIME)
                        .map { catalogCard("search:anime:${it.workId}:${it.seasonNumber}", it, TitleFormat.ANIME) }
                }
            } else null
            val own = if (page == 1) library.filter { type.includes(it.format) } else emptyList()
            val videoAnswer = video?.await()
            val answers = listOfNotNull(videoAnswer, anime?.await())
            rethrowSignedOut(answers)
            val failed = answers.isNotEmpty() && answers.all { it.isFailure }
            if (failed && own.isEmpty()) throw answers.first().exceptionOrNull()!!
            SearchResults(
                inYear(withLibraryFirst(own, answers.map { it.getOrDefault(emptyList()) }), filters.year),
                hasMore = videoAnswer?.getOrNull().orEmpty().isNotEmpty(),
                onlyOwn = failed,
            )
        }

    /** runCatching also catches a cancellation and a lost sign-in; both must pass on. */
    private fun rethrowSignedOut(answers: List<Result<*>>) {
        answers.mapNotNull { it.exceptionOrNull() }
            .firstOrNull { it is CancellationException || (it as? AppApiException)?.statusCode == UNAUTHORIZED }
            ?.let { throw it }
    }

    /** Discover cards say nothing of languages; a title in the library takes them from its library card. */
    private suspend fun knownByWork(): Map<Long, HomeCard> =
        libraryLanguages ?: libraryCards(null, ContentFilter.ALL).associateBy { it.workId }.also { libraryLanguages = it }

    private suspend fun libraryCards(text: String?, type: ContentFilter): List<HomeCard> =
        ask { api.libraryFiltered(1, PAGE_SIZE, videoFilters(type), text, null).items.mapNotNull(::libraryCard) }
            .valueOrNull().orEmpty()

    private fun mediaType(type: ContentFilter): Int? = when (type) {
        ContentFilter.MOVIES -> MediaTypes.MOVIE
        ContentFilter.SERIES -> MediaTypes.SERIES
        else -> null
    }
}
