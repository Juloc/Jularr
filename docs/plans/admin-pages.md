# Admin pages: what each does, what confuses, which base parts it gets

The build list for stage 2 of the base move (`docs/BASE-MIGRATION.md`): every admin page in the order of the admin menu
(`docs/plans/admin-menu.md`), what it does today, what is confusing, which base parts it will be built from, and the owner's decision.
Surveyed from the code on `origin/dev` on 2026-12-20; the live walk with the owner follows per area and fills the decisions.
`/downloads` and `/vpn` are already on base (`src/Jularr.Web/Pages/`).

"Decision: open" means the owner has not decided yet. Base parts are the class names in `base/src/Base.Ui`.

## Across all pages

- **Save models are mixed.** Some pages have one save for the page, others one save per card or row (Media types, Naming, Languages, Speed,
  Download storage), and switches that post at once beside fields that wait for the save (Providers, Modules).
- **Actions stay in the floating dock** (the rule in `docs/DEVELOPMENT.md`, confirmed by the owner on 2026-12-20): on a wide screen page and bulk
  actions are in the floating bar at the bottom; on a phone they follow base (the bar on top), to be settled with the base chief for every app.
- **The same thing in several places.** History (Activity and the work page), search results (Search and the manual search of a wanted title),
  speed limit (Downloads and Speed), find a title at a provider (Works add, work metadata, Unidentified, Import),
  failed jobs (Tasks, Schedule, Logs), accounts (Accounts and Request users).
- **One model behind several menu pages.** Indexers, Subtitles, Servers and Clients are one 1664-line page model that picks its role by the path;
  the five quality-profile chips are one page with `?tab=`.
- **Setup wizard inside the pages.** Indexers, Download storage, Profiles, Providers, Storage, Takeover and Backup carry a wizard mode in the same class.
- **Settings are never lost (owner 2026-12-20, from setting up providers):** a settings page has one save for everything on it; leaving it, switching a tab
  or running "Test" with unsaved changes warns first and never drops what was typed (a key stays in its field until saved or thrown away on purpose).
- **Sonarr words.** blocklist, cutoff unmet, waiting for mapping, grab, ladder, tokens.

## Betrieb

Downloads as a page like SABnzbd (tiles, small queue and history tables, a full list below) is decided in the Downloads chat, not here.

**Owner 2026-12-20 (told in the Downloads chat):** Activity becomes what is running now: services and tasks (search, import, rename, maintenance ...);
downloads show there as one running action per client or source (for example "Jularr Usenet: 3 downloads, 9 MB/s", linking to Downloads), never per work.
The per-work queue (with "Import folder"), the download history and Blocked move to the Downloads area on base (`/downloads/queue`, `/downloads/history`);
the per-work event history sits on the work page. **Activity, owner 2026-12-20 (seen as a sketch):** one page in three groups: "Needs help" on top (failed tasks with Retry and Dismiss), "Running"
(tasks such as scan, search, import, rename, backup with live progress, and one line per download client or source with count, speed and time left,
linking to Downloads), "Waiting" (next runs, with a link to Schedule). Tasks under Maintenance goes into it; the count of tasks needing help moves to Activity.

| Page | Today | Confusing | Base parts | Decision |
|---|---|---|---|---|
| Dashboard `/Admin/Dashboard` | Four figure tiles, 24 h chart, last downloads live, service health with "Check now", storage split | Health, downloads and storage page in one; tiles differ by right | HeroCard, NumberTrio, Chart, RowList, StateChip, Meter | **New design (owner 2026-12-20):** one look at what happens now and what needs action now or soon. Shows only what the installation uses (all modules, only a player for viewers, only a downloader ...): live streams, server load, downloads and speed, storage, services and connections; on top what must be handled now or soon. Layout still to be drawn with the owner. |
| Queue `/Admin/Queue` | Open downloads live (11 columns), pause, retry, remove, details drawer, bulk, manual import of a folder | Actions in four places (row, drawer, bulk bar, dock); "Files" view hidden; remove dialog with two radio groups; "Manual import" vs "Import" | Table, TableSelection, FilterChips, Meter, StateChip, SidePanel, FormDialog, ConfirmDialog, ActionBar, Pager | **Owner 2026-12-20:** actions on the row (pause, retry, remove); page and bulk actions in the floating dock at the bottom (wide), as everywhere; the side panel only shows details, no actions of its own. "Manual import" is renamed "Import folder" and stays here. |
| History `/Admin/Queue/History` | Events (grabbed, imported, failed ...) with groups and details | Navigation chips and group chips in one row; also a tab on the work page | Timeline or RowList, FilterChips, SidePanel, Facts, Pager | **Owner 2026-12-20:** one history part; the work page shows the same, filtered to the work. |
| Blocked `/Admin/Queue/Blocked` | Blocked releases, Unblock per row | No bulk, no manual add | RowList, PostButton, Pager, EmptyState | open |

