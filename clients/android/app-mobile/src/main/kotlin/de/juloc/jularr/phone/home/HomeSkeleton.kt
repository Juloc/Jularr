package de.juloc.jularr.phone.home

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.requiredSize
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.wrapContentWidth
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.clipToBounds
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import de.juloc.jularr.phone.ui.CardDimens
import de.juloc.jularr.phone.ui.Phone

/** Placeholders of the final sizes for the first load, so nothing moves when Home arrives. */
@Composable
internal fun HomeSkeleton() {
    val colors = Phone.colors
    Column(Modifier.fillMaxSize().clipToBounds()) {
        Box(Modifier.fillMaxWidth().height(492.dp).background(Brush.verticalGradient(listOf(colors.high, colors.background))))
        Block(130.dp, 16.dp, Modifier.padding(start = 16.dp, top = 22.dp, bottom = 11.dp), 8.dp)
        Blocks(2, CardDimens.Wide.width, CardDimens.Wide.height)
        Block(100.dp, 16.dp, Modifier.padding(start = 16.dp, top = 58.dp, bottom = 11.dp), 8.dp)
        Blocks(4, CardDimens.Poster.width, CardDimens.Poster.height)
    }
}

@Composable
private fun Blocks(count: Int, width: Dp, height: Dp) {
    Row(
        Modifier.wrapContentWidth(Alignment.Start, unbounded = true).padding(start = 16.dp),
        horizontalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        repeat(count) { Box(Modifier.requiredSize(width, height).clip(RoundedCornerShape(10.dp)).background(Phone.colors.high)) }
    }
}

@Composable
private fun Block(width: Dp, height: Dp, modifier: Modifier, corner: Dp) {
    Box(modifier.size(width, height).clip(RoundedCornerShape(corner)).background(Phone.colors.high))
}
