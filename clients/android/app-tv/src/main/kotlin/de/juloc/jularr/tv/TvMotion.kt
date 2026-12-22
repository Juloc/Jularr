package de.juloc.jularr.tv

import androidx.compose.animation.core.FiniteAnimationSpec
import androidx.compose.animation.core.snap
import androidx.compose.foundation.lazy.LazyListState
import de.juloc.jularr.tv.settings.ThemeChoice

/** [spec], or no movement at all where "Reduce motion" is on. */
internal fun <T> tvMotion(spec: FiniteAnimationSpec<T>): FiniteAnimationSpec<T> = if (ThemeChoice.theme.reducedMotion) snap() else spec

/** Scrolls to a row, at once where "Reduce motion" is on. */
internal suspend fun LazyListState.tvScrollTo(index: Int, offset: Int = 0) {
    if (ThemeChoice.theme.reducedMotion) scrollToItem(index, offset) else animateScrollToItem(index, offset)
}