## Inhalt

**Owner 2026-12-20:** finding a title at a provider is one shared dialog (add, work page rematch, Unidentified, Import list); only what happens after the choice differs.

| Page | Today | Confusing | Base parts | Decision |
|---|---|---|---|---|
| Works `/Admin/Works` | All titles as posters, overview or table; search, sort, filter drawer, monitor switch, bulk change and delete, add | Filters hidden in a drawer; "Search filtered" vs "Search all"; bulk actions in the dock; column picker per browser | Toolbar, SearchField, FilterChips, Table, TableSelection, Card, FormDialog, SidePanel, FormSwitch, SplitButton, JobPanel | **Owner 2026-12-20:** the same filter dialog as the user pages; the admin sees every filter in "All", each marked with the media types it works for ("only films, series"), plus a group "Management" (monitored, library, quality profile, missing files, upgrade possible, unidentified). No paging: all titles load and scroll endlessly, pictures load when they come into view (an exception to the 25 rows of admin lists). Bulk actions in the floating dock. A button "View" on every row and on the work page opens the user's details page (playing happens there); the user's details page has "Manage" for admins. |
| Import `/Admin/Import` | Many titles from a JSON list: upload, preview with matches, import, job report | JSON by hand; three ways of running; name clash with Queue's manual import | FileDrop, Form, Table, FormSwitch, StateChip, JobPanel, Steps | **Owner 2026-12-20:** renamed "Import list" (the Queue's is "Import folder"). Besides JSON it takes a plain text list (one title per line, year optional), CSV and the exports of known services (for example Trakt, Letterboxd, IMDb, AniList, MyAnimeList); then the preview with matches and the import as today. |
| Unidentified `/Admin/Library/Unmatched` | Library files without a title; assign or find at a provider | Called Unidentified and Unmatched; assign form inline in every row | RowList, FormDialog, SearchField, Pager | **Owner 2026-12-20:** called "Unidentified" everywhere, stays under Works; a slim list (file, library, size, suggestion) and "Assign" on the row opens the shared title search. |
| AniList matches `/Admin/Works/Matches` | Titles with an unsure AniList entry: pick one, enter a number, or none | Bare forms, no cover, no link to the title | Card, RowList, PostButton, NumberBox, FormDialog | **Owner 2026-12-20:** stays its own page beside Unidentified; each title gets its cover and a link to the work, the candidates become cards (picture, name, year, format) with "Use this entry". |
| Work page `/Admin/Works/{id}` | One title: hero, monitor, search, edit, delete; tabs seasons or volumes, history, manage files, markers, metadata | 2660 lines, five layouts by media type; the same search in four places; "Files" vs "Manage files"; Markers leaves the page | HeroCard, NumberStrip, Tabs, FoldCard, Table, StateChip, Meter, FormDialog, ConfirmDialog, Facts, FileDrop | **Owner 2026-12-20 (seen live):** one frame for all media types with the tabs Content (seasons, volumes, tracks by type), Files (today's files and "Manage files" together), History (the shared part), Markers, Metadata. Markers stays its own tab inside the page (no separate page): the same list as Content, with marker options per file where that makes sense. "View" in the head opens the user's details page. Search stays as today: in the head, per season and per episode, automatic (magnifier) and manual (person) as two icons. |
| Libraries `/Admin/Library` | Library roots with counts, scan, add library | Mounts live in Storage; scan has no link to its task | NumberTrio, Table, PostButton, FormDialog | **Owner 2026-12-20 (seen live):** after "Scan" the row shows the progress live ("Scanning ... 40 %") and then the result (new, missing, unidentified); the scan also shows in Activity. |
| All files `/Admin/Library/Files` | Every stored file, paged | Library filter only through a link; three things in one cell | Table, TableMenu, Pager, SearchField | **Owner 2026-12-20:** a search (path, title) and filters (library, present or missing, without a work, size) in the shared filter dialog; scrolls endlessly like Works. |
| Rename `/Admin/Library/Rename` | Rename plan for all libraries, plan again, apply | Naming rules on another page; apply at the bottom, no question | Table, PostButton, ConfirmDialog, Notice, Pager | **Owner 2026-12-20 (seen live):** the changed part of each name is highlighted; every row has a tick (all on); "Apply (n files)" in the floating dock with a short question; a link "Naming rules" on top; scrolls endlessly. |
| Files & versions `/Admin/Library/Versions` | Settings for replaced files and the recycle bin | Name says versions, page shows none | Form, FormSwitch, FormSelect, NumberBox | **Owner 2026-12-20:** moves to System → Settings as "Replaced files", next to Naming; Library keeps Libraries, All files, Rename. |

## Arr+

| Page | Today | Confusing | Base parts | Decision |
|---|---|---|---|---|
| Downloads `/Admin/Downloads` | Every download per client, figures, queue with drag order, history, speed limit, client facts | Four jobs on one page; dialogs are page reloads; `/downloads` on base covers about a third | Tabs, NumberTrio, Spark, Meter, Table, TableSelection, ActionBar, FormDialog | open |
| Servers `/Admin/Downloads/Servers` | Own Usenet servers: state, live figures, add, edit, test, delete | Shares the Indexers page model | RowList, StateChip, FormDialog, ConfirmDialog, Facts | open |
| Speed `/Admin/Downloads/Speed` | Speed limit per client | Title says "and schedule", there is none; limit also on Downloads | Card, FormControl, StateChip | open |
| External clients `/Admin/Downloads/Clients` | SABnzbd, qBittorrent, own torrent engine; settings; SABnzbd console | Console repeats the Downloads page | RowList, Facts, FormDialog, Tabs | open |
| Download storage `/Admin/DownloadStorage` | Incomplete and complete folders, reserve, limits per area | Three forms, three confirm buttons, long technical hints | Card, Form, Facts, Meter, Notice | open |
| VPN `/Admin/Network` | WireGuard profiles: state, check, stop, delete, add | `/vpn` on base has everything but adding and deleting a profile | Card, Facts, FormDialog, FileDrop, ConfirmDialog | open |
| Wanted `/Admin/Wanted` (+ title, manual search) | Wanted titles, state, manual and automatic search; title page with units and releases; manual search across all sources | "Cutoff unmet"; four unlabelled row icons; manual search as dialog and page; same results as Search | Table, FilterChips, StateChip, FoldCard, JobPanel, FormDialog | **Owner 2026-12-20 (seen live):** two views, "Missing" and "Upgrade possible" (instead of "cutoff unmet"); "All" goes (that is the Works list); no folder import here (only in Downloads). A title opens the work page, no wanted page of its own; its release list (found, grabbed, blocked) becomes part of the work page's History tab. |
| Search `/Admin/Search` | Search all indexers, grab | Same table as manual search, other labels; three grab buttons | Toolbar, SearchField, Table, FilterChips, Menu | **Owner 2026-12-20:** one results part for this page and a title's manual search (same filters and columns); one button "Grab" (with a title it imports, without it only downloads, and the button says which); grabbing several from the floating dock. |
| Indexers `/Admin/Acquisition` | Indexers with state, daily limit, priority; edit, test | Two add buttons alike; actions are page reloads | Table, NumberTrio, Meter, FormDialog, StateChip | **Owner 2026-12-20 (seen live):** Indexers, Subtitles and the Sources catalogue become one first page "Set up": every source that is set up, grouped (indexers, subtitles, direct sources) with its state; one "Add" opens the catalogue as a picker (Nyaa and Prowlarr import included). Takeover and Browser stay their own pages in the entry. |
| Subtitles `/Admin/Acquisition/Subtitles` | Subtitle providers | No add button of its own | RowList, StateChip, FormDialog | merged into "Set up" (see Indexers) |
| Sources `/Admin/Acquisition/Sources` | Catalogue of known sources, add | Entry and page both "Sources"; shows the catalogue, not what is set up | RowList, Badge, LinkButton | merged into "Set up" (see Indexers) |
| Takeover `/Admin/Acquisition/Takeover` | Read another *arr app and take it over | One button, two verbs; the form grows after the first run | Steps, Form, Table, Notice | **Owner 2026-12-20 (seen live):** three steps: 1 connect (app, address, key), 2 preview of what is taken over with ticks and the folder mapping, 3 "Take over"; no mode field. Stays under Sources. |
| Browser `/Admin/Browser` | Remote Chrome state, events, actions, per-source test | Four unrelated blocks; repeats Wanted | Facts, StateChip, LogView, Table | **Owner 2026-12-20 (seen live):** a state card on top (installed, running, version, space; Start, Stop, Repair, Update), below the sources that use the browser with a switch and a test, the event log folded at the bottom. The requests table and the free action form go. |
| Quality profiles `/Admin/Acquisition/Profiles` | Profiles, formats, release groups, release profiles, quality sizes; profile editor | Tags hidden in "releases"; about 16 address parameters | Tabs, Table, FormDialog, FoldCard, FormSlider | **Owner 2026-12-20 (seen live):** two more tabs, "Languages" (which languages are searched for monitored titles) and "Tags"; the profile list has one column "Applies to" with a star at the default. |

## Anbindungen

| Page | Today | Confusing | Base parts | Decision |
|---|---|---|---|---|
| Providers `/Admin/Providers` | Metadata providers: switch, key, test | Page save and instant switches mixed | Card, FormSwitch, FormControl, StateChip | **Owner 2026-12-20 (seen live):** one save for all cards (switches and keys together); "Test" checks at once with what is typed and keeps it; each card shows the provider's logo instead of the globe. |
| Media servers `/Admin/Providers?view=servers` | Plex, Jellyfin, Emby: connect, sync, user mapping | Plex card is one big form; hidden by modules | Card, Form, Steps, Table | open |
| Catalog `/Admin/Catalog` | Discover catalogues: mode, counts, rate, time windows | Mode not editable here | Card, Facts, Form, NumberBox | **Owner 2026-12-20 (seen live):** each catalogue card gets the choice live / lists only / whole; the Caching module on Modules loses its hidden sub-options. |
| Storage `/Admin/Storage` | Storage connections, free space, add, long detail page | List and detail in one class | Card, NumberTrio, Meter, Form, Facts | **Owner 2026-12-20 (seen live):** each card names what lives on it (libraries, download folders, recycle bin, backups) with links there; deleting warns while something still uses it. Libraries are still created under Library. |
| AI `/Admin/Ai` | Codex sign-in, usage, limits | Menu says AI, page is only Codex for translation | Card, Steps, Meter, Chart | **Owner 2026-12-20 (seen live):** Jularr uses JulOS's AI gateway (one place for all apps); the page shows what Jularr uses AI for (translation ...), the use and the limits; the Codex sign-in here goes. To settle with the JulOS chief before it is built. |

## Benutzer

base already has `/people` (list, role, block, delete, invite, history) and the own account's pages.

| Page | Today | Confusing | Base parts | Decision |
|---|---|---|---|---|
| Accounts `/Admin/Accounts` | Accounts: name, role, enabled, transcoding priority, blocked media types, sessions | Second place for the same person (Request users); overlaps `/people` | `/people` plus a Jularr card on the person page; Facts, FormSwitch, RowList | **Owner 2026-12-20 (seen live):** people come from base (`/people`); base's person page gets a Jularr card: request rule (with an override), blocked media types, transcoding priority, may confirm source checks. Accounts and Request users go as pages of their own; Requests and Rules stay. |
| Requests `/Admin/Requests` | Request queue by state, approve, reject | Navigation and state chips in one row; requester not linked | Toolbar, FilterChips, RowList, StateChip, ConfirmDialog, Pager | **Owner 2026-12-20 (seen as a sketch):** the entry's tabs on top, the state filters (open, approved, running, done, rejected, with counts, plus the filter button) in their own row below; each row shows cover, title (link to the work page), what is asked for, the person (link to base's person page) and Approve / Reject on the row; several at once from the floating dock; the side panel only shows details. |
| Request rules `/Admin/Rules` | Rules: limit, period, approval, media, profiles, default | "Profile" means two things; delete without a question | RowList, StateTag, Form, FormDialog, ConfirmDialog | **Owner 2026-12-20 (seen live):** each rule shows "used by n people" (link); the form says only "Rule" and "Quality profiles"; the limit says "empty = unlimited"; deleting asks first and says those people fall back to the default. |
| Request users `/Admin/Requests/Users` | Rule per account, override | Same accounts as Accounts; the same six fields as Rules | A "Requests" card on base's person page | **Owner 2026-12-20:** goes, into the Jularr card on base's person page (see Accounts). |

