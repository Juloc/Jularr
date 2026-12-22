package de.juloc.jularr.tv.account

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.remember
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.Text
import de.juloc.jularr.tv.R
import de.juloc.jularr.tv.TvPill
import de.juloc.jularr.tv.TvPillKind
import de.juloc.jularr.tv.tryFocus
import de.juloc.jularr.tv.tvString

/** Adding an account: the code to type into Jularr on a phone or computer. [code] is null until the server gave one. */
@Composable
internal fun AccountCodeScreen(code: String?, onBack: () -> Unit) {
    val scheme = MaterialTheme.colorScheme
    val back = remember { FocusRequester() }
    LaunchedEffect(Unit) {
        repeat(FOCUS_FRAMES) {
            withFrameNanos { }
            if (back.tryFocus()) return@LaunchedEffect
        }
    }
    Column(
        Modifier.fillMaxSize().background(scheme.background),
        horizontalAlignment = Alignment.CenterHorizontally,
        verticalArrangement = Arrangement.spacedBy(AccountDimens.BlockGap, Alignment.CenterVertically),
    ) {
        Text(tvString(R.string.tv_account_add), color = scheme.onSurface, fontSize = AccountDimens.TitleSize, fontWeight = FontWeight.Medium)
        Text(
            tvString(R.string.tv_account_code_hint), color = scheme.onSurface, fontSize = AccountDimens.HintSize,
            lineHeight = AccountDimens.HintLine, textAlign = TextAlign.Center, modifier = Modifier.width(AccountDimens.TextWidth),
        )
        Box(Modifier.clip(RoundedCornerShape(AccountDimens.CodeCorner)).background(scheme.surface)) {
            Text(
                code?.let(::groupedCode) ?: "······", color = scheme.onSurface, fontSize = AccountDimens.CodeSize,
                letterSpacing = AccountDimens.CodeSpacing,
                modifier = Modifier.padding(horizontal = AccountDimens.CodePaddingHorizontal, vertical = AccountDimens.CodePaddingVertical),
            )
        }
        Text(tvString(R.string.tv_account_code_note), color = scheme.onSurfaceVariant, fontSize = AccountDimens.NoteSize)
        TvPill(tvString(R.string.tv_action_back), onBack, Modifier.focusRequester(back), TvPillKind.Button, icon = Icons.AutoMirrored.Filled.ArrowBack)
    }
}

private const val FOCUS_FRAMES = 10
