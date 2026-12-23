package de.juloc.jularr.phone.filter

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.RangeSlider
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import de.juloc.jularr.R
import de.juloc.jularr.core.app.media.FilterYears
import de.juloc.jularr.core.app.media.YearSpan
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.phoneString
import kotlin.math.roundToInt

/**
 * The years as a heading with the chosen span, the quick [choices] and a slider with two thumbs. The span follows the
 * thumbs; the list is asked only when the finger lets go.
 */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun YearRange(
    years: YearSpan,
    thisYear: Int,
    onYears: (YearSpan) -> Unit,
    heading: @Composable (String) -> Unit,
    choices: @Composable () -> Unit,
) {
    val chosen = FilterYears.thumbs(years, thisYear)
    var thumbs by remember(years) { mutableStateOf(chosen.first.toFloat()..chosen.last.toFloat()) }
    val now = thumbs.start.roundToInt()..thumbs.endInclusive.roundToInt()
    heading(yearLabel(if (now == chosen) years else FilterYears.span(now, thisYear)))
    choices()
    val last = FilterYears.last(thisYear)
    RangeSlider(
        value = thumbs,
        onValueChange = { thumbs = it },
        modifier = Modifier.padding(top = 8.dp).fillMaxWidth(),
        valueRange = FilterYears.FIRST.toFloat()..last.toFloat(),
        steps = last - FilterYears.FIRST - 1,
        onValueChangeFinished = {
            val moved = thumbs.start.roundToInt()..thumbs.endInclusive.roundToInt()
            if (moved != chosen) onYears(FilterYears.span(moved, thisYear))
        },
        startThumb = { Thumb(phoneString(R.string.mobile_thumb_from, now.first.toString())) },
        endThumb = { Thumb(phoneString(R.string.mobile_thumb_to, now.last.toString())) },
        track = { state ->
            val soft = Phone.colors.soft
            val fill = Phone.colors.text
            val start = state.valueRange.start
            val length = state.valueRange.endInclusive - start
            val from = (state.activeRangeStart - start) / length
            val to = (state.activeRangeEnd - start) / length
            Box(
                Modifier.fillMaxWidth().height(4.dp).drawBehind {
                    val round = CornerRadius(size.height / 2)
                    drawRoundRect(soft, cornerRadius = round)
                    drawRect(fill, Offset(size.width * from, 0f), Size(size.width * (to - from), size.height))
                },
            )
        },
    )
}

@Composable
private fun Thumb(spoken: String) {
    Box(
        Modifier.size(24.dp).background(Phone.colors.text, CircleShape).border(3.dp, Phone.colors.sheet, CircleShape)
            .semantics { contentDescription = spoken },
    )
}
