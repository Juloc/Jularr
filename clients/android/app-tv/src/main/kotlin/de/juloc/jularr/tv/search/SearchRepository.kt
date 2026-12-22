package de.juloc.jularr.tv.search

import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.catalog.TvCatalogV1Client
import de.juloc.jularr.core.api.catalog.TvDiscoverFilterQueryV1
import de.juloc.jularr.core.model.InstanceCapabilities
import de.juloc.jularr.tv.TvContentFilter
import de.juloc.jularr.tv.TvLanguages
import de.juloc.jularr.tv.TvV1ClientFlow
import de.juloc.jularr.tv.home.HomeCard
import de.juloc.jularr.tv.home.HomeFormat
import de.juloc.jularr.tv.home.HomeTarget
import de.juloc.jularr.tv.home.libraryCard
import de.juloc.jularr.tv.home.catalogCard
import de.juloc.jularr.tv.home.discoverCard
import de.juloc.jularr.tv.home.includes
import de.juloc.jularr.tv.tvCardMark
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitAll
import kotlinx.coroutines.coroutineScope
import org.json.JSONException
import java.io.IOException

/**
 * Asks the server. Without a text it reads the whole catalog through Discover's filter; with a text the server only has a
 * text search (it takes no genre or country), so that is read and then narrowed by year and ordered by what the cards carry.
 * What is in the library comes first, and it is still found when the catalogs outside do not answer.
 */
