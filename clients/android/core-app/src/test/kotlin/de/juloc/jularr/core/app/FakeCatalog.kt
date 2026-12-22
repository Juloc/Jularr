package de.juloc.jularr.core.app

import de.juloc.jularr.core.api.catalog.TvCatalogV1Client
import de.juloc.jularr.core.api.catalog.TvCatalogV1Filters
import de.juloc.jularr.core.api.catalog.TvContinueItemV1
import de.juloc.jularr.core.api.catalog.TvDiscoverCatalogItemV1
import de.juloc.jularr.core.api.catalog.TvDiscoverItemV1
import de.juloc.jularr.core.api.catalog.TvDiscoverScopeV1
import de.juloc.jularr.core.api.catalog.TvDiscoverShelfV1
import de.juloc.jularr.core.api.catalog.TvHomeShelfV1
import de.juloc.jularr.core.api.catalog.TvPageV1
import de.juloc.jularr.core.api.catalog.TvPersonV1
import de.juloc.jularr.core.api.catalog.TvRequestLocaleV1
import de.juloc.jularr.core.api.catalog.TvWorkAvailabilityV1
import de.juloc.jularr.core.api.catalog.TvWorkCardV1
import de.juloc.jularr.core.api.catalog.TvWorkCreditV1
import de.juloc.jularr.core.api.catalog.TvWorkDetailsV1
import de.juloc.jularr.core.api.catalog.TvWorkEditionV1
import de.juloc.jularr.core.api.catalog.TvWorkEpisodeV1
import de.juloc.jularr.core.api.catalog.TvWorkSeasonV1

/** A server that answers nothing; a test overrides what it needs. */
open class FakeCatalog : TvCatalogV1Client {
    private fun none(): Nothing = throw IllegalStateException("Not part of this test.")

    override suspend fun library(page: Int, pageSize: Int, query: String?, sortTypeId: Int?): TvPageV1<TvWorkCardV1> = none()
    override suspend fun libraryFiltered(
        page: Int, pageSize: Int, filters: TvCatalogV1Filters, query: String?, sortTypeId: Int?,
    ): TvPageV1<TvWorkCardV1> = none()
    override suspend fun continueWatching(): List<TvContinueItemV1> = none()
    override suspend fun watchlist(page: Int, pageSize: Int, sortTypeId: Int?): TvPageV1<TvWorkCardV1> = none()
    override suspend fun watchlistFiltered(
        page: Int, pageSize: Int, filters: TvCatalogV1Filters, sortTypeId: Int?,
    ): TvPageV1<TvWorkCardV1> = none()
    override suspend fun setWatchlisted(workId: Long, isWatchlisted: Boolean): Boolean = none()
    override suspend fun homeLayout(): List<TvHomeShelfV1> = none()
    override suspend fun discoverScopes(): List<TvDiscoverScopeV1> = none()
    override suspend fun discoverShelves(scopeSlug: String?): List<TvDiscoverShelfV1> = none()
    override suspend fun discoverFeed(mediaTypeId: Int, feedTypeId: Int, page: Int): List<TvDiscoverItemV1> = none()
    override suspend fun discoverSearch(query: String, mediaTypeId: Int?, page: Int): List<TvDiscoverItemV1> = none()
    override suspend fun discoverCatalogSearch(mediaTypeId: Int, query: String, mediaSubtypeId: Int?): List<TvDiscoverCatalogItemV1> = none()
    override suspend fun discoverCatalogFeed(mediaTypeId: Int, feedTypeId: Int, mediaSubtypeId: Int?): List<TvDiscoverCatalogItemV1> = none()
    override suspend fun requestLocales(): List<TvRequestLocaleV1> = none()
    override suspend fun openWork(workId: Long): Boolean = none()
    override suspend fun requestWork(workId: Long, localeId: Long): Long = none()
    override suspend fun work(workId: Long): TvWorkDetailsV1 = none()
    override suspend fun editions(workId: Long): List<TvWorkEditionV1> = none()
    override suspend fun credits(workId: Long): List<TvWorkCreditV1> = none()
    override suspend fun person(personId: Long): TvPersonV1 = none()
    override suspend fun personWorks(personId: Long, page: Int, pageSize: Int): TvPageV1<TvWorkCardV1> = none()
    override suspend fun seasons(workId: Long): List<TvWorkSeasonV1> = none()
    override suspend fun episodes(workId: Long, seasonNumber: Int): List<TvWorkEpisodeV1> = none()
    override suspend fun availability(workId: Long, page: Int, pageSize: Int): TvPageV1<TvWorkAvailabilityV1> = none()
}
