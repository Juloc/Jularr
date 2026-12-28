package de.juloc.jularr.phone.ui

import androidx.compose.ui.graphics.vector.ImageVector

/** The icon of every genre id of the server, in the stroke style of [PhoneIcons]; a tag for a genre the app does not know. */
internal object GenreIcons {
    fun of(id: Int?): ImageVector = icons[id]?.value ?: unknown

    private val unknown by lazy { draw("genre", "M4 4h7l9 9-7 7-9-9zM8.5 8.5v.01") }

    private fun genre(vararg strokes: String) = lazy { draw("genre", *strokes) }

    private fun draw(name: String, vararg strokes: String) = PhoneIcons.icon(name, *strokes)

    private fun circle(x: Float, y: Float, r: Float) = PhoneIcons.circle(x, y, r)

    private fun box(x: Float, y: Float, width: Float, height: Float, r: Float) = PhoneIcons.box(x, y, width, height, r)

    private val icons: Map<Int, Lazy<ImageVector>> by lazy {
        mapOf(
            1 to genre("M13 3L5 14h6l-1 7 8-11h-6z"),
            2 to genre(circle(12f, 12f, 9f), "M15.5 8.5l-2 5-5 2 2-5z"),
            3 to genre(circle(12f, 12f, 9f), "M8.5 14a4 4 0 0 0 7 0M9 9.5v.01M15 9.5v.01"),
            4 to genre("M4 5c5 2 11 2 16 0v7c0 5-4 8-8 8s-8-3-8-8zM8 11h2.5M13.5 11H16M9 16c2-1.5 4-1.5 6 0"),
            5 to genre("M3 12c3-3 5-6 7-6 1 0 1.5 1 2 1s1-1 2-1c2 0 4 3 7 6-3 4-6 6-9 6s-6-2-9-6zM3 12c4 1.5 14 1.5 18 0"),
            6 to genre("M4 20L15 9M14 4v3M12.5 5.5h3M19 9v3M17.5 10.5h3M19 3v.01"),
            7 to genre(circle(12f, 12f, 9f), "M7.5 10L9 9v6", circle(14.5f, 10.5f, 1.5f), circle(14.5f, 13.6f, 1.6f)),
            8 to genre("M5 20V11a7 7 0 0 1 14 0v9l-2.5-2-2.2 2-2.3-2-2.3 2-2.2-2zM9.5 10.5v.01M14.5 10.5v.01"),
            9 to genre("M12 2.5l1.8 3.7 4 .6-2.9 2.8.7 4-3.6-1.9-3.6 1.9.7-4-2.9-2.8 4-.6zM12 14v7.5"),
            10 to genre(box(5f, 8f, 14f, 11f, 2f), "M12 8V4M9 13v.01M15 13v.01M9 16h6M2.5 12v3M21.500 12v3"),
            11 to genre(circle(7f, 17f, 3f), circle(17f, 15f, 3f), "M10 17V6l10-2v11"),
            12 to genre(circle(12f, 12f, 9f), "M9.5 9.5a2.5 2.5 0 1 1 3.5 2.3c-.7.4-1 .9-1 1.7M12 17v.01"),
            13 to genre("M12 12a1.5 1.5 0 0 1 3 0a3 3 0 0 1-6 0a4.5 4.5 0 0 1 9 0a6 6 0 0 1-12 0a7.5 7.5 0 0 1 7.5-7.5"),
            14 to genre("M12 20s-8-4.7-8-10.5A4.5 4.5 0 0 1 12 7a4.5 4.5 0 0 1 8 2.5C20 15.300 12 20 12 20z"),
            15 to genre(
                "M6 14c-2 1-2.5 3.5-2.5 6 2.5 0 5-.5 6-2.5M9 15l-3-3c2-5 6-8.5 14-8.5C20 11.5 16.5 15.5 12 18zM15 9v.01",
            ),
            16 to genre("M5 9h11v6a4 4 0 0 1-4 4H9a4 4 0 0 1-4-4zM16 10h1.5a2.5 2.5 0 0 1 0 5H16M8 3v3M12 3v3"),
            17 to genre(circle(12f, 12f, 9f), "M5.5 6c4 3 4 9 0 12M18.5 6c-4 3-4 9 0 12"),
            18 to genre("M19 15a8 8 0 1 1-10-10 7 7 0 0 0 10 10zM17 4v4M15 6h4"),
            19 to genre("M2.5 12C5 7.5 8.5 5.5 12 5.5s7 2 9.5 6.5c-2.5 4.5-6 6.500-9.500 6.500s-7-2-9.500-6.500z", circle(12f, 12f, 2.8f)),
            20 to genre("M20 4L10 14M9 13a3.5 3.5 0 0 0-4 3.5C5 18.5 4 20 3 20h6a3.5 3.5 0 0 0 3-4z"),
            21 to genre(
                "M12 11v3c0 3 .5 5 1.5 7M8.5 18c-.4-1.5-.5-3-.5-6a4 4 0 0 1 8 0v2c0 2 .3 3.5 1 5M5 15c-.3-5 0-10 7-10 5 0 7.5 3 7 9",
            ),
            22 to genre(box(3f, 7f, 12f, 11f, 2f), "M15 11l6-3v9l-6-3z"),
            23 to genre(circle(8f, 7f, 3f), circle(17f, 9f, 2.2f), "M3 20v-2a5 5 0 0 1 10 0v2M15 14.5a3.5 3.5 0 0 1 6 2.5v3"),
            24 to genre("M5 4h12a2 2 0 0 1 2 2v14H7a2 2 0 0 1-2-2zM5 18a2 2 0 0 1 2-2h12"),
            25 to genre(box(3f, 4f, 18f, 13f, 2f), "M10 8l5 2.5-5 2.5zM8 20.500h8"),
            26 to genre("M12 3l8 3v6c0 5-3.5 8-8 9-4.5-1-8-4-8-9V6z"),
            27 to genre("M3 15c3 3.5 15 3.5 18 0M7 16c0-5 .8-9 3-9 1 0 1.2 1 2 1s1-1 2-1c2.2 0 3 4 3 9"),
            28 to genre(circle(12f, 9f, 6f), "M12 15l-1.2 2h2.4zM12 17c-2 1.5 2 2.5 0 4"),
            29 to genre("M4 5h13v13a2 2 0 0 0 2 2H6a2 2 0 0 1-2-2zM17 9h3v9a2 2 0 0 1-2 2M7.500 9h6M7.500 12.500h6M7.500 16h4"),
            30 to genre(circle(12f, 8f, 3.5f), "M5 20a7 7 0 0 1 14 0"),
            31 to genre(circle(9f, 14f, 5.5f), circle(17f, 7.5f, 3f), circle(17f, 17.5f, 1.8f)),
            32 to genre("M4 5h16v11H10l-5 4v-4H4zM8 9h8M8 12h5"),
            33 to genre("M3 20h18M4 9l8-5 8 5zM6 12v5M10 12v5M14 12v5M18 12v5"),
        )
    }
}
