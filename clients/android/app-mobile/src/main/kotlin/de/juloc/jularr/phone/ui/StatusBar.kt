package de.juloc.jularr.phone.ui

import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.snap
import androidx.compose.animation.core.tween
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.asPaddingValues
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.statusBars
import androidx.compose.foundation.lazy.LazyListState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.derivedStateOf
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.unit.dp

/** A page counts as scrolled when its first item has moved more than [threshold] pixels. */
internal fun isScrolled(firstIndex: Int, firstOffset: Int, threshold: Int): Boolean = firstIndex > 0 || firstOffset > threshold

/** White status bar icons: always in the dark look, in the light look only while a picture reaches under the bar. */
internal fun lightStatusIcons(lightLook: Boolean, pictureUnder: Boolean): Boolean = !lightLook || pictureUnder

/** Which shown pages have a picture under the status bar; the window reads it to colour the icons. */
internal object StatusPicture {
    private var holders by mutableIntStateOf(0)
    private var covers by mutableIntStateOf(0)
    val shown: Boolean get() = holders > 0 && covers == 0

    fun add() {
        holders++
    }

    fun remove() {
        holders--
    }

    /** A whole page lies over those with a picture; call [uncover] when it goes. */
    fun cover() {
        covers++
    }

    fun uncover() {
        covers--
    }
}

/** Says, for as long as it is composed and [active], that a picture stands under the status bar. */
@Composable
internal fun PictureUnderStatusBar(active: Boolean) {
    DisposableEffect(active) {
        if (active) StatusPicture.add()
        onDispose { if (active) StatusPicture.remove() }
    }
}

@Composable
internal fun rememberScrolled(state: LazyListState): Boolean {
    val threshold = with(LocalDensity.current) { 4.dp.roundToPx() }
    val scrolled by remember(state, threshold) {
        derivedStateOf { isScrolled(state.firstVisibleItemIndex, state.firstVisibleItemScrollOffset, threshold) }
    }
    return scrolled
}

/** The soft fade in the page colour behind the status bar, so scrolled content never runs through the clock. */
@Composable
internal fun BoxScope.StatusScrim(visible: Boolean) {
    // Not named "alpha": inside graphicsLayer that name is the layer's own.
    val shown by animateFloatAsState(
        if (visible) 1f else 0f, if (PhoneSettings.lessMotion) snap() else tween(150), label = "scrim",
    )
    val page = Phone.colors.background
    val height = WindowInsets.statusBars.asPaddingValues().calculateTopPadding() + 16.dp
    Box(
        Modifier.align(Alignment.TopCenter).fillMaxWidth().height(height).graphicsLayer { alpha = shown }
            .background(
                Brush.verticalGradient(0f to page.copy(alpha = 0.96f), 0.65f to page.copy(alpha = 0.88f), 1f to page.copy(alpha = 0f)),
            ),
    )
}
