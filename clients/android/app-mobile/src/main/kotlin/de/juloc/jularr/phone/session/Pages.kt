package de.juloc.jularr.phone.session

import de.juloc.jularr.core.api.catalog.TvCatalogV1Client
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackExtrasClient
import de.juloc.jularr.core.api.profile.TvV1ProfileClient
import de.juloc.jularr.core.api.tvlegacy.TvV1LegacyFeaturesClient
import de.juloc.jularr.core.app.details.DetailsRepository
import de.juloc.jularr.core.app.home.HomeData
import de.juloc.jularr.core.app.home.HomeRepository
import de.juloc.jularr.core.app.home.HomeSnapshotStore
import de.juloc.jularr.core.app.library.LibraryRepository
import de.juloc.jularr.core.app.media.Languages
import de.juloc.jularr.core.app.media.Rights
import de.juloc.jularr.core.app.request.RequestsStore
import de.juloc.jularr.core.app.search.RecentSearches
import de.juloc.jularr.core.app.search.SearchRepository
import de.juloc.jularr.core.app.watchlist.WatchlistRepository
import de.juloc.jularr.phone.details.DetailsViewModel
import de.juloc.jularr.phone.home.HomeViewModel
import de.juloc.jularr.phone.library.LibraryViewModel
import de.juloc.jularr.phone.person.PersonViewModel
import de.juloc.jularr.phone.search.SearchViewModel
import de.juloc.jularr.phone.settings.SettingsViewModel
import de.juloc.jularr.phone.settings.StatisticsViewModel
import de.juloc.jularr.phone.watchlist.WatchlistViewModel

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
    private val extras: TvV1PlaybackExtrasClient,
    private val profile: TvV1ProfileClient,
    private val statisticsApi: TvV1LegacyFeaturesClient,
    private val recentSearches: RecentSearches,
    private val knownHome: HomeData?,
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
        HomeRepository(catalog, rights, languages), snapshots, homeKey, requests, titles, knownHome,
    ).also { homeModel = it }

    fun details(workId: Long): DetailsViewModel = detailsModels.getOrPut(workId) {
        DetailsViewModel(workId, detailsRepository, requests, titles, rights)
    }

    fun person(personId: Long): PersonViewModel = persons.getOrPut(personId) { PersonViewModel(personId, catalog, languages) }

    private var libraryModel: LibraryViewModel? = null
    private var watchlistModel: WatchlistViewModel? = null
    private var searchModel: SearchViewModel? = null
    private var settingsModel: SettingsViewModel? = null
    private var statisticsModel: StatisticsViewModel? = null

    fun library(): LibraryViewModel = libraryModel
        ?: LibraryViewModel(LibraryRepository(catalog, rights, languages), requests).also { libraryModel = it }

    fun watchlist(): WatchlistViewModel = watchlistModel
        ?: WatchlistViewModel(WatchlistRepository(catalog, rights, languages), requests, titles).also { watchlistModel = it }

    /** [homeKey] names the server and account, for the last searches too. */
    fun search(): SearchViewModel = searchModel
        ?: SearchViewModel(SearchRepository(catalog, rights, languages), requests, recentSearches, homeKey)
            .also { searchModel = it }

    fun settings(): SettingsViewModel =
        settingsModel ?: SettingsViewModel(extras, profile, titles).also { settingsModel = it }

    fun statistics(): StatisticsViewModel =
        statisticsModel ?: StatisticsViewModel(statisticsApi, catalog).also { statisticsModel = it }

    fun close() {
        libraryModel?.close()
        watchlistModel?.close()
        searchModel?.close()
        settingsModel?.close()
        statisticsModel?.close()
        homeModel?.close()
        detailsModels.values.forEach { it.close() }
        persons.values.forEach { it.close() }
    }

    private companion object {
        const val KEPT = 8
    }
}
