package de.juloc.jularr.core.app.home

import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.catalog.TvCatalogV1Client
import de.juloc.jularr.core.api.catalog.TvCatalogV1Filters
import de.juloc.jularr.core.app.media.Answer
import de.juloc.jularr.core.app.media.Languages
import de.juloc.jularr.core.app.media.LoadError
import de.juloc.jularr.core.app.media.Rights
import de.juloc.jularr.core.app.media.ask
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.channels.ProducerScope
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.channelFlow
import kotlinx.coroutines.launch
import java.io.IOException

/** One piece of Home as it arrives from the server. */
sealed interface HomePart {
    data class Layout(val layout: HomeLayout) : HomePart
    data class Library(val cards: List<HomeCard>, val hasMore: Boolean) : HomePart
    data class Continue(val cards: List<HomeCard>) : HomePart
    data class Feeds(val feeds: List<HomeFeed>, val final: Boolean, val failed: Set<String> = emptySet()) : HomePart
    data class Taste(val shelves: List<HomeTasteShelf>) : HomePart
    data class SetLanguages(val languages: Languages) : HomePart
    /** Without an [essential] part Home cannot be shown right; the extras fail quietly. */
    data class Failed(val error: LoadError, val essential: Boolean) : HomePart
}

/** The data layer of Home: asks the server, nothing else. Every part loads on its own, so one failing part never hides another. */
class HomeRepository(
    private val api: TvCatalogV1Client,
    private val rights: () -> Rights,
    private val languages: suspend () -> Languages,
    private val discover: HomeDiscover = HomeDiscover(api),
) {
    fun load(): Flow<HomePart> = channelFlow {
        if (!rights().canRead) {
            send(HomePart.Failed(LoadError.NotAllowed, essential = true))
            return@channelFlow
        }
        launch { send(libraryPage(1)) }
        launch { send(continueWatching()) }
        launch {
            send(part(false) { HomePart.Taste(api.discoverTaste(TASTE_SCOPES).filter { it.genreId == null }.map(::tasteOf)) })
        }
        launch { send(part(false) { HomePart.SetLanguages(languages()) }) }
        launch { layoutAndFeeds() }
    }

    suspend fun libraryPage(page: Int): HomePart = part(true) {
        val result = api.libraryFiltered(
            page = page, pageSize = PAGE_SIZE,
            filters = TvCatalogV1Filters(mediaTypeIds = listOf(1, 2), mediaSubtypeIds = listOf(1)),
        )
        HomePart.Library(result.items.mapNotNull(::libraryCard), result.items.size == PAGE_SIZE)
    }

    suspend fun continueWatching(): HomePart = part(true) {
        HomePart.Continue(
            if (rights().canPlay) api.continueWatching().filter { it.mediaAssetTypeId == VIDEO_ASSET }.map(::continueCard)
            else emptyList(),
        )
    }

    /** Whether the server took the title out of the continue row. */
    suspend fun hideContinue(workId: Long): Boolean = ask { check(api.hideContinue(workId)) } is Answer.Ok

    private suspend fun ProducerScope<HomePart>.layoutAndFeeds() {
        val layout = part(true) { HomePart.Layout(layout()) }
        send(layout)
        if (layout !is HomePart.Layout) return
        send(
            part(false) {
                val loaded = discover.load(wanted(layout.layout)) { send(HomePart.Feeds(it, final = false)) }
                HomePart.Feeds(loaded.feeds, final = true, failed = loaded.failed)
            },
        )
    }

    private suspend fun layout(): HomeLayout {
        val rows = try {
            api.tvHome()
        } catch (cancel: CancellationException) {
            throw cancel
        } catch (failure: AppApiException) {
            if (failure.statusCode == 401) throw failure
            null
        } catch (_: IOException) {
            null
        }
        return rows?.let { list -> HomeLayout(list.map { HomeServerRow(it.kind, it.title, it.scopeSlug, it.discoverFeedTypeId) }) }
            ?: HomeLayout.Basic
    }

    private fun wanted(layout: HomeLayout): List<Pair<String, Int>> = layout.rows.mapNotNull { row ->
        val scope = row.scopeSlug
        val feed = row.feedTypeId
        if (row.kind == "discover" && scope != null && feed != null) scope to feed else null
    }

    private suspend fun part(essential: Boolean, block: suspend () -> HomePart): HomePart = when (val answer = ask(block)) {
        is Answer.Ok -> answer.value
        is Answer.Failed -> HomePart.Failed(answer.error, essential)
    }

    private companion object {
        const val VIDEO_ASSET = 1
        const val PAGE_SIZE = 100
        val TASTE_SCOPES = listOf("movies", "series", "anime")
    }
}

/** Folds one arrived part into what is known; a failed part changes nothing. */
fun HomeData.with(part: HomePart): HomeData = when (part) {
    is HomePart.Layout -> copy(layout = part.layout)
    is HomePart.Library -> copy(library = part.cards)
    is HomePart.Continue -> copy(continueItems = part.cards)
    is HomePart.Feeds -> withFeeds(part.feeds, part.final, part.failed)
    is HomePart.Taste -> copy(taste = part.shelves)
    is HomePart.SetLanguages -> copy(languages = part.languages)
    is HomePart.Failed -> this
}
