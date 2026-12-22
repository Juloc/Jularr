package de.juloc.jularr.phone.search

import androidx.annotation.StringRes
import de.juloc.jularr.R

/** The names of the server's genre ids. An id the app has no name for is not offered. */
@StringRes
internal fun genreName(id: Int): Int? = when (id) {
    1 -> R.string.mobile_genre_action
    2 -> R.string.mobile_genre_adventure
    3 -> R.string.mobile_genre_comedy
    4 -> R.string.mobile_genre_drama
    5 -> R.string.mobile_genre_ecchi
    6 -> R.string.mobile_genre_fantasy
    7 -> R.string.mobile_genre_hentai
    8 -> R.string.mobile_genre_horror
    9 -> R.string.mobile_genre_mahou_shoujo
    10 -> R.string.mobile_genre_mecha
    11 -> R.string.mobile_genre_music
    12 -> R.string.mobile_genre_mystery
    13 -> R.string.mobile_genre_psychological
    14 -> R.string.mobile_genre_romance
    15 -> R.string.mobile_genre_science_fiction
    16 -> R.string.mobile_genre_slice_of_life
    17 -> R.string.mobile_genre_sports
    18 -> R.string.mobile_genre_supernatural
    19 -> R.string.mobile_genre_thriller
    20 -> R.string.mobile_genre_animation
    21 -> R.string.mobile_genre_crime
    22 -> R.string.mobile_genre_documentary
    23 -> R.string.mobile_genre_family
    24 -> R.string.mobile_genre_history
    25 -> R.string.mobile_genre_tv_movie
    26 -> R.string.mobile_genre_war
    27 -> R.string.mobile_genre_western
    28 -> R.string.mobile_genre_kids
    29 -> R.string.mobile_genre_news
    30 -> R.string.mobile_genre_reality
    31 -> R.string.mobile_genre_soap
    32 -> R.string.mobile_genre_talk
    33 -> R.string.mobile_genre_politics
    else -> null
}
