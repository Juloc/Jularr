package de.juloc.jularr.phone.details

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.unit.dp
import de.juloc.jularr.phone.ui.Phone

/** Placeholders where picture, title, button and overview will stand. */
@Composable
internal fun DetailsSkeleton() {
    val colors = Phone.colors
    Box(Modifier.fillMaxSize()) {
        Box(Modifier.fillMaxWidth().height(300.dp).background(Brush.verticalGradient(listOf(colors.high, colors.background))))
        Column(Modifier.padding(start = 16.dp, end = 16.dp, top = 266.dp)) {
            val block = Modifier.clip(CircleShape).background(colors.high)
            Box(Modifier.size(230.dp, 32.dp).then(block))
            Box(Modifier.padding(top = 12.dp).size(160.dp, 16.dp).then(block))
            Box(Modifier.padding(top = 16.dp).fillMaxWidth().height(46.dp).then(block))
            repeat(3) { Box(Modifier.padding(top = 12.dp).fillMaxWidth().height(13.dp).then(block)) }
        }
    }
}
