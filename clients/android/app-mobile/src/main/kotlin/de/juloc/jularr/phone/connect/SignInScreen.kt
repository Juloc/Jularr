package de.juloc.jularr.phone.connect

import androidx.activity.compose.BackHandler
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.R
import de.juloc.jularr.core.app.server.ServerOrigin
import de.juloc.jularr.core.app.session.groupedCode
import de.juloc.jularr.phone.ui.MainButton
import de.juloc.jularr.phone.ui.MessageState
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.Spinner
import de.juloc.jularr.phone.ui.phoneString
import de.juloc.jularr.phone.ui.sideBarsPadding

/** Sign in in the browser of this phone, or with the code at a computer. There is no password field in the app. */
@Composable
internal fun SignInScreen(
    origin: String,
    code: String?,
    failed: Boolean,
    onOpenBrowser: (String) -> Unit,
    onRetry: () -> Unit,
    onBack: () -> Unit,
) {
    BackHandler(onBack = onBack)
    if (failed) {
        MessageState(
            phoneString(R.string.mobile_state_offline), icon = PhoneIcons.Offline,
            action = phoneString(R.string.mobile_state_retry), onAction = onRetry,
        )
        return
    }
    val colors = Phone.colors
    Column(
        Modifier.fillMaxSize().statusBarsPadding().sideBarsPadding().verticalScroll(rememberScrollState())
            .navigationBarsPadding()
            .padding(start = ConnectDimens.Side, end = ConnectDimens.Side, top = ConnectDimens.Top, bottom = 24.dp),
        horizontalAlignment = Alignment.CenterHorizontally,
    ) {
        BrandHeader(phoneString(R.string.mobile_sign_in_title))
        Text(ServerOrigin.display(origin), color = colors.meta, fontSize = 14.5.sp, modifier = Modifier.padding(top = 6.dp))
        MainButton(
            phoneString(R.string.mobile_sign_in_browser), { code?.let(onOpenBrowser) },
            Modifier.fillMaxWidth().padding(top = 34.dp), enabled = code != null,
        )
        Text(
            phoneString(R.string.mobile_sign_in_or), color = colors.muted, fontSize = 14.sp,
            modifier = Modifier.padding(top = 26.dp, bottom = 18.dp),
        )
        Text(
            phoneString(R.string.mobile_sign_in_code_hint), color = colors.meta, fontSize = 14.5.sp, lineHeight = 21.sp,
            textAlign = TextAlign.Center, modifier = Modifier.widthIn(max = 280.dp),
        )
        // The room of the code stays while it is fetched.
        Text(
            code?.let(::groupedCode) ?: " ", fontSize = ConnectDimens.CodeSize, fontWeight = FontWeight.Medium,
            letterSpacing = 3.sp, modifier = Modifier.padding(top = 18.dp, bottom = 14.dp),
        )
        Row(horizontalArrangement = Arrangement.spacedBy(14.dp), verticalAlignment = Alignment.CenterVertically) {
            Spinner()
            Text(phoneString(R.string.mobile_sign_in_waiting), color = colors.meta, fontSize = 14.5.sp)
        }
    }
}
