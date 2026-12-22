package de.juloc.jularr.tv.settings

import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackPreferences
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test
import java.math.BigDecimal
import java.util.Locale

class SettingsLogicTest {
    private val stored = TvV1PlaybackPreferences(
        audioLanguage = "ja", subtitleLanguage = "de", subtitleModeTypeId = 3, speed = BigDecimal("1.25"),
        autoplayNext = true, introSkipModeTypeId = 3, outroSkipModeTypeId = 2, autoplayPreviews = false,
        profileLanguage = "de", deviceQuality = 4, keepScreenOn = false, secondSubtitleLanguage = "en",
    )

    @Test fun aChangeKeepsEveryOtherStoredValue() {
        val next = PreferenceChange.autoplayNext(stored, false)
        assertEquals(stored.editable().copy(autoplayNext = false), next)
        assertEquals("en", next.secondSubtitleLanguage)
        assertEquals(false, next.keepScreenOn)
    }

    @Test fun skipChoiceSetsIntroAndCreditsTogetherAndShowsNoneWhenTheyDiffer() {
        assertNull(commonSkipMode(stored))
        val next = PreferenceChange.skip(stored, 2)
        assertEquals(2, next.introSkipModeTypeId)
        assertEquals(2, next.outroSkipModeTypeId)
    }

    @Test fun languagesAndSpeedMapToStoredValues() {
        assertNull(PreferenceChange.audio(stored, null).audioLanguage)
        assertEquals("fr", PreferenceChange.subtitleLanguage(stored, "fr").subtitleLanguage)
        assertEquals(1, PreferenceChange.subtitleMode(stored, 1).subtitleModeTypeId)
        assertEquals(BigDecimal("1.50"), PreferenceChange.speed(stored, 1.5).speed)
        assertEquals("Japanisch", languageName("ja", "de"))
        assertEquals("1,0×", speedLabel(1.0, Locale.GERMANY))
        assertEquals("1.25×", speedLabel(1.25, Locale.US))
    }

    @Test fun sectionsAndThemeFallBackWhenTheStoredValueIsUnknown() {
        assertEquals(SettingsSection.ACCOUNT, sectionOf("ACCOUNT"))
        assertEquals(SettingsSection.APPEARANCE, sectionOf("GONE"))
        assertEquals(SettingsSection.APPEARANCE, sectionOf(null))
        assertEquals("#f1f1f4", themeOf(false, "#000000", false).accent)
        assertEquals("#22c3b4", themeOf(true, "#22c3b4", true).accent)
    }

    @Test fun checkAgeAndWatchTimePickTheUnit() {
        val now = 100_000_000_000L
        assertEquals(CheckAge.Never, checkAge(0, now))
        assertEquals(CheckAge.JustNow, checkAge(now - 30_000, now))
        assertEquals(CheckAge.Minutes(5), checkAge(now - 5 * 60_000, now))
        assertEquals(CheckAge.Hours(2), checkAge(now - 2 * 3_600_000, now))
        assertEquals(CheckAge.Days(3), checkAge(now - 3 * 86_400_000L, now))
        assertEquals(59L to false, watchedParts(59 * 60_000L))
        assertEquals(38L to true, watchedParts(38 * 3_600_000L + 1))
        assertNull(sessionDay("not a date", Locale.US))
        assertEquals("December 12, 2026", sessionDay("2026-12-12T10:00:00+00:00", Locale.US))
    }
}
