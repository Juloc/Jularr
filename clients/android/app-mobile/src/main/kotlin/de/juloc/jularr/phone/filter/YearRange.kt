package de.juloc.jularr.phone.filter

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.gestures.awaitHorizontalTouchSlopOrCancellation
import androidx.compose.foundation.gestures.horizontalDrag
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.semantics.ProgressBarRangeInfo
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.progressBarRangeInfo
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.setProgress
import androidx.compose.ui.semantics.stateDescription
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import de.juloc.jularr.R
import de.juloc.jularr.core.app.media.FilterYears
import de.juloc.jularr.core.app.media.YearSpan
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.phoneString
import kotlin.math.roundToInt

private val ThumbSize = 24.dp

/**
 * The years as a heading with the chosen span, the quick [choices] and a line with two thumbs. The span follows the
 * thumbs; the list is asked only when the finger lets go.
 */
@Composable
internal fun YearRange(
    years: YearSpan,
    thisYear: Int,
    onYears: (YearSpan) -> Unit,
    heading: @Composable (String) -> Unit,
    choices: @Composable () -> Unit,
) {
    val chosen = FilterYears.thumbs(years, thisYear)
    var thumbs by remember(years) { mutableStateOf(chosen) }
    heading(yearLabel(if (thumbs == chosen) years else FilterYears.span(thumbs, thisYear)))
    choices()
    RangeLine(
        thumbs, FilterYears.FIRST..FilterYears.last(thisYear), { thumbs = it },
        onDone = { if (it != chosen) onYears(FilterYears.span(it, thisYear)) },
    )
}

/**
 * Two thumbs on a line. Only a sideways drag moves one: Material's range slider also moves when a finger that scrolls the
 * sheet happens to land on it.
 */
@Composable
private fun RangeLine(thumbs: IntRange, bounds: IntRange, onMove: (IntRange) -> Unit, onDone: (IntRange) -> Unit) {
    val colors = Phone.colors
    val current by rememberUpdatedState(thumbs)
    val move by rememberUpdatedState(onMove)
    val done by rememberUpdatedState(onDone)
    val length = (bounds.last - bounds.first).toFloat()
    fun part(year: Int) = (year - bounds.first) / length
    BoxWithConstraints(
        Modifier.padding(top = 8.dp).fillMaxWidth().height(48.dp).pointerInput(bounds) {
            val inset = ThumbSize.toPx() / 2
            fun yearAt(x: Float) =
                (bounds.first + (x - inset) / (size.width - 2 * inset) * length).roundToInt().coerceIn(bounds.first, bounds.last)
            awaitEachGesture {
                val down = awaitFirstDown(requireUnconsumed = false)
                val drag = awaitHorizontalTouchSlopOrCancellation(down.id) { change, _ -> change.consume() }
                    ?: return@awaitEachGesture
                val first = FilterYears.takesFirst(current, yearAt(down.position.x), drag.position.x > down.position.x)
                var last = FilterYears.moved(current, first, yearAt(drag.position.x))
                move(last)
                horizontalDrag(drag.id) { change ->
                    change.consume()
                    last = FilterYears.moved(last, first, yearAt(change.position.x))
                    move(last)
                }
                done(last)
            }
        }.drawBehind {
            val thick = 4.dp.toPx()
            val inset = ThumbSize.toPx() / 2
            val width = size.width - 2 * inset
            val top = (size.height - thick) / 2
            drawRoundRect(colors.soft, Offset(inset, top), Size(width, thick), CornerRadius(thick / 2))
            val from = inset + width * part(thumbs.first)
            drawRect(colors.text, Offset(from, top), Size(inset + width * part(thumbs.last) - from, thick))
        },
        contentAlignment = Alignment.CenterStart,
    ) {
        val way = maxWidth - ThumbSize
        val label = phoneString(R.string.mobile_year)
        Thumb(way * part(thumbs.first), label, phoneString(R.string.mobile_thumb_from, thumbs.first.toString()), thumbs.first, bounds) {
            done(FilterYears.moved(thumbs, first = true, it))
        }
        Thumb(way * part(thumbs.last), label, phoneString(R.string.mobile_thumb_to, thumbs.last.toString()), thumbs.last, bounds) {
            done(FilterYears.moved(thumbs, first = false, it))
        }
    }
}

@Composable
private fun Thumb(at: Dp, label: String, spoken: String, year: Int, bounds: IntRange, onSet: (Int) -> Unit) {
    val range = bounds.first.toFloat()..bounds.last.toFloat()
    Box(
        Modifier.offset(x = at).size(ThumbSize).background(Phone.colors.text, CircleShape)
            .border(3.dp, Phone.colors.sheet, CircleShape).semantics {
                contentDescription = label
                stateDescription = spoken
                progressBarRangeInfo = ProgressBarRangeInfo(year.toFloat(), range, steps = bounds.last - bounds.first - 1)
                setProgress { wanted ->
                    onSet(wanted.roundToInt().coerceIn(bounds.first, bounds.last))
                    true
                }
            },
    )
}