internal class SearchRepository(
    private val api: TvCatalogV1Client,
    private val flow: TvV1ClientFlow,
    private val capabilities: InstanceCapabilities,
    /** The viewer's wanted languages; null where the app cannot ask. */
    private val languages: (suspend () -> TvLanguages?)? = null,
) : SearchSource {
    private var wanted: TvLanguages? = null
    private var languagesKnown = false
    private var libraryLanguages: Map<Long, HomeCard>? = null

    override val canRemember: Boolean
        get() = capabilities.hasModule("Library") && capabilities.hasPermission("profile.watchlist.update")

    private val canRead: Boolean
        get() = capabilities.hasModule("Library") && capabilities.hasPermission("profile.media.read")

    override suspend fun options(): Map<SearchScope, SearchOptions> = coroutineScope {
        SearchScope.entries.map { scope ->
            async {
                try {
                    api.discoverFilterOptions(scope.slug)?.let { scope to SearchOptions(it.genreIds, it.countryCodes, it.sortIds) }
                } catch (cancel: CancellationException) {
                    throw cancel
                } catch (_: Exception) {
                    null // Without its options a scope is simply asked.
                }
            }
        }.awaitAll().filterNotNull().toMap()
    }

    override suspend fun page(query: String, filters: SearchFilters, page: Int, options: Map<SearchScope, SearchOptions>): SearchPage = translate {
        if (!canRead) throw SearchException(SearchError.NotAllowed)
        coroutineScope {
            val text = query.trim()
            val own = async { if (text.isEmpty()) emptyList() else libraryCards(text, filters.type) }
            val marks = async { knownLanguages() }
            val found = if (text.isEmpty()) browse(filters, page, options) else textSearch(text, filters, page, own.await())
            val known = marks.await() + byWork(own.await())
            found.copy(cards = found.cards.map { mark(it, known) })
        }
    }

    private suspend fun browse(filters: SearchFilters, page: Int, options: Map<SearchScope, SearchOptions>): SearchPage = coroutineScope {
        val answers = SearchLogic.scopesFor(filters, options).map { scope -> async { runCatching { scopePage(scope, filters, page) } } }.awaitAll()
        if (answers.isNotEmpty() && answers.all { it.isFailure }) {
            val own = ownTitles(filters, page)
            if (own.cards.isNotEmpty()) {
                answered(answers, enough = true) // Still throws when the account is no longer signed in.
                return@coroutineScope own
            }
        }
        val parts = answered(answers)
        SearchPage(SearchLogic.merge(parts, filters.effectiveSort), parts.any { it.isNotEmpty() })
    }

    /** The library as the answer to an empty search while no catalog outside answers. It knows no genre ids and no countries. */
    private suspend fun ownTitles(filters: SearchFilters, page: Int): SearchPage {
        if (filters.genre != null || filters.country != null) return SearchPage(emptyList(), false)
        val slice = try {
            flow.videoPage(page, null, filters.type)
        } catch (cancel: CancellationException) {
            throw cancel
        } catch (_: Exception) {
            return SearchPage(emptyList(), false)
        }
        val cards = SearchLogic.inYear(slice.items.mapNotNull(::libraryCard), filters.year)
        return SearchPage(SearchLogic.sorted(cards, filters.effectiveSort), slice.hasMore, onlyOwn = true)
    }

    private suspend fun scopePage(scope: SearchScope, filters: SearchFilters, page: Int): List<HomeCard> {
        val result = api.discoverFiltered(
            TvDiscoverFilterQueryV1(
                scopeSlug = scope.slug,
                page = page,
                sortId = filters.sort?.takeIf { it != SortId.POPULARITY },
                genreIds = listOfNotNull(filters.genre),
                countryCode = filters.country,
                yearFrom = filters.year,
                yearTo = filters.year,
            ),
        )
        return result.items.map { discoverCard("search:${scope.slug}:${it.workId}", it, scope.format) } +
            result.catalogItems.map { catalogCard("search:${scope.slug}:${it.workId}:${it.seasonNumber}", it, scope.format) }
    }

    private suspend fun textSearch(text: String, filters: SearchFilters, page: Int, library: List<HomeCard>): SearchPage = coroutineScope {
        val type = filters.type
        val video = if (type == TvContentFilter.ANIME) null else async {
            runCatching {
                api.discoverSearch(text, mediaType(type), page).filter { it.mediaTypeId == MOVIE || it.mediaTypeId == SERIES }
                    .map { discoverCard("search:${it.mediaTypeId}:${it.workId}", it, HomeFormat.of(it.mediaTypeId, null)) }
            }
        }
        // The anime search has no pages: it answers once.
        val anime = if (page == 1 && (type == TvContentFilter.ALL || type == TvContentFilter.ANIME)) async {
            runCatching { api.discoverCatalogSearch(SERIES, text, ANIME_SUBTYPE).map { catalogCard("search:anime:${it.workId}:${it.seasonNumber}", it, HomeFormat.ANIME) } }
        } else null
        val own = if (page == 1) library.filter { type.includes(it.format) } else emptyList()
        val videoAnswer = video?.await()
        val answers = listOfNotNull(videoAnswer, anime?.await())
        val outside = answered(answers, enough = own.isNotEmpty())
        val joined = SearchLogic.withLibraryFirst(own, outside, filters.effectiveSort)
        SearchPage(
            SearchLogic.inYear(joined, filters.year),
            videoAnswer?.getOrNull().orEmpty().isNotEmpty(),
            onlyOwn = answers.isNotEmpty() && answers.all { it.isFailure },
        )
    }

    /** One catalog that fails does not hide what the others found; only when nothing answered is it an error. */
    private fun answered(parts: List<Result<List<HomeCard>>>, enough: Boolean = false): List<List<HomeCard>> {
        val failures = parts.mapNotNull { it.exceptionOrNull() }
        failures.firstOrNull { it is CancellationException || (it as? AppApiException)?.statusCode == UNAUTHORIZED }?.let { throw it }
        if (failures.isNotEmpty() && failures.size == parts.size && !enough) throw failures.first()
        return parts.map { it.getOrDefault(emptyList()) }
    }

    /** Discover cards say nothing of languages; a title in the library takes them from its library card, as on Home. */
    private suspend fun knownLanguages(): Map<Long, HomeCard> {
        if (!languagesKnown) {
            wanted = try { languages?.invoke() } catch (cancel: CancellationException) { throw cancel } catch (_: Exception) { null }
            languagesKnown = true
        }
        return libraryLanguages ?: byWork(libraryCards(null)).also { libraryLanguages = it }
    }

    private fun byWork(cards: List<HomeCard>): Map<Long, HomeCard> =
        cards.mapNotNull { card -> (card.target as? HomeTarget.Work)?.let { it.workId to card } }.toMap()

    private suspend fun libraryCards(text: String?, type: TvContentFilter = TvContentFilter.ALL): List<HomeCard> = try {
        flow.videoPage(1, text, type).items.mapNotNull(::libraryCard)
    } catch (cancel: CancellationException) {
        throw cancel
    } catch (_: Exception) {
        emptyList()
    }

    private fun mark(card: HomeCard, library: Map<Long, HomeCard>): HomeCard {
        val workId = (card.target as? HomeTarget.Work)?.workId
        val source = library[workId] ?: card
        return card.copy(
            audioLanguages = source.audioLanguages,
            subtitleLanguages = source.subtitleLanguages,
            mark = tvCardMark(card.inLibrary, source.audioLanguages, source.subtitleLanguages, wanted),
        )
    }

    override suspend fun rememberedState(workId: Long): Boolean? = settle { api.work(workId).isWatchlisted }

    override suspend fun setRemembered(workId: Long, remembered: Boolean): Boolean? = settle {
        check(api.setWatchlisted(workId, remembered)) { "The server did not confirm the change." }
        remembered
    }

    private suspend fun <T> settle(block: suspend () -> T): T? = try {
        block()
    } catch (cancel: CancellationException) {
        throw cancel
    } catch (_: Exception) {
        null
    }

    private fun mediaType(type: TvContentFilter): Int? = when (type) {
        TvContentFilter.MOVIES -> MOVIE
        TvContentFilter.SERIES -> SERIES
        else -> null
    }

    private suspend fun <T> translate(block: suspend () -> T): T = try {
        block()
    } catch (cancel: CancellationException) {
        throw cancel
    } catch (failed: SearchException) {
        throw failed
    } catch (failure: AppApiException) {
        throw SearchException(if (failure.statusCode == UNAUTHORIZED) SearchError.Unauthorized else SearchError.Unreachable, failure)
    } catch (failure: IOException) {
        throw SearchException(SearchError.Unreachable, failure)
    } catch (failure: JSONException) {
        throw SearchException(SearchError.Unreachable, failure)
    } catch (failure: IllegalStateException) {
        throw SearchException(SearchError.Unreachable, failure)
    } catch (failure: IllegalArgumentException) {
        throw SearchException(SearchError.Unreachable, failure)
    }

    private companion object {
        const val UNAUTHORIZED = 401
        const val MOVIE = 1
        const val SERIES = 2
        const val ANIME_SUBTYPE = 1
    }
}
