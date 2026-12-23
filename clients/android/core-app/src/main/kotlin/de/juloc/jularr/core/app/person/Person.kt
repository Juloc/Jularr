package de.juloc.jularr.core.app.person

import de.juloc.jularr.core.api.catalog.TvCatalogV1Client
import de.juloc.jularr.core.api.catalog.TvWorkCardV1
import de.juloc.jularr.core.app.media.CardMark
import de.juloc.jularr.core.app.media.CoverFact
import de.juloc.jularr.core.app.media.CoverUnits
import de.juloc.jularr.core.app.media.Languages
import de.juloc.jularr.core.app.media.MediaTypes
import de.juloc.jularr.core.app.media.cardMark
import kotlinx.coroutines.async
import kotlinx.coroutines.coroutineScope

data class PersonTitle(
    val workId: Long,
    val title: String,
    val imageUrl: String?,
    val available: Boolean,
    val mark: CardMark,
    val units: CoverUnits? = null,
    val watchlisted: Boolean? = null,
) {
    val fact: CoverFact get() = CoverFact(workId, units, watchlisted)
}

/** A person's titles: what is in the library first, then everything else they are credited for. */
data class PersonRows(val inLibrary: List<PersonTitle>, val more: List<PersonTitle>)

/** [rows] is null while the titles are still on their way. */
data class PersonData(val name: String, val imageUrl: String?, val rows: PersonRows?)

/** The roles of the server's PersonRole enum, in its numbering. */
enum class PersonRole {
    Actor, Guest, Director, Writer, Music, Idea, Author, Illustrator, Art, Developer, Voice, Translator;

    companion object {
        fun of(id: Int): PersonRole? = entries.getOrNull(id - 1)
    }
}

/** Films and series only; a title is in the library when at least one of its files is there. */
fun personRows(works: List<TvWorkCardV1>, languages: Languages?): PersonRows {
    val titles = works.distinctBy { it.id }.filter { MediaTypes.isVideo(it.mediaTypeId) }.map { work ->
        val there = work.availableUnits > 0
        PersonTitle(
            work.id, work.title, work.posterUrl, there, cardMark(there, work.audioLanguages, work.subtitleLanguages, languages),
            CoverUnits(work.availabilityStateId, work.availableUnits, work.monitoredUnits), work.isWatchlisted,
        )
    }
    val (inLibrary, more) = titles.partition { it.available }
    return PersonRows(inLibrary, more)
}

/**
 * The person first, as their titles can take the server a while; then the titles so far after each page. A failure is
 * thrown, and what [onPart] was told before it stays.
 */
suspend fun loadPerson(
    api: TvCatalogV1Client,
    personId: Long,
    languages: suspend () -> Languages?,
    onPart: (PersonData) -> Unit,
) = coroutineScope {
    val wanted = async { languages() }
    val person = api.person(personId)
    onPart(PersonData(person.name, person.imageUrl, rows = null))
    val works = mutableListOf<TvWorkCardV1>()
    for (page in 1..MAX_PAGES) {
        val result = api.personWorks(personId, page, PAGE_SIZE)
        works += result.items
        val last = result.items.size < PAGE_SIZE || page == MAX_PAGES
        val rows = personRows(works, wanted.await())
        // A page without a film or series shows nothing yet; the placeholders stay for the next one.
        if (last || rows.inLibrary.isNotEmpty() || rows.more.isNotEmpty()) {
            onPart(PersonData(person.name, person.imageUrl, rows))
        }
        if (last) break
    }
}

private const val PAGE_SIZE = 100
/** Nobody is credited for more titles than this shows. */
private const val MAX_PAGES = 5