## System

| Page | Today | Confusing | Base parts | Decision |
|---|---|---|---|---|
| Instance `/Admin/Instance` | Name, language, schedules, caches, public address, proxies | Backup settings here, not on Backup; proxies and address also in base `/settings/installation` | SettingsLayout, Card, Form, FormSelect, FormSwitch | **Owner 2026-12-20 (seen live):** every setting goes where it belongs: backup interval and count to Backup, media server sync interval to Media servers, library scan interval to Libraries, wanted search interval to Wanted, public address and proxies to base's installation page. Instance keeps name, language, limits, caches and history. |
| Modules `/Admin/Instance/Modules` | One switch per module, dependencies | Same pattern as Media types on another page | Card, FormSwitch, Badge, Notice | **Owner 2026-12-20 (seen live):** Modules and Media types become one page "Features": the media types on top, the modules below, grouped by area (watch, read, listen, play, acquisition, devices); full names (no cut titles), a short explanation, "needs ..." as a link; one save. |
| Media types `/Admin/Instance/MediaTypes` | One switch per media type | One save per card | Card, FormSwitch, Badge | **Owner 2026-12-20:** merged into "Features" (see Modules). |
| Naming `/Admin/Instance/Naming` | Folder and file patterns per media type, live example | Many saves; Sonarr placeholders; Rename is in Library | Card, Form, FoldCard, BottomSheet | **Owner 2026-12-20 (seen live):** one save for the page; under each pattern field its placeholders as small chips (a tap inserts) and the example live; after saving a link "What gets renamed" to Rename. |
| Languages `/Admin/Instance/Languages` | Interface languages, add | One save per card; "language" means four things in this entry | RowList, FormSwitch, FormDialog | **Owner 2026-12-20 (seen live):** a slim list: name, code, switch, how much is translated (%), direction; one save. "Texts" on each row opens the text catalog of that language. Bug seen: the Japanese name shows as empty boxes (missing font). |
| Text catalog `/Admin/Localization` | Every text key per language, edit | Developer columns; no search, no "missing only" | Toolbar, SearchField, FilterChips, Table, FormDialog | **Owner 2026-12-20:** opened per language from Languages; a search and a filter "missing only"; no developer columns (key version). |
| Translation `/Admin/Instance/Translation` | Local book translation: progress, books, setup of the Ollama machines | Tabs inside a chip; technical words | Tabs, Card, RowList, JobPanel, Meter | **Owner 2026-12-20:** one page in two parts: on top what runs (book, progress) and the translated books; below, folded, "Setup" (machines, model, test); no tabs inside the chip, plain words. |
| Speech `/Admin/Instance/Speech` | Read-aloud voices: search, filter, sample, activate | Download has no progress | Toolbar, FilterChips, RowList, FormSwitch, JobPanel | **Owner 2026-12-20 (seen live):** one sentence of explanation instead of the paragraph; one state per voice (off / loading 40 % / active); switching on shows the download live in the row; "Play sample" as a button; details (licence, checksum) folded. |
| Server `/Admin/System` | Version, database, counts, tools | Overlaps Dashboard and Performance; no actions | Facts, Card, Table | open |
| Tasks `/Admin/Jobs/Tasks` | What runs now: needs help, running, waiting | Tasks, Schedule, Queue and Activity: four lists of work | RowList, StateChip, JobPanel | **Owner 2026-12-20:** goes into Activity (see Betrieb). |
| Schedule `/Admin/Jobs` | All background jobs, pause, run now, history | Pause three times per job; intervals set on Instance | Toolbar, FilterChips, RowList, Menu, BottomSheet | open |
| Transcoding `/Admin/Transcoding` | Encoders, benchmark, settings | Proposal must be copied by hand | Card, Table, Facts, Form, JobPanel | open |
| Performance `/Admin/Performance` | CPU, memory, response times, budgets | Developer words | NumberTrio, Chart, Table | open |
| Logs `/Admin/Logs` | Messages by level, source, search | Three sources mixed; no entry chips | Toolbar, FilterChips, LogView, Pager | open |
| Backup `/Admin/Backup` | Create, list, restore, delete, folder | Restore and delete without a question; interval on Instance | Card, RowList, ConfirmDialog, FormDialog, JobPanel | open |

## Missing in base (to ask the base chief, C-14)

Seen in the code survey; each is checked against base before it is built, and built in base, never in Jularr.

- Media-type bar: multi-select scope chips with icons, kept in the address (almost every page). Maybe `FilterChips` with icons.
- Poster grid with an overlay switch and state (Works).
- Column picker and sortable table heads (Works, work page, Search).
- Folder picker that browses a storage connection (Queue manual import, Library add, Download storage, Storage).
- Drag to reorder rows (download queue); an ordered list editor (allowed qualities).
- Range slider with min, preferred and max (quality sizes); byte-size input with a unit; time-of-day field (Catalog).
- Stacked bar of several values (storage split on the Dashboard); chart with two series (Performance).
- Child rows in a list (Schedule).
- A person page in base that takes app cards (Accounts, Request users); an admin view of another person's sessions.
- Admin page for the text catalog; admin backup page (base has the backup library, no page found).
