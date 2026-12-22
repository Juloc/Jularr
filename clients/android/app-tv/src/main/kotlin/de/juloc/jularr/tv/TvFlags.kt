package de.juloc.jularr.tv

import androidx.annotation.DrawableRes

/**
 * Flags of the common film languages (flag-icons, MIT; the licence text is in assets/licenses). A language has the flag of the
 * country its name is best known for; where a coat of arms would make the file large the plain civil flag stands in.
 */
internal object TvFlags {
    @DrawableRes
    fun of(language: String): Int? = when (TvLanguage.code(language)) {
        "de" -> R.drawable.tv_flag_de
        "en" -> R.drawable.tv_flag_gb
        "ja" -> R.drawable.tv_flag_jp
        "fr" -> R.drawable.tv_flag_fr
        "es" -> R.drawable.tv_flag_es
        "it" -> R.drawable.tv_flag_it
        "pt" -> R.drawable.tv_flag_pt
        "nl" -> R.drawable.tv_flag_nl
        "pl" -> R.drawable.tv_flag_pl
        "tr" -> R.drawable.tv_flag_tr
        "ru" -> R.drawable.tv_flag_ru
        "ko" -> R.drawable.tv_flag_kr
        "zh" -> R.drawable.tv_flag_cn
        "sv" -> R.drawable.tv_flag_se
        "da" -> R.drawable.tv_flag_dk
        "no", "nb", "nn" -> R.drawable.tv_flag_no
        "fi" -> R.drawable.tv_flag_fi
        "cs" -> R.drawable.tv_flag_cz
        "uk" -> R.drawable.tv_flag_ua
        "hi" -> R.drawable.tv_flag_in
        "ar" -> R.drawable.tv_flag_sa
        else -> null
    }
}
