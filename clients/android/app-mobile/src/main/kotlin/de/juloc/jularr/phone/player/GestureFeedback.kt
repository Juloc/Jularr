package de.juloc.jularr.phone.player

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.GenericShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.Rect
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.R
import de.juloc.jularr.core.app.player.HoldSpeed
import de.juloc.jularr.core.app.player.TimeText
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.phoneString
import java.text.NumberFormat

/** A half ellipse that fills the side of the picture. */
private fun sideShape(side: Int) = GenericShape { size, _ ->
    val left = if (side > 0) 0f else -size.width
    addOval(Rect(left, -size.height * 0.1f, left + size.width * 2, size.height * 1.1f))
}

/** What a swipe, a double tap or holding does. */
@Composable
internal fun BoxScope.GestureFeedback(screen: PlayerScreenState, fast: Boolean, compact: Boolean) {
    if (fast) {
        Row(
            Modifier.align(Alignment.TopCenter).padding(top = if (compact) 10.dp else 20.dp).height(34.dp)
                .clip(CircleShape).background(PlayerShade.Button).padding(horizontal = 14.dp),
            horizontalArrangement = Arrangement.spacedBy(7.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            ChipIcon(PlayerIcons.Speed, Color.White)
            Text(
                TimeText.speed(HoldSpeed.FAST, playerLocale()),
                color = Color.White, fontSize = 14.5.sp, fontWeight = FontWeight.Medium,
            )
        }
    }
    screen.level?.let { swipe ->
        val label = phoneString(if (swipe.volume) R.string.mobile_player_volume else R.string.mobile_player_brightness)
        Box(
            Modifier.align(if (swipe.volume) Alignment.CenterEnd else Alignment.CenterStart)
                .padding(horizontal = if (compact) 16.dp else 40.dp).size(44.dp, if (compact) 140.dp else 190.dp)
                .clip(RoundedCornerShape(22.dp)).background(PlayerShade.Button)
                .semantics { contentDescription = label },
        ) {
            Box(Modifier.align(Alignment.BottomCenter).fillMaxWidth().fillMaxHeight(swipe.level ?: 0f).background(Phone.colors.accent))
            Icon(
                if (swipe.volume) PhoneIcons.Audio else PlayerIcons.Brightness, contentDescription = null,
                tint = if ((swipe.level ?: 0f) > 0.15f) Phone.colors.onAccent else Color.White,
                modifier = Modifier.align(Alignment.BottomCenter).padding(bottom = 12.dp).size(22.dp),
            )
        }
    }
    screen.level?.let { LevelCard(it, compact, Modifier.align(Alignment.Center)) }
    screen.skip?.let { skip ->
        Box(
            Modifier.align(if (skip.side > 0) Alignment.CenterEnd else Alignment.CenterStart)
                .fillMaxHeight().width(if (compact) 160.dp else 300.dp)
                .clip(sideShape(skip.side)).background(PlayerShade.Half),
            contentAlignment = Alignment.Center,
        ) {
            Column(horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Icon(
                    if (skip.side > 0) PlayerIcons.SkipForward else PlayerIcons.SkipBack, contentDescription = null,
                    tint = Color.White, modifier = Modifier.size(38.dp),
                )
                Text(
                    phoneString(R.string.mobile_player_seconds, (skip.totalMs / 1000).toInt()),
                    color = Color.White, fontSize = 15.sp, fontWeight = FontWeight.Medium,
                )
            }
        }
    }
}

/** The level in figures in the middle of the picture, like the time while seeking. */
@Composable
private fun LevelCard(swipe: LevelSwipe, compact: Boolean, modifier: Modifier = Modifier) {
    val text = swipe.level?.let { NumberFormat.getPercentInstance(playerLocale()).format(it.toDouble()) }
        ?: phoneString(R.string.mobile_player_brightness_automatic)
    Row(
        modifier.clip(RoundedCornerShape(if (compact) 14.dp else 18.dp)).background(PlayerShade.Button)
            .padding(horizontal = if (compact) 16.dp else 22.dp, vertical = if (compact) 10.dp else 14.dp),
        horizontalArrangement = Arrangement.spacedBy(if (compact) 10.dp else 14.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Icon(
            if (swipe.volume) PhoneIcons.Audio else PlayerIcons.Brightness, contentDescription = null,
            tint = Color.White, modifier = Modifier.size(if (compact) 22.dp else 30.dp),
        )
        Text(text, color = Color.White, fontSize = if (compact) 20.sp else 28.sp, fontWeight = FontWeight.Medium)
    }
}
