package de.juloc.jularr

import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.ui.Modifier
import de.juloc.jularr.core.app.texts.Texts
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.PhoneTheme
import de.juloc.jularr.phone.ui.ThemeChoice

class MainActivity : ComponentActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        ThemeChoice.restore(this)
        Texts.restore(this)
        enableEdgeToEdge()
        super.onCreate(savedInstanceState)
        setContent {
            PhoneTheme {
                Box(Modifier.fillMaxSize().background(Phone.colors.background))
            }
        }
    }
}
