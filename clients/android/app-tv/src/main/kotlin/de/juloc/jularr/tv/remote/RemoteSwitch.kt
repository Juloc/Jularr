package de.juloc.jularr.tv.remote

import android.content.Context
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow

/** "Handy darf steuern": kept on this TV, on by default. */
internal object RemoteSwitch {
    private const val PREFERENCES = "jularr_tv_remote"
    private const val KEY_ALLOWED = "allowed"

    private val mutable = MutableStateFlow(true)
    val allowed: StateFlow<Boolean> = mutable.asStateFlow()

    fun restore(context: Context) {
        mutable.value = preferences(context).getBoolean(KEY_ALLOWED, true)
    }

    fun set(context: Context, allowed: Boolean) {
        mutable.value = allowed
        preferences(context).edit().putBoolean(KEY_ALLOWED, allowed).apply()
    }

    private fun preferences(context: Context) = context.getSharedPreferences(PREFERENCES, Context.MODE_PRIVATE)
}
