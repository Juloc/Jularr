package de.juloc.jularr.tv.person

import androidx.annotation.StringRes
import androidx.compose.runtime.Immutable
import de.juloc.jularr.core.api.catalog.TvCatalogV1Client
import de.juloc.jularr.core.api.catalog.TvPersonV1
import de.juloc.jularr.core.api.catalog.TvWorkCardV1
import de.juloc.jularr.tv.R
import de.juloc.jularr.tv.TvLanguages
import de.juloc.jularr.tv.details.PosterEntry
import de.juloc.jularr.tv.home.libraryCard
import de.juloc.jularr.tv.tvCardMark

/** A person's titles: what is in the library first, then everything else they are credited for. */
@Immutable
internal data class PersonRows(val inLibrary: List<PosterEntry>, val more: List<PosterEntry>)

@Immutable
internal data class PersonData(val person: TvPersonV1, /** Null while the titles are still on their way. */ val rows: PersonRows?)

/** Films and series only; a title is in the library when at least one of its files is there. */
internal fun personRows(works: List<TvWorkCardV1>, languages: TvLanguages?): PersonRows {
    val (inLibrary, more) = works.distinctBy { it.id }.filter { libraryCard(it) != null }.partition { it.availableUnits > 0 }
    fun entry(work: TvWorkCardV1) = PosterEntry(
        "work:${work.id}", work.title, work.posterUrl,
        listOfNotNull(work.title, work.releaseYear?.toString()).joinToString(" · "),
        tvCardMark(work.availableUnits > 0, work.audioLanguages, work.subtitleLanguages, languages),
    )
    return PersonRows(inLibrary.map(::entry), more.map(::entry))
}

/** The person first, as their titles can take the server a while; then every page of the titles. */
internal suspend fun loadPerson(
    api: TvCatalogV1Client, personId: Long, languages: suspend () -> TvLanguages?, onPart: (PersonData) -> Unit,
) {
    val person = api.person(personId)
    onPart(PersonData(person, rows = null))
    val works = mutableListOf<TvWorkCardV1>()
    for (page in 1..MAX_PAGES) {
        val result = api.personWorks(personId, page, PAGE_SIZE)
        works += result.items
        if (result.items.size < PAGE_SIZE) break
    }
    onPart(PersonData(person, personRows(works, languages())))
}

private const val PAGE_SIZE = 100
/** Nobody is credited for more titles than this shows. */
private const val MAX_PAGES = 5

/** The text of a role of the backend's PersonRole enum; null for one this app does not know. */
@StringRes
internal fun personRoleText(roleId: Int?): Int? = when (roleId) {
    1 -> R.string.tv_person_role_actor
    2 -> R.string.tv_person_role_guest
    3 -> R.string.tv_person_role_director
    4 -> R.string.tv_person_role_writer
    5 -> R.string.tv_person_role_music
    6 -> R.string.tv_person_role_idea
    7 -> R.string.tv_person_role_author
    8 -> R.string.tv_person_role_illustrator
    9 -> R.string.tv_person_role_art
    10 -> R.string.tv_person_role_developer
    11 -> R.string.tv_person_role_voice
    12 -> R.string.tv_person_role_translator
    else -> null
}
