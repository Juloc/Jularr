package de.juloc.jularr.phone.connect

import androidx.compose.foundation.Image
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.ColorFilter
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.R
import de.juloc.jularr.phone.ui.Phone

internal object ConnectDimens {
    val Side = 20.dp
    val Top = 52.dp
    val Logo = 84.dp
    val Field = 52.dp
    val CodeSize = 40.sp
}

/** The mark and the title of the pages before sign-in. */
@Composable
internal fun BrandHeader(title: String) {
    Image(
        painterResource(R.drawable.brand_mark), contentDescription = null,
        colorFilter = ColorFilter.tint(Phone.colors.brand), modifier = Modifier.size(ConnectDimens.Logo),
    )
    Text(
        title, fontSize = 26.sp, lineHeight = 29.sp, fontWeight = FontWeight.Medium, textAlign = TextAlign.Center,
        modifier = Modifier.padding(top = 18.dp),
    )
}
