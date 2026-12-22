package de.juloc.jularr.tv.library

import de.juloc.jularr.core.api.catalog.TvCatalogV1Client
import de.juloc.jularr.core.model.InstanceCapabilities
import de.juloc.jularr.tv.TvLanguages
import de.juloc.jularr.tv.grid.GridError
import de.juloc.jularr.tv.grid.GridException
import de.juloc.jularr.tv.grid.GridItem
import de.juloc.jularr.tv.grid.GridPage
import de.juloc.jularr.tv.grid.GridSource
import de.juloc.jularr.tv.grid.gridRequest
import de.juloc.jularr.tv.home.libraryCard
import de.juloc.jularr.tv.tvCardMark
import kotlinx.coroutines.CancellationException

/** What the Library and Favorites pages share: their rights, the viewer's languages for the marks and remembering. */
internal abstract class TitleListRepository<F>(
    protected val api: TvCatalogV1Client,
    private val capabilities: InstanceCapabilities,
    /** The viewer's wanted languages; null where the app cannot ask. */
    private val languages: (suspend () -> TvLanguages?)?,
) : GridSource<F> {
    private var wanted: TvLanguages? = null
    private var languagesKnown = false

    override val canRemember: Boolean
        get() = capabilities.hasModule("Library") && capabilities.hasPermission("profile.watchlist.update")

    protected fun ensureReadable() {
        if (!capabilities.hasModule("Library") || !capabilities.hasPermission("profile.media.read")) throw GridException(GridError.NotAllowed)
    }

    protected suspend fun wanted(): TvLanguages? {
        if (!languagesKnown) {
            wanted = try { languages?.invoke() } catch (cancel: CancellationException) { throw cancel } catch (_: Exception) { null }
            languagesKnown = true
        }
        return wanted
    }

    override suspend fun setRemembered(workId: Long, remembered: Boolean): Boolean? = try {
        check(api.setWatchlisted(workId, remembered)) { "The server did not confirm the change." }
        remembered
    } catch (cancel: CancellationException) {
        throw cancel
    } catch (_: Exception) {
        null
    }
}

/** GET /api/v1/library: only titles with a file, filtered and ordered by the server. */
internal class LibraryRepository(
    api: TvCatalogV1Client,
    capabilities: InstanceCapabilities,
    languages: (suspend () -> TvLanguages?)? = null,
) : TitleListRepository<LibraryFilter>(api, capabilities, languages) {
    override suspend fun page(filter: LibraryFilter, page: Int): GridPage = gridRequest {
        ensureReadable()
        val result = api.libraryFiltered(page = page, pageSize = PAGE_SIZE, filters = LibraryLogic.query(filter), sortTypeId = filter.sort.id)
        val languages = wanted()
        val items = result.items.mapNotNull { work ->
            libraryCard(work)?.let { card ->
                GridItem(card.copy(mark = tvCardMark(true, card.audioLanguages, card.subtitleLanguages, languages)), work.isWatchlisted)
            }
        }
        GridPage(items, result.items.size == PAGE_SIZE)
    }

    override suspend fun options(filter: LibraryFilter): List<String> = try {
        api.libraryGenres(LibraryLogic.types(filter.type))
    } catch (cancel: CancellationException) {
        throw cancel
    } catch (_: Exception) {
        emptyList() // Without its genres the page just has no genre pill.
    }

    private companion object {
        /** Seven cards to a row, so a page ends a row. */
        const val PAGE_SIZE = 42
    }
}
