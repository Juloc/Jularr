package de.juloc.jularr.tv.library

import de.juloc.jularr.core.api.catalog.TvCatalogV1Filters
import de.juloc.jularr.tv.TvContentFilter
import org.junit.Assert.assertEquals
import org.junit.Test

class LibraryLogicTest {
    @Test fun eachTypePillAsksForItsWorksAndNoChoiceForAllThree() {
        assertEquals(TvCatalogV1Filters(mediaTypeIds = listOf(1)), LibraryLogic.types(TvContentFilter.MOVIES))
        assertEquals(TvCatalogV1Filters(mediaTypeIds = listOf(2)), LibraryLogic.types(TvContentFilter.SERIES))
        assertEquals(TvCatalogV1Filters(mediaSubtypeIds = listOf(1)), LibraryLogic.types(TvContentFilter.ANIME))
        assertEquals(TvCatalogV1Filters(mediaTypeIds = listOf(1, 2), mediaSubtypeIds = listOf(1)), LibraryLogic.types(TvContentFilter.ALL))
    }

    @Test fun genreWatchedAndSortGoToTheServer() {
        val query = LibraryLogic.query(LibraryFilter(TvContentFilter.SERIES, genre = "Drama", seen = LibrarySeen.UNSEEN))
        assertEquals(TvCatalogV1Filters(mediaTypeIds = listOf(2), progressStateId = 1, genres = listOf("Drama")), query)
        assertEquals(3, LibraryLogic.query(LibraryFilter(seen = LibrarySeen.SEEN)).progressStateId)
        assertEquals(listOf(1, 2, 3), LibrarySort.entries.map { it.id })
    }

    @Test fun choosingTheTypeAgainTakesItOffAndAnotherTypeDropsTheGenre() {
        val series = LibraryFilter().withType(TvContentFilter.SERIES).copy(genre = "Drama")
        assertEquals(LibraryFilter(type = TvContentFilter.ALL), series.withType(TvContentFilter.SERIES))
        assertEquals(LibraryFilter(type = TvContentFilter.ANIME), series.withType(TvContentFilter.ANIME))
    }
}
