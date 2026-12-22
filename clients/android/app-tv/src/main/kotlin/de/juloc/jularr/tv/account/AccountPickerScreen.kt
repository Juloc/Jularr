package de.juloc.jularr.tv.account

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Add
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.tv.material3.Icon
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.Text
import de.juloc.jularr.tv.R
import de.juloc.jularr.tv.TvPalette
import de.juloc.jularr.tv.TvV1SavedAccount
import de.juloc.jularr.tv.tryFocus
import de.juloc.jularr.tv.tvCenteredStyle
import de.juloc.jularr.tv.tvString

/** "Who is watching?": the accounts stored on this TV as round letters, and one more round button to add another. */
@Composable
internal fun AccountPickerScreen(
    accounts: List<TvV1SavedAccount>,
    currentId: String?,
    onChoose: (String) -> Unit,
    onAdd: () -> Unit,
) {
    val start = remember { FocusRequester() }
    val startIndex = accounts.indexOfFirst { it.id == currentId }.coerceAtLeast(0)
    LaunchedEffect(Unit) {
        repeat(FOCUS_FRAMES) {
            withFrameNanos { }
            if (start.tryFocus()) return@LaunchedEffect
        }
    }
    Column(
        Modifier.fillMaxSize().background(MaterialTheme.colorScheme.background),
        horizontalAlignment = Alignment.CenterHorizontally,
        verticalArrangement = Arrangement.spacedBy(AccountDimens.TitleGap, Alignment.CenterVertically),
    ) {
        Text(
            tvString(R.string.tv_account_who), color = MaterialTheme.colorScheme.onSurface,
            fontSize = AccountDimens.TitleSize, fontWeight = FontWeight.Medium,
        )
        LazyRow(
            Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.spacedBy(AccountDimens.AvatarGap, Alignment.CenterHorizontally),
        ) {
            itemsIndexed(accounts, key = { _, account -> account.id }) { index, account ->
                val name = accountName(account) ?: tvString(R.string.tv_account_unnamed, index + 1)
                Avatar(name, TvPalette.accountColor(index), if (index == startIndex) start else null, { onChoose(account.id) }) {
                    Text(avatarLetter(name), color = TvPalette.OnSurface, style = tvCenteredStyle(AccountDimens.LetterSize))
                }
            }
            item(key = "add") {
                Avatar(tvString(R.string.tv_account_add), MaterialTheme.colorScheme.surfaceVariant, if (accounts.isEmpty()) start else null, onAdd) {
                    Icon(Icons.Filled.Add, contentDescription = null, tint = MaterialTheme.colorScheme.onSurface, modifier = Modifier.size(AccountDimens.PlusSize))
                }
            }
        }
    }
}

@Composable
private fun Avatar(name: String, color: Color, requester: FocusRequester?, onClick: () -> Unit, content: @Composable () -> Unit) {
    var focused by remember { mutableStateOf(false) }
    Column(horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(AccountDimens.NameGap)) {
        Box(
            Modifier
                .size(AccountDimens.AvatarSlot)
                .then(if (requester != null) Modifier.focusRequester(requester) else Modifier)
                // Observe focus before the focus target that selectable adds, or the change is never seen.
                .onFocusChanged { focused = it.isFocused }
                .clip(CircleShape)
                .border(AccountDimens.Ring, if (focused) MaterialTheme.colorScheme.inverseSurface else Color.Transparent, CircleShape)
                .selectable(selected = false, interactionSource = null, indication = null, onClick = onClick),
            contentAlignment = Alignment.Center,
        ) {
            Box(Modifier.size(AccountDimens.Avatar).clip(CircleShape).background(color), contentAlignment = Alignment.Center) { content() }
        }
        Text(name, color = MaterialTheme.colorScheme.onSurface, style = tvCenteredStyle(AccountDimens.NameSize, FontWeight.Normal), maxLines = 1)
    }
}

private const val FOCUS_FRAMES = 10
