package de.juloc.jularr.phone.player

import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.StrokeJoin
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.graphics.vector.PathParser
import androidx.compose.ui.unit.dp

/** The icons of the player pictures that the app's set does not have, in the same stroke style. */
internal object PlayerIcons {
    val Pause by lazy { icon("pause", filled = "M6 4h4.4v16H6zM13.6 4H18v16h-4.4z") }
    val Rewind by lazy { icon("rewind", "M12 5a7.5 7.5 0 1 1-7.2 5.4M12 2L8.6 5 12 8") }
    val Forward by lazy { icon("forward", "M12 5a7.5 7.5 0 1 0 7.2 5.4M12 2l3.4 3L12 8") }
    val Pip by lazy {
        icon("pip", "M5.5 5h13a2.5 2.5 0 0 1 2.5 2.5v9a2.5 2.5 0 0 1-2.5 2.5h-13A2.5 2.5 0 0 1 3 16.5v-9A2.5 2.5 0 0 1 5.5 5z", filled = "M12 11.5h6.5v5H12z")
    }
    val Lock by lazy {
        icon("lock", "M8 10.5h8a2.5 2.5 0 0 1 2.5 2.5v4.5A2.5 2.5 0 0 1 16 20H8a2.5 2.5 0 0 1-2.5-2.5V13A2.5 2.5 0 0 1 8 10.5z", "M8.5 10.5V8a3.5 3.5 0 0 1 7 0v2.5")
    }
    val Next by lazy { icon("next", "M18.5 5v14", filled = "M5 5l10 7-10 7z") }
    val Gear by lazy {
        icon(
            "gear", "M8.7 12a3.3 3.3 0 1 0 6.6 0a3.3 3.3 0 1 0-6.6 0",
            "M10.3 3h3.4l.5 2.4 1.7.7 2-1.3 2.3 2.3-1.3 2 .7 1.7 2.4.5v3.4l-2.4.5-.7 1.7 1.3 2-2.3 2.3-2-1.3-1.7.7-.5 2.4" +
                "h-3.4l-.5-2.4-1.7-.7-2 1.3-2.3-2.3 1.3-2-.7-1.7L2 13.7v-3.4l2.4-.5.7-1.7-1.3-2 2.3-2.3 2 1.3 1.7-.7z",
        )
    }
    val Chapters by lazy { icon("chapters", "M4 6.5h16M4 12h16M4 17.5h10") }
    val Speed by lazy { icon("speed", "M4.5 17a8.5 8.5 0 1 1 15 0M12 14l3.5-4.5") }
    val FullScreen by lazy { icon("full-screen", "M4 9V4h5M20 9V4h-5M4 15v5h5M20 15v5h-5") }
    val Brightness by lazy {
        icon(
            "brightness", "M8 12a4 4 0 1 0 8 0a4 4 0 1 0-8 0",
            "M12 3v2M12 19v2M3 12h2M19 12h2M5.6 5.6L7 7M17 17l1.4 1.4M18.4 5.6L17 7M7 17l-1.4 1.4",
        )
    }
    val SkipForward by lazy { icon("skip-forward", filled = "M3 5.5l9 6.5-9 6.5zM12 5.5l9 6.5-9 6.5z") }
    val SkipBack by lazy { icon("skip-back", filled = "M21 5.5L12 12l9 6.5zM12 5.5L3 12l9 6.5z") }
    val Minus by lazy { icon("minus", "M5 12h14") }
    val Sync by lazy { icon("sync", "M4 12h3l2.5-6 4 12 2.5-6H20") }
    val Appearance by lazy { icon("appearance", "M6 8V5h12v3M12 5v14M9 19h6") }
    val Reset by lazy { icon("reset", "M19 12a7 7 0 0 1-12 4.9M5 12a7 7 0 0 1 12-4.9M17 3v4h-4M7 21v-4h4") }

    private fun icon(name: String, vararg strokes: String, filled: String? = null): ImageVector {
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
