package de.juloc.jularr.phone.filter

import androidx.compose.runtime.Composable
import de.juloc.jularr.R
import de.juloc.jularr.core.app.media.GenreChoice
import de.juloc.jularr.core.app.media.GenreFilter
import de.juloc.jularr.core.app.media.YearSpan
import de.juloc.jularr.core.app.media.YearText
import de.juloc.jularr.core.app.media.yearText
import de.juloc.jularr.phone.ui.phoneString

/** A genre the sheet offers; [values] are what a query names it by (several words may mean one genre). */
internal class GenreEntry<G>(val label: String, val iconId: Int?, val values: List<G>)

/** A genre of the sheet with what it is now. */
internal class GenreRow(
    val label: String,
    val iconId: Int?,
    val choice: GenreChoice,
    val onTap: () -> Unit,
    val remove: () -> Unit,
)

/** One of several choices of a section of the sheet. */
internal class Pick(val label: String, val selected: Boolean, val onSelect: () -> Unit)

/** One filter that is on, as the line under the head shows it. */
internal class ActiveChip(val label: String, val excluded: Boolean, val remove: () -> Unit)

/** The server's genre ids in the order the sheet shows them: by their English names. */
private val GenreOrder = listOf(
    1, 2, 20, 3, 21, 22, 4, 5, 23, 6, 7, 24, 8, 28, 9, 10, 11, 12, 29, 33, 13, 30, 14, 15, 16, 31, 17, 18, 32, 19, 25, 26, 27,
)

/** Known genres first, in the sheet's order; the others behind them as they came. */
internal fun <G> ordered(entries: List<GenreEntry<G>>): List<GenreEntry<G>> =
    entries.sortedBy { entry -> GenreOrder.indexOf(entry.iconId).takeIf { it >= 0 } ?: GenreOrder.size }

/** The rows of the sheet: a tap turns a genre from any to with to without and back. */
internal fun <G> genreRows(entries: List<GenreEntry<G>>, filter: GenreFilter<G>, onChange: (GenreFilter<G>) -> Unit): List<GenreRow> =
    entries.map { entry ->
        val choice = when {
            entry.values.any { it in filter.with } -> GenreChoice.WITH
            entry.values.any { it in filter.without } -> GenreChoice.WITHOUT
            else -> GenreChoice.ANY
        }
        val cleared = entry.values.fold(filter) { left, value -> left.cleared(value) }
        GenreRow(
            entry.label, entry.iconId, choice,
            onTap = {
                onChange(
                    when (choice) {
                        GenreChoice.ANY -> cleared.copy(with = cleared.with + entry.values)
                        GenreChoice.WITH -> cleared.copy(without = cleared.without + entry.values)
                        GenreChoice.WITHOUT -> cleared
                    },
                )
            },
            remove = { onChange(cleared) },
        )
    }

/** The chips of the chosen genres: the wanted ones, then the excluded ones. */
@Composable
internal fun genreChips(rows: List<GenreRow>): List<ActiveChip> =
    rows.filter { it.choice == GenreChoice.WITH }.map { ActiveChip(it.label, excluded = false, it.remove) } +
        rows.filter { it.choice == GenreChoice.WITHOUT }
            .map { ActiveChip(phoneString(R.string.mobile_filter_without, it.label), excluded = true, it.remove) }

@Composable
internal fun yearLabel(years: YearSpan): String = when (val text = yearText(years)) {
    YearText.Any -> phoneString(R.string.mobile_year_all)
    YearText.Older -> phoneString(R.string.mobile_year_older)
    is YearText.Decade -> phoneString(R.string.mobile_year_decade, text.first.toString())
    is YearText.Single -> text.year.toString()
    is YearText.From -> phoneString(R.string.mobile_year_from, text.year.toString())
    is YearText.To -> phoneString(R.string.mobile_year_to, text.year.toString())
    is YearText.Between -> phoneString(R.string.mobile_year_between, text.from.toString(), text.to.toString())
}

private val Ratings = listOf(null, 6.0, 7.0, 8.0)

@Composable
private fun ratingLabel(rating: Double?): String =
    if (rating == null) phoneString(R.string.mobile_filter_all) else phoneString(R.string.mobile_rating_from, rating.toInt().toString())

@Composable
internal fun ratingPicks(selected: Double?, onSelect: (Double?) -> Unit): List<Pick> =
    Ratings.map { Pick(ratingLabel(it), it == selected) { onSelect(it) } }

/** The chips of the years and the rating, which every list can answer. */
@Composable
internal fun yearAndRatingChips(
    years: YearSpan,
    rating: Double?,
    onYears: (YearSpan) -> Unit,
    onRating: (Double?) -> Unit,
): List<ActiveChip> = listOfNotNull(
    if (years.isAny) null else ActiveChip(yearLabel(years), excluded = false) { onYears(YearSpan()) },
    rating?.let { ActiveChip(ratingLabel(it), excluded = false) { onRating(null) } },
)
