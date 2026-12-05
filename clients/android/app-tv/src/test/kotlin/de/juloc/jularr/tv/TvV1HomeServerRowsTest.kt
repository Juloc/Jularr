package de.juloc.jularr.tv

import de.juloc.jularr.core.api.catalog.TvDiscoverItemV1
import de.juloc.jularr.core.api.catalog.TvDiscoverScopeV1
import de.juloc.jularr.core.api.catalog.TvDiscoverShelfV1
import org.junit.Assert.assertEquals
import org.junit.Test

class TvV1HomeServerRowsTest {
    private val movies = TvDiscoverScopeV1("movies", 1, null, false, listOf(1, 2, 3, 4))

    @Test
    fun theServersRowsChooseTheFeeds() {
        val shelves = listOf(1, 2, 3).map { feed -> TvDiscoverShelfV1("movies", feed, listOf(item(feed)), emptyList()) }
        val wanted = setOf("movies" to 3)
        val feeds = tvV1HomeVideoFeeds(listOf(movies), shelves) { scope, feed -> (scope.slug to feed) in wanted }
        assertEquals(listOf("movies:3"), feeds.map { it.key })
    }

    @Test
    fun withoutServerRowsTheAppKeepsItsFourFeeds() {
        val shelves = listOf(1, 2, 3, 4).map { feed -> TvDiscoverShelfV1("movies", feed, listOf(item(feed)), emptyList()) }
        assertEquals(4, tvV1HomeVideoFeeds(listOf(movies), shelves).size)
    }

    private fun item(feed: Int) = TvDiscoverItemV1(
        mediaTypeId = 1, tmdbId = null, workId = feed.toLong(), title = "Title $feed", releaseYear = null, overview = null,
        posterUrl = null, backdropUrl = null, mediaStateTypeId = 1, plexUrl = null, rating = null, trailerKey = null,
    )
}
