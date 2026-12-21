package de.juloc.jularr.tv.home

import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class HomeFirstScreenTest {
    private val withContinue = HomeData(
        layout = serverLayout,
        continueItems = (10L..20L).map { continueCardOf(it) },
        taste = listOf(tasteOf("series", HomeFormat.SERIES, 2, 4)),
    )

    @Test
    fun theHeroBackdropComesFirstThenAtMostEightCardsOfTheFirstRowAtTheirSize() {
        val images = HomeFirstScreen.images(withContinue, dayMillis = 0)
        assertEquals(HomeImage("/backdrop/2", HomeDimens.HeroBackdropWidth, HomeDimens.HeroHeight), images.first())
        val cards = images.drop(1)
        assertEquals(8, cards.size)
        assertEquals("/poster/10", cards.first().url)
        assertTrue(cards.all { it.width == HomeDimens.WideWidth })
    }

    @Test
    fun withoutAnythingKnownThereAreNoPictures() {
        assertTrue(HomeFirstScreen.images(HomeData(), dayMillis = 0).isEmpty())
    }

    @Test
    fun cardsWithoutAPictureAreLeftOut() {
        val data = HomeData(layout = serverLayout, continueItems = listOf(continueCardOf(10).copy(imageUrl = null), continueCardOf(11)))
        assertEquals(listOf("/poster/11"), HomeFirstScreen.images(data, dayMillis = 0).map { it.url })
    }
}
