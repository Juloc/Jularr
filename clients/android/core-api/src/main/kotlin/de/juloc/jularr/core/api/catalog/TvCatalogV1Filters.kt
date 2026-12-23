package de.juloc.jularr.core.api.catalog

/**
 * Server-side Library/Watchlist filtering.
 * The backend accepts type and subtype enum IDs as repeated query parameters;
 * an empty selection means all profile-visible categories.
 * A selected media type does not implicitly include its named subtypes.
 */
data class TvCatalogV1Filters(
    val mediaTypeIds: List<Int> = emptyList(),
    val mediaSubtypeIds: List<Int> = emptyList(),
    val releaseYearFrom: Int? = null,
    val releaseYearTo: Int? = null,
    val progressStateId: Int? = null,
    /** Library only: a title needs one of these genre names. */
    val genres: List<String> = emptyList(),
    /** Library only: a title with one of these genre names is left out. */
    val excludedGenres: List<String> = emptyList(),
    /** Library only: on the cards' scale of ten; a title without a rating is left out. */
    val minimumRating: Double? = null,
) {
    init {
        require(mediaTypeIds.all { it > 0 } && mediaSubtypeIds.all { it > 0 }) {
            "Media type and subtype IDs must be positive."
        }
        require(releaseYearFrom == null || releaseYearFrom > 0)
        require(releaseYearTo == null || releaseYearTo > 0)
        require(releaseYearFrom == null || releaseYearTo == null || releaseYearFrom <= releaseYearTo)
        require(progressStateId == null || progressStateId in 1..3)
        require(minimumRating == null || minimumRating in 0.0..10.0)
    }
}
