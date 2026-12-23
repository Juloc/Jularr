package de.juloc.jularr.phone.ui

import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.WindowInsetsSides
import androidx.compose.foundation.layout.asPaddingValues
import androidx.compose.foundation.layout.navigationBars
import androidx.compose.foundation.layout.only
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.Dp

/*
 * Lists draw under the gesture bar and end with its height as bottom padding, so the last item can be scrolled clear of it.
 * Only a bar at the side (landscape with buttons) narrows the list.
 */
@Composable
internal fun bottomBarHeight(): Dp = WindowInsets.navigationBars.asPaddingValues().calculateBottomPadding()

@Composable
internal fun Modifier.sideBarsPadding(): Modifier =
    windowInsetsPadding(WindowInsets.navigationBars.only(WindowInsetsSides.Horizontal))
