package de.juloc.jularr.phone.nav

internal enum class Tab { HOME, SEARCH, LIBRARY, WATCHLIST }

/** The pages under Settings. */
internal enum class SettingsSection { APPEARANCE, PLAYBACK, LANGUAGES, DEVICES, STATISTICS, UPDATES, LICENCES }

/** A page above a tab. [encode] is what survives the end of the process. */
internal sealed interface Route {
    fun encode(): String

    data object Settings : Route {
        override fun encode() = "settings"
    }

    data class Section(val section: SettingsSection) : Route {
        override fun encode() = "section:${section.name}"
    }

    data class Details(val workId: Long) : Route {
        override fun encode() = "details:$workId"
    }

    /** [roleId] is the role the person was chosen in, shown under the name; 0 when not known. */
    data class Person(val personId: Long, val roleId: Int = 0) : Route {
        override fun encode() = "person:$personId:$roleId"
    }

    companion object {
        fun decode(text: String): Route? {
            val parts = text.split(':')
            val id = parts.getOrNull(1)?.toLongOrNull()?.takeIf { it > 0 }
            return when (parts[0]) {
                "settings" -> Settings.takeIf { parts.size == 1 }
                "section" -> SettingsSection.entries.firstOrNull { parts.size == 2 && it.name == parts[1] }?.let(::Section)
                "details" -> id?.takeIf { parts.size == 2 }?.let(::Details)
                "person" -> id?.takeIf { parts.size == 3 }?.let { Person(it, parts[2].toIntOrNull() ?: 0) }
                else -> null
            }
        }
    }
}

/** The shown tab and each tab's own back stack. */
internal data class NavState(val tab: Tab = Tab.HOME, val stacks: Map<Tab, List<Route>> = emptyMap()) {
    /** The page on top of the tab; null for the tab's own page. */
    val top: Route? get() = stacks[tab]?.lastOrNull()

    /** Names the shown page, for what it remembers. */
    val pageKey: String get() = "${tab.name}:${stacks[tab]?.size ?: 0}:${top?.encode().orEmpty()}"

    /** Another tab keeps its stack; choosing the shown one again goes to its own page. */
    fun select(next: Tab): NavState = if (next == tab) copy(stacks = stacks - tab) else copy(tab = next)

    fun push(route: Route): NavState = copy(stacks = stacks + (tab to stacks[tab].orEmpty() + route))

    /** One step back: the page below, else the first tab; null when back leaves the app. */
    fun back(): NavState? = when {
        top != null -> copy(stacks = stacks + (tab to stacks.getValue(tab).dropLast(1)))
        tab != Tab.HOME -> copy(tab = Tab.HOME)
        else -> null
    }

    fun save(): List<String> =
        listOf(tab.name) + stacks.flatMap { (tab, routes) -> routes.map { "${tab.name}:${it.encode()}" } }

    companion object {
        fun restore(saved: List<String>): NavState {
            val tab = Tab.entries.firstOrNull { it.name == saved.firstOrNull() } ?: Tab.HOME
            val stacks = saved.drop(1).mapNotNull { entry ->
                val owner = Tab.entries.firstOrNull { it.name == entry.substringBefore(':') } ?: return@mapNotNull null
                Route.decode(entry.substringAfter(':'))?.let { owner to it }
            }.groupBy({ it.first }, { it.second })
            return NavState(tab, stacks)
        }
    }
}
