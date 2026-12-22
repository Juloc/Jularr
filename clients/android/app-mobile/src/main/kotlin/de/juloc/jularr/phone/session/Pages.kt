package de.juloc.jularr.phone.session

import de.juloc.jularr.core.api.catalog.TvCatalogV1Client
import de.juloc.jularr.core.app.details.DetailsRepository
import de.juloc.jularr.core.app.home.HomeRepository
import de.juloc.jularr.core.app.home.HomeSnapshotStore
import de.juloc.jularr.core.app.media.Languages
import de.juloc.jularr.core.app.media.Rights
import de.juloc.jularr.core.app.request.RequestsStore
import de.juloc.jularr.phone.details.DetailsViewModel
import de.juloc.jularr.phone.home.HomeViewModel
import de.juloc.jularr.phone.person.PersonViewModel

/** The state of the pages of one account, so going back shows a page as it was. */
internal class Pages(
    private val catalog: TvCatalogV1Client,
    private val rights: () -> Rights,
    private val languages: suspend () -> Languages,
    val requests: RequestsStore,
    private val detailsRepository: DetailsRepository,
    private val titles: TitleActions,
    private val snapshots: HomeSnapshotStore,
    private val homeKey: String,
) {
    private var homeModel: HomeViewModel? = null

    /** The pages gone back to last stay; older ones load again. */
    private val detailsModels = object : LinkedHashMap<Long, DetailsViewModel>(KEPT, 0.75f, true) {
        override fun removeEldestEntry(eldest: MutableMap.MutableEntry<Long, DetailsViewModel>): Boolean =
            (size > KEPT).also { if (it) eldest.value.close() }
    }
    private val persons = object : LinkedHashMap<Long, PersonViewModel>(KEPT, 0.75f, true) {
        override fun removeEldestEntry(eldest: MutableMap.MutableEntry<Long, PersonViewModel>): Boolean =
            (size > KEPT).also { if (it) eldest.value.close() }
    }

    fun home(): HomeViewModel = homeModel ?: HomeViewModel(
        HomeRepository(catalog, rights, languages), snapshots, homeKey, requests, titles,
    ).also { homeModel = it }

    fun details(workId: Long): DetailsViewModel = detailsModels.getOrPut(workId) {
        DetailsViewModel(workId, detailsRepository, requests, titles, rights)
    }

    fun person(personId: Long): PersonViewModel = persons.getOrPut(personId) { PersonViewModel(personId, catalog, languages) }

    fun close() {
        homeModel?.close()
        detailsModels.values.forEach { it.close() }
        persons.values.forEach { it.close() }
    }

    private companion object {
        const val KEPT = 8
    }
}
