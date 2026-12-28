package de.juloc.jularr.phone.ui

import androidx.annotation.DrawableRes
import androidx.compose.foundation.Image
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.R
import de.juloc.jularr.core.app.media.LanguageCode

/**
 * Flags of the common film languages (flag-icons, MIT; the licence text is in assets/licenses). A language has the flag of the
 * country its name is best known for.
 */
@DrawableRes
internal fun flagOf(language: String): Int? = when (LanguageCode.of(language)) {
    "de" -> R.drawable.flag_de
    "en" -> R.drawable.flag_gb
    "ja" -> R.drawable.flag_jp
    "fr" -> R.drawable.flag_fr
    "es" -> R.drawable.flag_es
    "it" -> R.drawable.flag_it
    "pt" -> R.drawable.flag_pt
    "nl" -> R.drawable.flag_nl
    "pl" -> R.drawable.flag_pl
    "tr" -> R.drawable.flag_tr
    "ru" -> R.drawable.flag_ru
    "ko" -> R.drawable.flag_kr
    "zh" -> R.drawable.flag_cn
    "sv" -> R.drawable.flag_se
    "da" -> R.drawable.flag_dk
    "no", "nb", "nn" -> R.drawable.flag_no
    "fi" -> R.drawable.flag_fi
    "cs" -> R.drawable.flag_cz
    "uk" -> R.drawable.flag_ua
    "hi" -> R.drawable.flag_in
    "ar" -> R.drawable.flag_sa
    "sk" -> R.drawable.flag_sk
    "hu" -> R.drawable.flag_hu
    "ro" -> R.drawable.flag_ro
    "bg" -> R.drawable.flag_bg
    "el" -> R.drawable.flag_gr
    "he" -> R.drawable.flag_il
    "th" -> R.drawable.flag_th
    "vi" -> R.drawable.flag_vn
    "id" -> R.drawable.flag_id
    "ms" -> R.drawable.flag_my
    "hr" -> R.drawable.flag_hr
    "sr" -> R.drawable.flag_rs
    "sl" -> R.drawable.flag_si
    "et" -> R.drawable.flag_ee
    "lv" -> R.drawable.flag_lv
    "lt" -> R.drawable.flag_lt
    "is" -> R.drawable.flag_is
    else -> null
}

/** A flag with soft corners; a language without one shows its two letters. */
@Composable
internal fun Flag(language: String, width: Dp = 19.dp, height: Dp = 13.dp, color: Color = Phone.colors.text) {
    val flag = flagOf(language)
    if (flag != null) {
        Image(painterResource(flag), contentDescription = null, modifier = Modifier.size(width, height).clip(RoundedCornerShape(2.5.dp)))
    } else {
        Text(language.uppercase(), color = color, fontSize = 11.sp)
    }
}
