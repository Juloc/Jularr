package de.juloc.jularr.tv.home

import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.catalog.TvCatalogV1Client
import de.juloc.jularr.core.model.InstanceCapabilities
import de.juloc.jularr.tv.TvLanguages
import de.juloc.jularr.tv.TvV1ClientFlow
import de.juloc.jularr.tv.TvV1HomeDiscoverFlow
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.channels.ProducerScope
import kotlinx.coroutines.flow.channelFlow
import kotlinx.coroutines.launch
import org.json.JSONException
import java.io.IOException

/** One piece of Home as it arrives from the server. */
internal sealed interface HomePart {
    /** Feeds, taste and the watchlist are extras: when one fails, what Home already shows stays. */
    enum class Source(val essential: Boolean) {
        Layout(true), Library(true), Continue(true), Feeds(false), Taste(false), Remember(false), Languages(false)
    }

    data class Layout(val layout: HomeLayout) : HomePart
    data class Library(val cards: List<HomeCard>, val hasMore: Boolean) : HomePart
    data class Continue(val cards: List<HomeCard>) : HomePart
    data class Feeds(val feeds: List<HomeFeed>, val final: Boolean, val failed: Set<String> = emptySet()) : HomePart
    data class Taste(val shelves: List<HomeTasteShelf>) : HomePart
    data class Languages(val languages: TvLanguages) : HomePart
    data class Remembered(val workId: Long, val remembered: Boolean) : HomePart
    data class Failed(val source: Source, val error: HomeError, val more: Boolean = false) : HomePart
}

/** The data layer of Home: asks the server, nothing else. Every part is loaded on its own, so one failing part never hides another. */
internal class HomeRepository(
    private val api: TvCatalogV1Client,
    private val flow: TvV1ClientFlow,
    private val capabilities: InstanceCapabilities,
    private val discover: TvV1HomeDiscoverFlow = TvV1HomeDiscoverFlow(api),
    /** The viewer's wanted languages; null where the app cannot ask. */
    private val languages: (suspend () -> TvLanguages)? = null,
) {
    private val canReadLibrary: Boolean
        get() = capabilities.hasModule("Library") && capabilities.hasPermission("profile.media.read")

    val canRemember: Boolean
        get() = capabilities.hasModule("Library") && capabilities.hasPermission("profile.watchlist.update")

    val canRequest: Boolean
        get() = capabilities.hasModule("Requests") && capabilities.hasPermission("profile.requests.update")

    private val canPlay: Boolean
        get() = capabilities.hasModule("Playback") && capabilities.hasPermission("profile.playback")

    fun load(): Flow<HomePart> = channelFlow {
        if (!canReadLibrary) {
            send(HomePart.Failed(HomePart.Source.Library, HomeError.NotAllowed))
            return@channelFlow
        }
        launch { send(libraryPage(1)) }
        launch { send(refreshContinue()) }
        launch { send(taste()) }
        languages?.let { ask -> launch { send(settle(HomePart.Source.Languages) { HomePart.Languages(ask()) }) } }
        launch { loadLayoutAndFeeds() }
    }

    suspend fun rememberedState(workId: Long): HomePart =
        settle(HomePart.Source.Remember) { HomePart.Remembered(workId, api.work(workId).isWatchlisted) }

    suspend fun setRemembered(workId: Long, remembered: Boolean): HomePart = settle(HomePart.Source.Remember) {
        check(api.setWatchlisted(workId, remembered)) { "The server did not confirm the change." }
        HomePart.Remembered(workId, remembered)
    }

    /** Whether the server took the title out of the continue rows. */
    suspend fun hideContinue(workId: Long): Boolean = try {
        api.hideContinue(workId)
    } catch (cancel: CancellationException) {
        throw cancel
    } catch (_: AppApiException) {
        false
    } catch (_: IOException) {
        false
    }

    private suspend fun taste(): HomePart = settle(HomePart.Source.Taste) {
        HomePart.Taste(api.discoverTaste(TASTE_SCOPES).filter { it.genreId == null }.map(::tasteOf))
    }

    suspend fun libraryPage(page: Int): HomePart = settle(HomePart.Source.Library, more = page > 1) {
        val slice = flow.videoPage(page)
        HomePart.Library(slice.items.mapNotNull(::libraryCard), slice.hasMore)
    }

    suspend fun refreshContinue(): HomePart = settle(HomePart.Source.Continue) {
        HomePart.Continue(
            if (canPlay) api.continueWatching().filter { it.mediaAssetTypeId == VIDEO_ASSET }.map(::continueCard)
            else emptyList(),
        )
    }

    private suspend fun ProducerScope<HomePart>.loadLayoutAndFeeds() {
        val layout = settle(HomePart.Source.Layout) { HomePart.Layout(layout()) }
        send(layout)
        if (layout !is HomePart.Layout) return
        val result = settle(HomePart.Source.Feeds) {
            val loaded = discover.load(wanted(layout.layout)) { send(HomePart.Feeds(it.map(::feedOf), final = false)) }
            HomePart.Feeds(loaded.feeds.map(::feedOf), final = true, failed = loaded.failed)
        }
        send(result)
    }

    private suspend fun layout(): HomeLayout {
        optional { api.tvHome() }?.let { rows ->
            return HomeLayout.Server(rows.map { HomeServerRow(it.kind, it.title, it.scopeSlug, it.discoverFeedTypeId) })
        }
        val configured = if (capabilities.hasModule("HomeLayout")) {
            optional { api.homeLayout().filterNot { it.isHidden }.map { it.homeShelfTypeId } }
        } else null
        val shelves = configured ?: HomeLayout.DefaultShelves.order
        return HomeLayout.Shelves(shelves.filter { it in HomeLayout.DefaultShelves.order }.distinct())
    }

    /** The feeds the layout shows; null means the app's own four per type. Trending is loaded in any case, for the Top 10. */
    private fun wanted(layout: HomeLayout): List<Pair<String, Int>>? = when (layout) {
        is HomeLayout.Server -> layout.rows.mapNotNull { row ->
            val scope = row.scopeSlug
            val feed = row.feedTypeId
            if (row.kind == "discover" && scope != null && feed != null) scope to feed else null
        }
        is HomeLayout.Shelves -> if (HomeLayout.SHELF_DISCOVER in layout.order) null else emptyList()
    }

    private suspend fun <T> optional(block: suspend () -> T): T? = try {
        block()
    } catch (cancel: CancellationException) {
        throw cancel
    } catch (failure: AppApiException) {
        if (failure.statusCode == UNAUTHORIZED) throw failure
        null
    } catch (_: IOException) {
        null
    }

    private suspend fun settle(source: HomePart.Source, more: Boolean = false, block: suspend () -> HomePart): HomePart = try {
        block()
    } catch (cancel: CancellationException) {
        throw cancel
    } catch (failure: AppApiException) {
        HomePart.Failed(source, if (failure.statusCode == UNAUTHORIZED) HomeError.Unauthorized else HomeError.Unreachable, more)
    } catch (_: IOException) {
        HomePart.Failed(source, HomeError.Unreachable, more)
    } catch (_: JSONException) {
        HomePart.Failed(source, HomeError.Unreachable, more)
    } catch (_: IllegalStateException) {
        HomePart.Failed(source, HomeError.Unreachable, more)
    } catch (_: IllegalArgumentException) {
        HomePart.Failed(source, HomeError.Unreachable, more)
    }

    private companion object {
        const val UNAUTHORIZED = 401
        const val VIDEO_ASSET = 1
        val TASTE_SCOPES = listOf("movies", "series", "anime")
    }
}
