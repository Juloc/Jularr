package de.juloc.jularr.core.app

import de.juloc.jularr.core.app.media.FilterYears
import de.juloc.jularr.core.app.media.YearSpan
import de.juloc.jularr.core.app.media.YearText
import de.juloc.jularr.core.app.media.firstGenreIdOfWord
import de.juloc.jularr.core.app.media.genreIdOfWord
import de.juloc.jularr.core.app.media.sameGenres
import de.juloc.jularr.core.app.media.yearText
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class FilterWordsTest {
    @Test
    fun theYearChoicesAreCountedFromToday() {
        assertEquals(
            listOf(
                YearSpan.of(2026), YearSpan.of(2025), YearSpan(2020, 2029), YearSpan(2010, 2019), YearSpan(2000, 2009),
                YearSpan(1990, 1999), YearSpan(to = 1989),
            ),
            FilterYears.choices(2026),
        )
        assertEquals(listOf(YearSpan.of(2030), YearSpan.of(2029), YearSpan(2030, 2039)), FilterYears.choices(2030).take(3))
    }

    @Test
    fun aThumbAtAnEndLeavesThatEndOpen() {
        assertEquals(1950..2027, FilterYears.thumbs(YearSpan(), 2026))
        assertEquals(2020..2027, FilterYears.thumbs(YearSpan(2020, 2029), 2026))
        assertEquals(1950..1950, FilterYears.thumbs(YearSpan(to = 1940), 2026))
        assertEquals(YearSpan(), FilterYears.span(1950..2027, 2026))
        assertEquals(YearSpan(from = 2015), FilterYears.span(2015..2027, 2026))
        assertEquals(YearSpan(2012, 2018), FilterYears.span(2012..2018, 2026))
    }

    @Test
    fun aDragTakesTheNearerThumbAndStopsAtTheOther() {
        assertTrue(FilterYears.takesFirst(1950..2027, 1960, toLater = true))
        assertFalse(FilterYears.takesFirst(1950..2027, 2020, toLater = false))
        assertTrue(FilterYears.takesFirst(2000..2000, 2000, toLater = false))
        assertFalse(FilterYears.takesFirst(2000..2000, 2000, toLater = true))
        assertEquals(2010..2010, FilterYears.moved(1990..2010, first = true, year = 2020))
        assertEquals(1990..1990, FilterYears.moved(1990..2010, first = false, year = 1980))
    }

    @Test
    fun aSpanIsSaidByWhatItIs() {
        assertEquals(YearText.Any, yearText(YearSpan()))
        assertEquals(YearText.Decade(2020), yearText(YearSpan(2020, 2029)))
        assertEquals(YearText.Single(2026), yearText(YearSpan.of(2026)))
        assertEquals(YearText.From(2015), yearText(YearSpan(from = 2015)))
        assertEquals(YearText.To(1999), yearText(YearSpan(to = 1999)))
        assertEquals(YearText.Older, yearText(FilterYears.older))
        assertEquals(YearText.Between(2012, 2018), yearText(YearSpan(2012, 2018)))
    }

    @Test
    fun genreWordsOfEitherLanguageMeanOneGenre() {
        assertEquals(3, genreIdOfWord("Komödie"))
        assertEquals(3, genreIdOfWord("Comedy"))
        assertNull(genreIdOfWord("Food"))
        assertNull(genreIdOfWord("Action & Adventure"))
        assertEquals(1, firstGenreIdOfWord("Action & Adventure"))
        assertEquals(listOf(listOf("Comedy", "Komödie"), listOf("Food")), sameGenres(listOf("Comedy", "Food", "Komödie")))
    }
}
