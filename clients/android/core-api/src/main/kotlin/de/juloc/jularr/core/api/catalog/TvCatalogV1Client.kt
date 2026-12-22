package de.juloc.jularr.core.api.catalog

/**
 * Read-only catalog is intentionally separate from the parallel agent's AppApiClient and TV UI.
 * Caller provides the same DeviceTokenStore used by pairing, so profile/token rotation is shared.
 */
data class TvRequestLocaleV1(val id: Long, val locale: String, val name: String)

/** What a viewer is told about their request for a title. */
data class TvRequestStateV1(
    val id: Long,
    val workId: Long,
    /** 1 approval, 2 searching, 3 downloading, 4 done, 5 not found, 6 rejected. */
    val requestStateTypeId: Int,
    val progressPercent: Int?,
    val searchLanguage: String,
    /** Only when nothing was found in the searched language: the languages the title is there in. */
    val foundLanguages: List<String>,
    val isKeptSearching: Boolean,
)

/** One of the profile's own requests, as the request list has it. */
data class TvOwnRequestV1(
    val id: Long,
    val workId: Long,
    val title: String,
    /** AcquisitionRequestStatusType: 1 open, 2 to 5 running, 6 completed, 7 rejected, 8 failed, 9 cancelled. */
    val requestStatusTypeId: Int,
    val mediaTypeId: Int,
    val mediaSubtypeId: Int?,
    val posterUrl: String?,
    /** ISO time of the last step, else of the request. */
    val changedAt: String,
)

interface TvCatalogV1Client {
    suspend fun library(page: Int = 1, pageSize: Int = 48, query: String? = null, sortTypeId: Int? = null): TvPageV1<TvWorkCardV1>
    suspend fun libraryFiltered(
        page: Int = 1, pageSize: Int = 48,
        filters: TvCatalogV1Filters, query: String? = null, sortTypeId: Int? = null,
    ): TvPageV1<TvWorkCardV1>
    /** The genre names the Library has within these types; empty on a server that cannot say. */
    suspend fun libraryGenres(filters: TvCatalogV1Filters): List<String> = emptyList()
    suspend fun continueWatching(): List<TvContinueItemV1>
    suspend fun watchlist(page: Int = 1, pageSize: Int = 25, sortTypeId: Int? = null): TvPageV1<TvWorkCardV1>
    suspend fun watchlistFiltered(
        page: Int = 1, pageSize: Int = 25,
        filters: TvCatalogV1Filters, sortTypeId: Int? = null,
    ): TvPageV1<TvWorkCardV1>
    suspend fun watchlistCount(): Int
    suspend fun collections(): List<TvCollectionV1>
    suspend fun collectionWorks(
        collectionId: Long, page: Int = 1, pageSize: Int = 100,
    ): TvPageV1<TvWorkCardV1>
    suspend fun setWatchlisted(workId: Long, isWatchlisted: Boolean): Boolean
    /** Takes a title out of the profile's continue rows; its progress stays. */
    suspend fun hideContinue(workId: Long): Boolean = false
    suspend fun homeLayout(): List<TvHomeShelfV1>
    /** The TV home's rows as the server describes them; null when this server has no such list (it is older). */
    suspend fun tvHome(): List<TvHomeRowV1>? = null
    /** The lowest TV app version this server works with; null when the server is older and does not say. */
    suspend fun tvMinimumVersion(): String? = null
    /** The TV side menu as the server describes it; null when this server has no such list (it is older). */
    suspend fun tvMenu(): List<TvMenuEntryV1>? = null
    /** The profile's accent as `#rrggbb`; null when this server is older and does not say. */
    suspend fun tvAccent(): String? = null
    suspend fun discoverScopes(): List<TvDiscoverScopeV1>
    suspend fun discoverShelves(scopeSlug: String? = null): List<TvDiscoverShelfV1>
    /** The profile's own rows for these scopes; empty when this server is older and has none. */
    suspend fun discoverTaste(scopeSlugs: List<String>): List<TvDiscoverTasteShelfV1> = emptyList()
    suspend fun discoverFeed(mediaTypeId: Int, feedTypeId: Int, page: Int = 1): List<TvDiscoverItemV1>
    suspend fun discoverSearch(query: String, mediaTypeId: Int? = null, page: Int = 1): List<TvDiscoverItemV1>
    suspend fun discoverCatalogSearch(mediaTypeId: Int, query: String, mediaSubtypeId: Int? = null): List<TvDiscoverCatalogItemV1>
    suspend fun discoverCatalogFeed(mediaTypeId: Int, feedTypeId: Int, mediaSubtypeId: Int? = null): List<TvDiscoverCatalogItemV1>
    /** A page narrowed by Discover's filter, in the chosen order; empty on a server that is older and has no filter. */
    suspend fun discoverFiltered(query: TvDiscoverFilterQueryV1): TvDiscoverFilteredV1 = TvDiscoverFilteredV1(emptyList(), emptyList())
    /** What a scope's filter offers; null on a server that is older and has no filter. */
    suspend fun discoverFilterOptions(scopeSlug: String): TvDiscoverFilterOptionsV1? = null
    suspend fun discoverSuggestions(query: String, scopeSlug: String? = null): List<TvDiscoverSuggestionV1>
    suspend fun requestLocales(): List<TvRequestLocaleV1>
    /** Imports the Work's details on first open; true when they are unavailable. */
    suspend fun openWork(workId: Long): Boolean
    suspend fun requestWork(workId: Long, localeId: Long): Long
    /** The profile's request for this title; null when there is none, or the server is older. */
    suspend fun requestState(workId: Long): TvRequestStateV1? = null
    /** Asks again in another [language], or keeps searching and tells the viewer ([keepSearching]). */
    suspend fun updateRequest(requestId: Long, language: String? = null, keepSearching: Boolean? = null): Boolean = false
    /** Takes an own request back. */
    suspend fun withdrawRequest(requestId: Long): Boolean = false
    /** The profile's requests, newest first; empty when the server has no list. */
    suspend fun ownRequests(page: Int = 1, pageSize: Int = 25): List<TvOwnRequestV1> = emptyList()
    suspend fun work(workId: Long): TvWorkDetailsV1
    suspend fun editions(workId: Long): List<TvWorkEditionV1>
    suspend fun credits(workId: Long): List<TvWorkCreditV1>
    /** Titles related to this one that the profile may open; empty when this server has none or is older. */
    suspend fun relations(workId: Long): List<TvWorkRelationV1> = emptyList()
    suspend fun person(personId: Long): TvPersonV1
    suspend fun personWorks(personId: Long, page: Int = 1, pageSize: Int = 25): TvPageV1<TvWorkCardV1>
    suspend fun seasons(workId: Long): List<TvWorkSeasonV1>
    suspend fun episodes(workId: Long, seasonNumber: Int): List<TvWorkEpisodeV1>
    suspend fun availability(workId: Long, page: Int = 1, pageSize: Int = 25): TvPageV1<TvWorkAvailabilityV1>
}
