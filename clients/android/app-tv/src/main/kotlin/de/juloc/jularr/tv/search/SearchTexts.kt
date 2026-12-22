package de.juloc.jularr.tv.search

import androidx.annotation.DrawableRes
import androidx.annotation.StringRes
import de.juloc.jularr.tv.R

/** The names of the server's ids, in the words of the website's Discover filter. An id the app has no name for is not offered. */
internal object SearchTexts {
    @StringRes
    fun genre(id: Int): Int? = when (id) {
        1 -> R.string.tv_search_genre_action
        2 -> R.string.tv_search_genre_adventure
        3 -> R.string.tv_search_genre_comedy
        4 -> R.string.tv_search_genre_drama
        5 -> R.string.tv_search_genre_ecchi
        6 -> R.string.tv_search_genre_fantasy
        7 -> R.string.tv_search_genre_hentai
        8 -> R.string.tv_search_genre_horror
        9 -> R.string.tv_search_genre_mahou_shoujo
        10 -> R.string.tv_search_genre_mecha
        11 -> R.string.tv_search_genre_music
        12 -> R.string.tv_search_genre_mystery
        13 -> R.string.tv_search_genre_psychological
        14 -> R.string.tv_search_genre_romance
        15 -> R.string.tv_search_genre_science_fiction
        16 -> R.string.tv_search_genre_slice_of_life
        17 -> R.string.tv_search_genre_sports
        18 -> R.string.tv_search_genre_supernatural
        19 -> R.string.tv_search_genre_thriller
        20 -> R.string.tv_search_genre_animation
        21 -> R.string.tv_search_genre_crime
        22 -> R.string.tv_search_genre_documentary
        23 -> R.string.tv_search_genre_family
        24 -> R.string.tv_search_genre_history
        25 -> R.string.tv_search_genre_tv_movie
        26 -> R.string.tv_search_genre_war
        27 -> R.string.tv_search_genre_western
        28 -> R.string.tv_search_genre_kids
        29 -> R.string.tv_search_genre_news
        30 -> R.string.tv_search_genre_reality
        31 -> R.string.tv_search_genre_soap
        32 -> R.string.tv_search_genre_talk
        33 -> R.string.tv_search_genre_politics
        else -> null
    }

    @StringRes
    fun sort(id: Int): Int? = when (id) {
        SortId.TRENDING -> R.string.tv_search_sort_trending
        SortId.POPULARITY -> R.string.tv_search_sort_popularity
        SortId.SCORE -> R.string.tv_search_sort_score
        SortId.FAVOURITES -> R.string.tv_search_sort_favourites
        SortId.ADDED -> R.string.tv_search_sort_added
        SortId.RELEASED -> R.string.tv_search_sort_released
        SortId.TITLE -> R.string.tv_search_sort_title
        else -> null
    }

    @StringRes
    fun country(code: String): Int? = when (code.uppercase()) {
        "US" -> R.string.tv_search_country_us
        "GB" -> R.string.tv_search_country_gb
        "DE" -> R.string.tv_search_country_de
        "FR" -> R.string.tv_search_country_fr
        "ES" -> R.string.tv_search_country_es
        "IT" -> R.string.tv_search_country_it
        "JP" -> R.string.tv_search_country_jp
        "KR" -> R.string.tv_search_country_kr
        "CN" -> R.string.tv_search_country_cn
        "IN" -> R.string.tv_search_country_in
        "TW" -> R.string.tv_search_country_tw
        else -> null
    }

    /** Flags exist for the countries the server offers except Taiwan, whose line has no flag. */
    @DrawableRes
    fun flag(code: String): Int? = when (code.uppercase()) {
        "US" -> R.drawable.tv_flag_us
        "GB" -> R.drawable.tv_flag_gb
        "DE" -> R.drawable.tv_flag_de
        "FR" -> R.drawable.tv_flag_fr
        "ES" -> R.drawable.tv_flag_es
        "IT" -> R.drawable.tv_flag_it
        "JP" -> R.drawable.tv_flag_jp
        "KR" -> R.drawable.tv_flag_kr
        "CN" -> R.drawable.tv_flag_cn
        "IN" -> R.drawable.tv_flag_in
        else -> null
    }
}
