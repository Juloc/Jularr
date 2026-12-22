package de.juloc.jularr.phone.connect

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.input.KeyboardCapitalization
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.R
import de.juloc.jularr.core.model.DiscoveredJularrServer
import de.juloc.jularr.phone.ui.GroupLabel
import de.juloc.jularr.phone.ui.ListRow
import de.juloc.jularr.phone.ui.MainButton
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.PhoneCard
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.phoneString
import de.juloc.jularr.phone.ui.sideBarsPadding

private const val ADDRESS_HINT = "https://"

@Composable
internal fun ConnectScreen(
    servers: List<DiscoveredJularrServer>,
    busy: Boolean,
    unreachable: Boolean,
    onEdit: () -> Unit,
    onConnect: (String) -> Unit,
) {
    var address by rememberSaveable { mutableStateOf("") }
    Column(
        Modifier.fillMaxSize().statusBarsPadding().sideBarsPadding().imePadding().verticalScroll(rememberScrollState())
            .navigationBarsPadding()
            .padding(start = ConnectDimens.Side, end = ConnectDimens.Side, top = ConnectDimens.Top, bottom = 24.dp),
        horizontalAlignment = Alignment.CenterHorizontally,
    ) {
        BrandHeader(phoneString(R.string.mobile_connect_title))
        Spacer(Modifier.height(30.dp))
        Column(Modifier.fillMaxWidth()) {
            if (servers.isNotEmpty() && !unreachable) {
                GroupLabel(phoneString(R.string.mobile_connect_network))
                PhoneCard {
                    servers.forEach { server ->
                        ListRow(server.name, { onConnect(server.origin) }, icon = PhoneIcons.Globe, subtitle = server.origin) {
                            Icon(PhoneIcons.Chevron, contentDescription = null, tint = Phone.colors.muted, modifier = Modifier.size(18.dp))
                        }
                    }
                }
                Spacer(Modifier.height(24.dp))
            }
            val label = phoneString(R.string.mobile_connect_address)
            GroupLabel(label)
            AddressField(address, label, { address = it; onEdit() }, { onConnect(address) })
            if (unreachable) {
                Text(
                    phoneString(R.string.mobile_connect_unreachable), color = Phone.colors.error, fontSize = 14.sp,
                    modifier = Modifier.padding(start = 4.dp, end = 4.dp, top = 10.dp),
                )
            }
            MainButton(
                phoneString(R.string.mobile_connect_button), { onConnect(address) },
                Modifier.fillMaxWidth().padding(top = 14.dp), enabled = !busy,
            )
        }
    }
}

@Composable
private fun AddressField(value: String, label: String, onValueChange: (String) -> Unit, onDone: () -> Unit) {
    val colors = Phone.colors
    BasicTextField(
        value = value,
        onValueChange = onValueChange,
        singleLine = true,
        textStyle = TextStyle(color = colors.text, fontSize = 16.sp),
        cursorBrush = SolidColor(colors.accent),
        keyboardOptions = KeyboardOptions(
            capitalization = KeyboardCapitalization.None, autoCorrectEnabled = false,
            keyboardType = KeyboardType.Uri, imeAction = ImeAction.Go,
        ),
        keyboardActions = KeyboardActions(onGo = { onDone() }),
        modifier = Modifier.fillMaxWidth().semantics { contentDescription = label },
        decorationBox = { field ->
            Box(
                Modifier.fillMaxWidth().height(ConnectDimens.Field).clip(CircleShape).background(colors.soft)
                    .padding(horizontal = 20.dp),
                contentAlignment = Alignment.CenterStart,
            ) {
                if (value.isEmpty()) Text(ADDRESS_HINT, color = colors.muted, fontSize = 16.sp)
                field()
            }
        },
    )
}
