package de.juloc.jularr.core.api.catalog

import org.json.JSONArray
import org.json.JSONObject

/** One page of a scope's titles as Discover's filter narrows them; the ids are the server's own enum values. */
data class TvDiscoverFilterQueryV1(
    val scopeSlug: String,
    val page: Int = 1,
    val sortId: Int? = null,
    val genreIds: List<Int> = emptyList(),
    val countryCode: String? = null,
    val yearFrom: Int? = null,
    val yearTo: Int? = null,
    /** None of these genres. */
    val excludedGenreIds: List<Int> = emptyList(),
    /** On the cards' scale of ten; a title without a rating is left out. */
    val minimumRating: Double? = null,
) {
    init {
        require(scopeSlug.isNotBlank() && page > 0)
        require(minimumRating == null || minimumRating in 0.0..10.0)
    }

    internal fun toJson(): JSONObject = JSONObject().put("scopeSlug", scopeSlug).put("page", page).apply {
        if (sortId != null) put("discoverSortId", sortId)
        if (genreIds.isNotEmpty()) put("genreIds", JSONArray(genreIds))
        if (countryCode != null) put("countryCode", countryCode)
        if (yearFrom != null) put("yearFrom", yearFrom)
        if (yearTo != null) put("yearTo", yearTo)
        if (excludedGenreIds.isNotEmpty()) put("excludedGenreIds", JSONArray(excludedGenreIds))
        if (minimumRating != null) put("minimumRating", minimumRating)
    }
}

/** Films and series come as TMDB cards, anime as catalog entries; a page holds one kind. */
data class TvDiscoverFilteredV1(val items: List<TvDiscoverItemV1>, val catalogItems: List<TvDiscoverCatalogItemV1>)

/** What a scope's filter offers: genre ids, country codes and sort ids as the server names them. */
data class TvDiscoverFilterOptionsV1(
    val genreIds: List<Int>,
    val countryCodes: List<String>,
    val languageCodes: List<String>,
    val sortIds: List<Int>,
)

internal fun JSONObject.discoverFiltered(): TvDiscoverFilteredV1 = TvDiscoverFilteredV1(
    items = getJSONArray("items").objects { discoverItem() },
    catalogItems = getJSONArray("catalogItems").objects { discoverCatalogItem() },
)

internal fun JSONObject.discoverFilterOptions(): TvDiscoverFilterOptionsV1 = TvDiscoverFilterOptionsV1(
    genreIds = intArray("genreIds"),
    countryCodes = stringArray("countryCodes"),
    languageCodes = stringArray("languageCodes"),
    sortIds = intArray("sorts"),
)
