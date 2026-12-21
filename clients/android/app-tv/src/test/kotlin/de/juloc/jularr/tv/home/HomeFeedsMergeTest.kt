package de.juloc.jularr.tv.home

import org.junit.Assert.assertEquals
import org.junit.Test

class HomeFeedsMergeTest {
    private val a = feedOf("movies", 1, HomeFormat.MOVIE, 1)
    private val b = feedOf("movies", 2, HomeFormat.MOVIE, 2)
    private val c = feedOf("anime", 1, HomeFormat.ANIME, 3)
    private val data = HomeData(feeds = listOf(a, b))

    @Test
    fun aPartialAnswerDoesNotRemoveFeeds() {
        assertEquals(listOf(a, b), data.withFeeds(listOf(a), final = false).feeds)
        assertEquals(listOf(a, b), data.withFeeds(emptyList(), final = false).feeds)
    }

    @Test
    fun aPartialAnswerReplacesByKeyAndAddsNewFeeds() {
        val newer = feedOf("movies", 1, HomeFormat.MOVIE, 9)
        assertEquals(listOf(newer, b, c), data.withFeeds(listOf(c, newer), final = false).feeds)
    }

    @Test
    fun onlyTheFinalAnswerRemovesFeedsTheServerNoLongerHas() {
        assertEquals(listOf(c), data.withFeeds(listOf(c), final = true).feeds)
    }

    @Test
    fun aFeedWhoseProviderFailedStaysEvenInTheFinalAnswer() {
        assertEquals(listOf(c, b), data.withFeeds(listOf(c), final = true, failed = setOf(b.key)).feeds)
        assertEquals(listOf(a), data.withFeeds(listOf(a), final = true, failed = setOf(a.key)).feeds)
    }
}
