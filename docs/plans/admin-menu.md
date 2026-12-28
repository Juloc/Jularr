# Admin menu

The owner's decision of 2026-12-19 (`docs/DECISIONS.md`). The one definition is `src/Jularr.Frontend/Framework/AdminMenu.cs`: the sidebar,
the chip row of every page of an entry, the breadcrumb and the user menu all follow it. No address changed.

## Structure

| Group | Entry | Pages (chips) |
| --- | --- | --- |
| Operations | Dashboard | Dashboard |
| | Activity (open downloads) | Queue, History, Blocked |
| Content | Works | Works, Import, Unmatched, AniList matches |
| | Library | Libraries, All files, Rename, Files & versions |
| Arr+ | Downloads | Downloads, Servers, Speed and schedule, External clients, Download storage, VPN |
| | Wanted | Wanted |
| | Search | Search |
| | Sources | Indexers, Subtitles, Sources, Takeover, Browser |
| | Quality profiles | Profiles, Custom formats, Release groups, Release profiles, Quality |
| Connections | Integrations | Providers, Media servers, Discover catalog |
| | Storage | Connections |
| | AI | AI |
| Users | Users (open requests) | Accounts, Requests, Rules, Requesters |
| System | Settings | Instance, Modules, Media types, Naming |
| | Languages | Languages, UI translations, Local translation models, Speech models |
| | Maintenance (tasks needing help) | Server, Tasks, Schedule, Transcoding, Performance, Logs, Backups |

The user menu links to Dashboard, Works, Library, Downloads, Users and Maintenance.

## Steps

1. Done (2026-12-19): the structure in `AdminMenu.cs` on the old host, with its tests. A page that became a chip of an
   entry gets the entry's row through `Page.cs`; the Downloads page merges its client tabs into that row after a divider (as the schedule
   does with its filters), and the speech models page puts it in place of its link back to Modules.
2. Stage 2 (`docs/BASE-MIGRATION.md`): the admin pages move to base's `[Page]` classes and build the menu of the next section, not the one above.

## On base (the owner's decision of 2026-12-20)

Built once, when the admin pages move to base; the old menu stays as it is until then.

| Group | Entries |
| --- | --- |
| (no heading) | Dashboard, Activity |
| Media | Works, Libraries |
| Acquisition | Wanted, Search, Downloads, Sources, Quality profiles |
| System | People, Users, Integrations, Connections, AI, Storage, Settings, Installation, Languages, Maintenance |

As built (`src/Jularr.Web/JularrMenu.cs`, 2026-12-22): the administration is a menu of its own behind "Administration" at the foot; base swaps the side
menu and writes the way back, the entries stand under the headings of the table above (the owner, 2026-12-24: everything in sight, with headings; no switch and no folding). A person's menu is Discover, Library and Favourites
as foldable groups with the same media under each (`/discover/anime`, `/library/anime`, `/favorites/anime`; `alles` is every medium), then Calendar,
My requests and Statistics. Changing the group keeps the medium; a medium that is switched off (Features) is not shown.

- No "Administration" heading and no page search above the menu. The one search at the top finds titles, and in the admin area also
  admin pages and single settings (for example "proxy" leads to Instance).
- Users is no group of its own any more; nothing scrolls on a wide screen.
- The user menu has one admin link, "Administration" (to the Dashboard), with the count of tasks needing help.
- The pages under each entry follow `docs/plans/admin-pages.md`.
