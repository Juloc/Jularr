package de.juloc.jularr.phone.details

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import de.juloc.jularr.R
import de.juloc.jularr.core.app.details.DetailsRelated
import de.juloc.jularr.core.app.details.DetailsState
import de.juloc.jularr.phone.ui.BackButton
import de.juloc.jularr.phone.ui.MessageState
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.PictureUnderStatusBar
import de.juloc.jularr.phone.ui.StatusScrim
import de.juloc.jularr.phone.ui.bottomBarHeight
import de.juloc.jularr.phone.ui.phoneString
import de.juloc.jularr.phone.ui.rememberScrolled
import de.juloc.jularr.phone.ui.sideBarsPadding

internal class DetailsCallbacks(
    val onBack: () -> Unit,
    val onRetry: () -> Unit,
    val onPlay: (assetId: Long?) -> Unit,
    /** Null while the account has no TV. */
    val onPlayOnTv: ((assetId: Long) -> Unit)?,
    val onRequest: (andPlay: Boolean) -> Unit,
    val onLoadLanguage: (String) -> Unit,
    val onNotify: () -> Unit,
    val onCancel: () -> Unit,
    val onRemember: () -> Unit,
    val onSeason: (Int) -> Unit,
    val onLocale: (Long) -> Unit,
    val onPerson: (personId: Long, roleId: Int) -> Unit,
    val onRetryPeople: () -> Unit,
    val onRelatedPlay: (DetailsRelated) -> Unit,
    val onRelatedDetails: (DetailsRelated) -> Unit,
    val onRelatedMenu: (DetailsRelated) -> Unit,
)

/** Which list comes up from the bottom. */
internal enum class DetailsSheet { Season, Language, Versions }

@Composable
internal fun DetailsScreen(state: DetailsState, remembered: Boolean, callbacks: DetailsCallbacks) {
    var sheet by remember { mutableStateOf<DetailsSheet?>(null) }
    val head = state.head
    Box(Modifier.fillMaxSize().background(Phone.colors.background)) {
        when {
            head == null && state.error != null -> {
                MessageState(
                    phoneString(R.string.mobile_details_error), icon = PhoneIcons.Error,
                    action = phoneString(R.string.mobile_state_retry), onAction = callbacks.onRetry,
                )
                BackButton(callbacks.onBack)
            }
            head == null -> {
                DetailsSkeleton()
                BackButton(callbacks.onBack)
            }
            else -> {
                val list = rememberLazyListState()
                val scrolled = rememberScrolled(list)
                PictureUnderStatusBar(head.backdropUrl != null && !scrolled)
                LazyColumn(
                    Modifier.fillMaxSize().sideBarsPadding(), list,
                    contentPadding = PaddingValues(bottom = 24.dp + bottomBarHeight()),
                ) {
                    item(key = "head", contentType = "head") {
                        DetailsHeadView(state, head, remembered, callbacks) { sheet = it }
                    }
                    episodes(state, callbacks) { sheet = DetailsSheet.Season }
                    castAndRelated(state, callbacks)
                }
                StatusScrim(scrolled)
                // Over the list, so the way back stays while the page scrolls.
                BackButton(callbacks.onBack, onPicture = true)
            }
        }
    }
    sheet?.let { DetailsSheetView(it, state, callbacks) { sheet = null } }
}
