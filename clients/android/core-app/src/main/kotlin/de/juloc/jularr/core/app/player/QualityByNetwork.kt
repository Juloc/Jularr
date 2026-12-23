package de.juloc.jularr.core.app.player

/** The quality a video starts with, from the viewer's two defaults. Null leaves the choice to the server. */
object QualityByNetwork {
    /** [metered] is a network that counts its data, as mobile data does. */
    fun pick(metered: Boolean, wifi: Int?, mobile: Int?): Int? = if (metered) mobile else wifi
}
