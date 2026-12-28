package de.juloc.jularr.core.app.media

/** What a genre is in a filter. */
enum class GenreChoice { ANY, WITH, WITHOUT }

/** The genres a title must have and those it must not; a genre is never both. */
data class GenreFilter<G>(val with: Set<G> = emptySet(), val without: Set<G> = emptySet()) {
    init {
        require(with.none { it in without }) { "A genre cannot be both wanted and excluded." }
    }

    val isEmpty: Boolean get() = with.isEmpty() && without.isEmpty()

    fun choice(genre: G): GenreChoice = when (genre) {
        in with -> GenreChoice.WITH
        in without -> GenreChoice.WITHOUT
        else -> GenreChoice.ANY
    }

    /** One tap further: any, with, without, any again. */
    fun next(genre: G): GenreFilter<G> = when (choice(genre)) {
        GenreChoice.ANY -> copy(with = with + genre)
        GenreChoice.WITH -> GenreFilter(with - genre, without + genre)
        GenreChoice.WITHOUT -> copy(without = without - genre)
    }

    fun cleared(genre: G): GenreFilter<G> = GenreFilter(with - genre, without - genre)
}

/** First release years, both ends included; a missing end is open. */
data class YearSpan(val from: Int? = null, val to: Int? = null) {
    init {
        require(from == null || to == null || from <= to)
    }

    val isAny: Boolean get() = from == null && to == null

    /** The first year of the decade the span is exactly, else null: the span is then a free one. */
    val decade: Int? get() = from?.takeIf { it % DECADE == 0 && to == it + DECADE - 1 }

    /** The year the span is exactly, else null. */
    val single: Int? get() = from?.takeIf { it == to }

    /** A title without a year is in no span but the open one. */
    operator fun contains(year: Int?): Boolean =
        isAny || year != null && (from == null || year >= from) && (to == null || year <= to)

    companion object {
        private const val DECADE = 10

        /** The decade [year] lies in. */
        fun decadeOf(year: Int): YearSpan = (year - year % DECADE).let { YearSpan(it, it + DECADE - 1) }

        fun of(year: Int?): YearSpan = YearSpan(year, year)
    }
}

/** A title without a rating passes no minimum. */
fun meetsRating(rating: Double?, minimum: Double?): Boolean = minimum == null || rating != null && rating >= minimum

/** One filter that is on, as a chip names it. */
sealed interface ActiveFilter<out G> {
    data class With<G>(val genre: G) : ActiveFilter<G>
    data class Without<G>(val genre: G) : ActiveFilter<G>
    data class Years(val years: YearSpan) : ActiveFilter<Nothing>
    data class MinimumRating(val rating: Double) : ActiveFilter<Nothing>
    data class Seen(val seen: Boolean) : ActiveFilter<Nothing>
}

/** A filter that is on, with the state that is left once it is removed. */
data class RemovableFilter<G, F>(val filter: ActiveFilter<G>, val removed: F)
