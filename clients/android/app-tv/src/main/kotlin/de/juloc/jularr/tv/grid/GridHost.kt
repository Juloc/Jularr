package de.juloc.jularr.tv.grid

import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.remember
import androidx.lifecycle.ViewModelProvider
import androidx.lifecycle.ViewModelStore
import androidx.lifecycle.viewmodel.initializer
import androidx.lifecycle.viewmodel.viewModelFactory
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob

/** A list page's view model lives as long as the given server, account and rights are in use, like Search's. */
@Composable
internal fun <F> rememberGridViewModel(
    vararg owner: Any?,
    create: (CoroutineScope) -> GridViewModel<F>,
): GridViewModel<F> {
    val store = remember(*owner) { ViewModelStore() }
    DisposableEffect(store) { onDispose { store.clear() } }
    return remember(store) {
        val factory = viewModelFactory { initializer { create(CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)) } }
        @Suppress("UNCHECKED_CAST")
        ViewModelProvider(store, factory)[GridViewModel::class.java] as GridViewModel<F>
    }
}
