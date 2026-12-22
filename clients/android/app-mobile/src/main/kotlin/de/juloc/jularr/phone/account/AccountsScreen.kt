package de.juloc.jularr.phone.account

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.R
import de.juloc.jularr.core.app.session.SavedAccount
import de.juloc.jularr.core.app.session.accountName
import de.juloc.jularr.core.app.session.avatarLetter
import de.juloc.jularr.phone.ui.Avatar
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.accountColor
import de.juloc.jularr.phone.ui.phoneString

private object AccountDimens {
    val Top = 210.dp
    val Circle = 78.dp
    val Gap = 28.dp
}

/** "Who is watching?": the accounts of this phone and one more. */
@Composable
internal fun AccountsScreen(accounts: List<SavedAccount>, onChoose: (String) -> Unit, onAdd: () -> Unit) {
    Column(
        Modifier.fillMaxSize().statusBarsPadding().padding(top = AccountDimens.Top),
        horizontalAlignment = Alignment.CenterHorizontally,
    ) {
        Text(
            phoneString(R.string.mobile_account_who), fontSize = 26.sp, fontWeight = FontWeight.Medium,
            modifier = Modifier.padding(bottom = 34.dp),
        )
        LazyRow(
            Modifier.fillMaxWidth(),
            contentPadding = PaddingValues(horizontal = 16.dp),
            horizontalArrangement = Arrangement.spacedBy(AccountDimens.Gap, Alignment.CenterHorizontally),
        ) {
            itemsIndexed(accounts, key = { _, account -> account.id }) { index, account ->
                val name = accountName(account) ?: phoneString(R.string.mobile_account_unnamed, index + 1)
                Entry(name, { onChoose(account.id) }) {
                    Avatar(avatarLetter(name), accountColor(index), AccountDimens.Circle, 30.sp)
                }
            }
            item(key = "add") {
                Entry(phoneString(R.string.mobile_account_add), onAdd) {
                    Box(
                        Modifier.size(AccountDimens.Circle).clip(CircleShape).background(Phone.colors.high),
                        contentAlignment = Alignment.Center,
                    ) {
                        Icon(PhoneIcons.Plus, contentDescription = null, modifier = Modifier.size(30.dp))
                    }
                }
            }
        }
    }
}

@Composable
private fun Entry(name: String, onClick: () -> Unit, circle: @Composable () -> Unit) {
    Column(
        Modifier.clickable(onClick = onClick),
        horizontalAlignment = Alignment.CenterHorizontally,
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        circle()
        Text(name, fontSize = 14.5.sp, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.widthIn(max = 110.dp))
    }
}
