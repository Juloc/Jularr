package de.juloc.jularr.core.app.home

import de.juloc.jularr.core.app.media.CardMark
import de.juloc.jularr.core.app.media.CoverFact
import de.juloc.jularr.core.app.media.CoverUnits
import de.juloc.jularr.core.app.media.Languages
import de.juloc.jularr.core.app.media.TitleFormat
import de.juloc.jularr.core.app.request.Request

sealed interface HomeTitle {
    data class Server(val text: String) : HomeTitle
    data class Known(val kind: Kind) : HomeTitle {
        enum class Kind { CONTINUE, REQUESTED, SERIES, MOVIES, RECENT, TOP_TEN, FOR_YOU }
    }
}

/** What a card opens. A Work id is never a media asset id. */
sealed interface HomeTarget {
    val workId: Long

    data class Work(override val workId: Long) : HomeTarget
    data class Resume(override val workId: Long, val mediaAssetId: Long) : HomeTarget
}

/** Where a viewer stopped; the words come from resources when it is shown. */
data class HomeResume(val season: String?, val episode: String?, val minutesLeft: Long?)

data class HomeCard(
    val key: String,
    val title: String,
    val imageUrl: String?,
    val backdropUrl: String?,
    val overview: String?,
    val year: Int?,
    val rating: Double?,
    val format: TitleFormat,
    val inLibrary: Boolean,
    val target: HomeTarget,
    val progress: Float? = null,
    val resume: HomeResume? = null,
    val audioLanguages: List<String> = emptyList(),
    val subtitleLanguages: List<String> = emptyList(),
    /** Derived from the languages and the viewer's preference whenever Home is built; never stored. */
    val mark: CardMark = CardMark.None,
    val request: Request? = null,
    /** Only when the card's own list says them; never stored. */
    val units: CoverUnits? = null,
    val watchlisted: Boolean? = null,
) {
    val workId: Long get() = target.workId
    val fact: CoverFact get() = CoverFact(workId, units, watchlisted)
}

enum class HomeRowStyle { WIDE, POSTER, TOP_TEN }

data class HomeRow(val key: String, val title: HomeTitle, val style: HomeRowStyle, val cards: List<HomeCard>, val paged: Boolean = false)

/** One row the server asks for; [title] is null when the app names the row itself. */
data class HomeServerRow(val kind: String, val title: String?, val scopeSlug: String?, val feedTypeId: Int?)

/** Which rows exist and in what order. */
data class HomeLayout(val rows: List<HomeServerRow>) {
    companion object {
        /** For a server that does not describe its Home. */
        val Basic = HomeLayout(listOf("continue", "recent", "series", "movies").map { HomeServerRow(it, null, null, null) })
    }
}

data class HomeFeed(val key: String, val scopeSlug: String, val feedTypeId: Int, val format: TitleFormat, val cards: List<HomeCard>)

/** One type's part of the profile's own "for you" row. */
data class HomeTasteShelf(val scopeSlug: String, val cards: List<HomeCard>)

/** Everything Home is built from. Nothing shows before [layout] is known, so rows never appear above rows already shown. */
data class HomeData(
    val layout: HomeLayout? = null,
    val library: List<HomeCard> = emptyList(),
    val continueItems: List<HomeCard> = emptyList(),
    val feeds: List<HomeFeed> = emptyList(),
    val taste: List<HomeTasteShelf> = emptyList(),
    /** The profile's requests, already marked; never stored. */
    val requested: List<HomeCard> = emptyList(),
    val languages: Languages? = null,
) {
    /**
     * A partial answer only adds or replaces feeds by key; only the final answer drops feeds the server no longer has.
     * A feed whose provider did not answer ([failed]) stays as it was known.
     */
    fun withFeeds(incoming: List<HomeFeed>, final: Boolean, failed: Set<String> = emptySet()): HomeData {
        if (final) return copy(feeds = incoming + feeds.filter { old -> old.key in failed && incoming.none { it.key == old.key } })
        val byKey = incoming.associateBy { it.key }
        val known = feeds.map { byKey[it.key] ?: it }
        return copy(feeds = known + incoming.filter { new -> feeds.none { it.key == new.key } })
    }
}
