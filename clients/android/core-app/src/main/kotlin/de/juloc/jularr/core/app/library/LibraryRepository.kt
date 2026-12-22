package de.juloc.jularr.core.app.library

import de.juloc.jularr.core.api.catalog.TvCatalogV1Client
import de.juloc.jularr.core.app.grid.TitlePage
import de.juloc.jularr.core.app.grid.marked
import de.juloc.jularr.core.app.grid.wantedLanguages
import de.juloc.jularr.core.app.home.libraryCard
import de.juloc.jularr.core.app.media.Answer
import de.juloc.jularr.core.app.media.Languages
import de.juloc.jularr.core.app.media.LoadError
import de.juloc.jularr.core.app.media.Rights
import de.juloc.jularr.core.app.media.ask

private const val PAGE_SIZE = 42

class LibraryRepository(
    private val api: TvCatalogV1Client,
    private val rights: () -> Rights,
    private val languages: suspend () -> Languages,
) {
    suspend fun page(query: LibraryQuery, page: Int): Answer<TitlePage> {
        if (!rights().canRead) return Answer.Failed(LoadError.NotAllowed)
        return ask {
            val rows = api.libraryFiltered(page, PAGE_SIZE, query.filters(), null, query.sort.id).items
            val wanted = wantedLanguages(languages)
            TitlePage(rows.mapNotNull(::libraryCard).map { it.marked(wanted) }, rows.size == PAGE_SIZE)
        }
    }

    /** The genres of the chosen type; empty when the server did not answer. */
    suspend fun genres(query: LibraryQuery): List<String> =
        ask { api.libraryGenres(query.typeFilters()) }.valueOrNull().orEmpty()
}
