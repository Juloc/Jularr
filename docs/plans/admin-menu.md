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
2. Stage 2 (`docs/BASE-MIGRATION.md`): the admin pages move to base's `[Page]` classes and keep exactly this structure.
