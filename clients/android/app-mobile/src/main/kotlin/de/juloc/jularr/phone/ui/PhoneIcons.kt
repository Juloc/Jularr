package de.juloc.jularr.phone.ui

import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.StrokeJoin
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.graphics.vector.PathParser
import androidx.compose.ui.unit.dp

/** The stroke icons of the approved pictures, on a 24 dp grid. The colour comes from the Icon's tint. */
internal object PhoneIcons {
    val Home by lazy { icon("home", "M4 11l8-7 8 7v9h-5.5v-6h-5v6H4z") }
    val Search by lazy { icon("search", circle(11f, 11f, 6.5f), "M16 16l4.5 4.5") }
    val Library by lazy { icon("library", box(4f, 4f, 4f, 16f, 1f), box(10f, 4f, 4f, 16f, 1f), "M17 5l3.5 14.5") }
    private const val HEART = "M12 19.5C7 16 3.8 12.9 3.8 9.4A4.4 4.4 0 0 1 12 7.2A4.4 4.4 0 0 1 20.2 9.4C20.2 12.9 17 16 12 19.5z"
    val Heart by lazy { icon("heart", HEART) }
    val HeartFilled by lazy { icon("heart-filled", HEART, filled = HEART) }
    val Back by lazy { icon("back", "M15 5l-7 7 7 7") }
    val Down by lazy { icon("down", "M6 9l6 6 6-6") }
    val Up by lazy { icon("up", "M6 15l6-6 6 6") }
    val Chevron by lazy { icon("chevron", "M9 6l6 6-6 6") }
    val Check by lazy { icon("check", "M5 12.5l4.5 4.5L19 7.5") }
    val Plus by lazy { icon("plus", "M12 5v14M5 12h14") }
    val Close by lazy { icon("close", "M6 6l12 12M18 6L6 18") }
    val Info by lazy { icon("info", circle(12f, 12f, 8.5f), "M12 11v5.5M12 7.6v.2") }
    val Globe by lazy {
        icon("globe", circle(12f, 12f, 8.5f), "M3.5 12h17M12 3.5c5 5 5 12 0 17M12 3.5c-5 5-5 12 0 17")
    }
    val Error by lazy { icon("error", "M12 4l9 16H3zM12 10v4.5M12 17v.2") }
    val Offline by lazy {
        icon("offline", "M3 9a14 14 0 0 1 18 0M6 12.8a9.5 9.5 0 0 1 12 0M9.2 16.4a4.5 4.5 0 0 1 5.6 0M4 4l16 16")
    }
    val SignOut by lazy { icon("sign-out", "M14 4H6v16h8M11 12h9M17 9l3 3-3 3") }
    val Play by lazy { icon("play", filled = "M7 4.8v14.4a1 1 0 0 0 1.5.86l12-7.2a1 1 0 0 0 0-1.72l-12-7.2A1 1 0 0 0 7 4.8z") }
    val Audio by lazy {
        icon("audio", "M15.5 9a4.5 4.5 0 0 1 0 6M18 6.5a8 8 0 0 1 0 11", filled = "M4 9.5h3.5L12 5.5v13L7.5 14.5H4z")
    }
    val Subtitles by lazy {
        icon("subtitles", box(3.5f, 5.5f, 17f, 13f, 2.5f), "M7 11h3M13 11h4M7 14.5h6M16 14.5h1")
    }
    val Bell by lazy { icon("bell", "M6 16v-5a6 6 0 0 1 12 0v5l1.5 2h-15zM10 20.5h4") }
    val Versions by lazy {
        icon("versions", box(3f, 6f, 18f, 12f, 2.5f), "M7 9.5v5M10.5 9.5v5M7 12h3.5M14 9.5v5h1.2a2.3 2.3 0 0 0 0-5z")
    }
    val Download by lazy { icon("download", "M12 4v11M7.5 11l4.5 4.5 4.5-4.5M5 20h14") }
    val Look by lazy { icon("look", circle(12f, 12f, 8.5f), filled = "M12 3.5a8.5 8.5 0 0 1 0 17z") }
    val Devices by lazy { icon("devices", box(3f, 5f, 13f, 10f, 2f), box(17f, 9f, 5f, 10f, 1.5f), "M7 19h6") }
    val Device by lazy { icon("device", box(7f, 3f, 10f, 18f, 2.5f), "M11 18h2") }
    val Statistics by lazy { icon("statistics", "M5 20V11M12 20V4M19 20v-6") }
    val Update by lazy { icon("update", "M5 12a7 7 0 0 1 12-5l2 2M19 5v4h-4M19 12a7 7 0 0 1-12 5l-2-2M5 19v-4h4") }

    val Tv by lazy { icon("tv", box(3f, 5f, 18f, 12f, 2f), "M8.5 20.5h7") }
    val Keyboard by lazy { icon("keyboard", box(2.5f, 6f, 19f, 12.5f, 2.5f), "M6 10h.2M10 10h.2M14 10h.2M18 10h.2M8 14.7h8") }
    val More by lazy { icon("more", filled = circle(12f, 5.5f, 1.8f) + circle(12f, 12f, 1.8f) + circle(12f, 18.5f, 1.8f)) }

    /** Two sliders: the filters of a list. */
    val Filter by lazy { icon("filter", "M4 7h9M17 7h3M4 17h3M11 17h9", circle(15f, 7f, 2f), circle(9f, 17f, 2f)) }
    val All by lazy { icon("all", "M4 4h6v6H4zM14 4h6v6h-6zM4 14h6v6H4zM14 14h6v6h-6z") }
    val Film by lazy { icon("film", box(3f, 4f, 18f, 16f, 2f), "M8 4v16M16 4v16M3 9h5M3 15h5M16 9h5M16 15h5") }
    val Series by lazy { icon("series", box(3f, 7f, 18f, 13f, 2f), "M8 2l4 5 4-5") }
    val Star by lazy { icon("star", "M12 4l2.4 5 5.6.7-4.1 3.8 1.1 5.5-5-2.8-5 2.8 1.1-5.5L4 9.7 9.6 9z") }

    internal fun circle(x: Float, y: Float, r: Float) = "M${x - r} ${y}a$r $r 0 1 0 ${2 * r} 0a$r $r 0 1 0 ${-2 * r} 0z"

    internal fun box(x: Float, y: Float, width: Float, height: Float, r: Float) =
        "M${x + r} ${y}h${width - 2 * r}a$r $r 0 0 1 $r ${r}v${height - 2 * r}a$r $r 0 0 1 ${-r} ${r}" +
            "h${-(width - 2 * r)}a$r $r 0 0 1 ${-r} ${-r}v${-(height - 2 * r)}a$r $r 0 0 1 $r ${-r}z"

    internal fun icon(name: String, vararg strokes: String, filled: String? = null): ImageVector {
        val builder = ImageVector.Builder(name, 24.dp, 24.dp, 24f, 24f)
        strokes.forEach {
            builder.addPath(
                PathParser().parsePathString(it).toNodes(),
                stroke = SolidColor(Color.Black), strokeLineWidth = 1.9f,
                strokeLineCap = StrokeCap.Round, strokeLineJoin = StrokeJoin.Round,
            )
        }
        if (filled != null) builder.addPath(PathParser().parsePathString(filled).toNodes(), fill = SolidColor(Color.Black))
        return builder.build()
    }
}
