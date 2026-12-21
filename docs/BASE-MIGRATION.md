# Moving Jularr onto base

The owner's choice of 2026-12-11: Jularr moves onto the family framework `base` instead of adding its own JulOS sign-in.
This page is the plan. Each stage is its own branch line on `dev` and needs the owner's go before it starts.

**Every small step is planned and accepted together with the owner** (his rule of 2026-12-12): before it is built, the chief shows him
the step's technique, structure and look in detail (what changes in code and data, which files and parts, a mockup or screenshots of the
pages), and the step is built only after his yes. After it is built, he accepts it on the running app. Nothing is pushed on him or argued
past him: an open question is asked, with the options laid out, and his answer stands.

## Where it stands

| | Jularr today | base (2.0.0) |
|---|---|---|
| Pages | Razor Pages: 98 page models, 105 `.cshtml`, own C# HTML components (`Framework/`, 252 files) | Own `Html` writer and `[Page]` classes; no MVC, no Razor (`Base.Ui/PageHost.cs`) |
| Client code | Vite build: player (hls.js), reader (pdf.js), subtitles (jassub), emulator, 320 TS/SCSS files | Plain CSS, no build (CODE-06); the Kit (`tokens.css`, `kit.css`, `icons.svg`) |
| Sign-in | Cookie + PBKDF2 (ASP.NET Identity hasher), Plex sign-in (TOTP and passkey tables exist, but nothing writes them), owner-approved sign-up | Argon2id, TOTP, passkeys, sessions, **sign-in through JulOS** (OIDC), sign out everywhere |
| Native apps | TV and phone apps paired with a 6-digit code, bearer device tokens (`/api/v1/...`) | No general token API; an app may declare its own `ApiDoor` with its own key check |
| Desk window | Not allowed to be framed | `BaseAppOptions.Embeddable`: framed by the JulOS desk only |
| Data | Raw Npgsql, 147 tables, own migration runner: **backup first**, all pending migrations in one transaction | Raw Npgsql, `Migrator`: one transaction per file, no backup before it |
| Size | Backend 137k lines, Integrations 22k, Frontend 42k, tests 80k | |

The backend and the integrations do not depend on the pages, so they stay. What moves is the web front: sign-in, shell, pages.

## The way: a new front door, then page by page

Rewriting all pages at once would leave the owner without a working media app for months. Instead a new base host
`src/Jularr.Web` becomes the front door, and the old Razor host stays behind it until its last page has moved.

**Stage 0: base inside Jularr (about 2 days, nothing deployed).**
Copy base into `base/` with `base/scripts/sync-base.sh <repo> --head`; add `src/Jularr.Web` with `AddBase`/`UseBase`/`MapBase`/`StartBaseAsync`,
base's tables in their own schema of the same database, CI builds it. Done when it builds, its tests are green and it starts locally beside the old host.

**Stage 0 as built (branch line `base/0.2-copy`, `base/0.3-web-host`, `base/0.4-ci`; nothing merged into `dev` before the owner accepts each step).**
- 0.2: `base/` is a copy of base, renewed with `sync-base.sh --pre` to the pre-release **v2.0.1-dev.18** (it brings `Schema`, `build/App.props` and `build/Packages.props`, which 0.3 uses; the first copy was v2.0.0).
  `base/MANIFEST` lists every file; never edit inside `base/`, change it in the base repository and run `sync-base.sh` again (it is not in this repository: `~/projects/base/scripts/sync-base.sh <this folder> --pre`).
- 0.3: `src/Jularr.Web` is an empty base host (no pages, no migrations of its own, no Jularr data touched) and `tests/Jularr.Web.Tests` (xunit.v3, as base's template) tests it; both are in `Jularr.sln`.
  Base's tables live in the schema `base` of Jularr's own database: the host sets `BaseAppOptions.Schema = "base"` and base creates it (no own schema code). Build settings and package versions come from base:
  the root `Directory.Build.props` imports `base/build/App.props` only for `base/`, `src/Jularr.Web/` and `tests/Jularr.Web.Tests/` (the `UsesBase` pattern of base's GUIDE, "An existing repository"), the root `Directory.Packages.props`
  imports `base/build/Packages.props`. The old projects keep their settings and their own `Version=` references (no central package management for them); their properties were compared before and after (TargetFramework, Nullable, TreatWarningsAsErrors, ManagePackageVersionsCentrally and six more) and are equal.
- 0.4: the PR workflow `backend-pr.yml` has a job `web-host` (builds `tests/Jularr.Web.Tests` with the host, runs the tests against its own PostgreSQL service) when `base/`, the host, its tests, the props files, the solution or the workflow change; the required check `Backend / test` waits for it.
- Start locally (a throwaway database only, never the live or dev one; `docs/DEVELOPMENT.md` has the isolated test server):
  `JULARR_DB='Host=127.0.0.1;Port=15433;Database=jularr_web_local;Username=...;Password=...' BASE_SECRET_KEY=<any 32 bytes, base64> BASE_SETUP_CODE=<a throwaway code> BASE_DATA=<a folder> dotnet run --project src/Jularr.Web`
  after `create database jularr_web_local` on the test server. It listens on `http://127.0.0.1:5180` (`ASPNETCORE_URLS` changes it); the first open of `/sign-in` goes to `/setup`, which asks for the setup code. `BASE_DB` (a full string; wins over `JULARR_DB`) is the other way to name the database.
  Tests: `JULARR_TEST_DB=<the isolated test server> dotnet run --project tests/Jularr.Web.Tests` (xunit.v3 test projects are programs; `dotnet test` of this repository's SDK setting runs the old projects' runner, so do not use it here). Every test makes and drops its own database.
- 1.1 (the host's definition, in `JularrWebHost.Options`): roles `admin` (the old owner), `member` (the old user) and `media_manager`; `Registration` on with role `member`; `Embeddable = true`. The registration mode is base's instance setting `people.registration`
  and stays "invite" until it is set: the owner sets "approval" (his decision of 2026-12-14) on base's people settings once the host is deployed, or stage 1.4 stores it. The host has no place of its own, so base's account and settings pages are all it shows.

- Stage 2 foundation as built: `Jularr.Web` references `Jularr.Backend` and registers its services with `AddJularrBackendServices` (`ServiceApi.cs`: data, logic, options, integrations and the services only; the old host's `AddJularrServices` is that call plus the host concerns: sign-in schemes, cookies, authorization policies, data protection, antiforgery, error handling, rate limits and all hosted services). Same database (`BASE_DB` is also read as `JULARR_DB`). Both hosts call `AddJularrDataProtection` (same key ring folder and application name "Jularr"), so protected secrets are read in both; base owns sign-in, cookies and errors in the web host; jobs, Jularr's migrations (`DatabaseBaseline`) and `AddJularrWorkers` run in the old host only.
- Stage 2, first page as built: `/downloads` in `Jularr.Web` (`Pages/DownloadsPage.cs`, base `[Page]` and Kit parts only, no own CSS), for the base role admin: the open and finished downloads per client with the network path (VPN with tunnel state and exit country, direct, own network; for qBittorrent "own VPN (verified)" or a warning when its public address equals the server's, compared through `transfer/info`). It calls `ReadDownloadClientsV1` and `ReadActivityV1` as the account the base admin maps to (`BaseSessionBridge`, the same mapping as step 1.3a: a person with no mapped account gets "no Jularr account"); actions (step 2.2): per download pause or resume (where its client pauses), put first, and remove after a question (`/downloads/remove/{id}`, with the choice to also block the release), for the queue pause all and resume all of the chosen client; all through the same backend services inside `BaseSessionBridge`, each action a base post with its token, back to the same filter. Priorities, moving anywhere, retry and history clean-up stay on `/Admin/Downloads`.
- Stage 2, VPN per source: `/vpn` in `Jularr.Web` (`Pages/VpnPage.cs`, Kit parts only), for the base role admin: the VPN profiles with their tunnel state (phase, exit country, leases) and Check and Stop (`CheckVpnProfileV1`, `StopVpnProfileV1`; adding or editing a profile stays on `/Admin/Network`), then the sources in five groups (Usenet servers, indexers, direct sources, metadata providers, the source browser) with one switch each, a form post per switch to `/vpn/switch/{key}` and back (`SetConnectionVpnV1`, `SetProviderVpnV1`, `SetBrowserVpnV1`, permission `instance.settings.update`). A source on the VPN is reached only through a verified tunnel and waits without one, never direct; every group says so. LAN-only sources (SABnzbd, qBittorrent, media servers, translation machines), the torrent engine (always VPN) and the subtitle services (not routed yet) have no switch (`NetworkSources`, the one list). Each switch clears every route cache in the same request (`VpnRouteCaches`: `ProviderRoutes`, the browser's open connections), and so do stopping and deleting a profile. The Downloads page shows each download's path in its sub line and "gemischt" for a client of mixed sources.
- Stage 2, Activity as built: `/activity` in `Jularr.Web` (`Pages/ActivityPage.cs`, base `[Page]` and Kit parts only, no own CSS), for the base role admin, one plain page (no live update) in three groups from `ReadActivityV1` (tasks only, grouped as the old Tasks page: failed or waiting-for-a-person tasks first), `ReadDownloadClientsV1` and `ReadBookTranslationProgressV1`: "Needs help" (failed tasks with Retry and Dismiss; hidden when empty), "Running" (tasks with state or a Meter, the book being translated read-only, ONE row per download client with running downloads, count and speed, linking to `/downloads`), "Waiting" (queued tasks, link to Schedule `/Admin/Jobs`); an empty page says "Nothing runs". Retry and Dismiss are base posts `/activity/retry/{id}` and `/activity/dismiss/{id}` (token, `RetryActivityV1`, `DismissActivityV1` inside `BaseSessionBridge`), back to `/activity`. The old Tasks page and menu stay until the cut-over.
- Stage 2, work page, slice 1 as built: `/works/{id}` in `Jularr.Web` (`Pages/WorkPage.cs`, base `[Page]` and Kit parts only), for the base role admin: the head (cover from this host's own address only, title, year, kind, seasons, episodes, on disk, missing; "View" opens `/Details/{id}`), the tab row (Content here; Files, History, Markers and Metadata link to `/Admin/Works/{id}?Tab=...` of the old host, which has no Markers tab yet) and the Content tab read-only: one fold card per season (series) or one for the volumes or tracks, each with a table of units (number, title, aired, monitored, audio and subtitle languages, size, status, quality). Reads `ReadWorkManagementV1` as the mapped account. No actions yet (monitor, search, edit, delete stay on the old page).
- Stage 2, My requests as built: `/requests` in `Jularr.Web` (`Pages/RequestsPage.cs`, base `[Page]` and Kit parts only, no own CSS), for every signed-in role (page permission `Permissions.Session`, the one for any session; the backend checks `profile.requests.read` itself for the mapped account, and a person with no mapped Jularr account gets "no Jularr account"): tabs Open (waiting for approval plus being fetched, two reads of `ReadRequestsV1`), Available, All (`?list=`), one row per request with the cover (this host's own address only, else the first letter), title, "kind · requested N days ago" and a state tag, paged by 25 (`?page=`); the title leads to `/works/{id}` only for the base admin (that page's permission), and there is no meter since a request carries no progress figure. The empty state leads to `/discover`. First menu place of the new host (`BaseAppOptions.Places`, icon Inbox, no group yet). Read-only: no create or cancel.
- Stage 2, calendar as built: `/calendar` in `Jularr.Web` (`Pages/CalendarPage.cs`, base `[Page]` and Kit parts only, no own CSS), for every signed-in role (page permission `session`, which no role needs to name; the menu place has the same; the backend checks `profile.media.read` for the mapped account, and a person with no mapped account gets "no Jularr account"): the coming releases of one week from `ReadCalendarV1`, tabs "Meine Titel" (watchlist or requested by the person) and "Alles" (`?list=`), this week or next (`?week=1`), a `WeekStrip` from Monday with a dot per day with releases, `?day=` to choose a day (keeps the list), and a `DayList` of that day with cover (this host's own address only), title, "Typ · S1 · F2" and a tag (in the library, requested, on the watchlist). The data has days, no times of day; "today" is the person's time zone. Read-only. A person whose session has no active profile sees an empty week (the service needs a profile).
- Stage 2, Request rules as built: `/admin/requests/rules` in `Jularr.Web` (`Pages/RequestRulesPage.cs`, base `[Page]` and Kit parts only, no own CSS), for the base role admin: the list (limit per period or unlimited, approval, media, default mark, "used by n people" from `AccountCount` of `ReadRequestRulesV1`) and ONE form per rule at `/admin/requests/rules/new` and `/admin/requests/rules/{id}` (`Create`/`UpdateRequestRuleV1`; the form says "Rule" and "Quality profiles", an empty limit is unlimited, media and profiles are check box lists because base has no multi-select, a failed save shows the typed values again with the error); delete asks first at `/admin/requests/rules/{id}/delete` and says those people fall back to the default rule; the default rule has no delete and says so. The per-person override and the link on "used by" are not built (they go to the person's page). Same permission as the other admin pages (`downloads.read`). The old Rules page stays until the cut-over.
- Stage 2, request review as built: `/admin/requests` in `Jularr.Web` (`Pages/RequestReviewPage.cs`, base `[Page]` and Kit parts only, no own CSS), for the base role admin: the queue from `ReadRequestsV1` and `ReadRequestsSummaryV1` as the mapped account, 25 per page, with the state filters Open (default), Approved, Running, Done, Rejected as FilterChips with counts in a row of their own, an empty state per filter; per row the title (link to `/works/{id}`), kind, language, requester name (plain text: the backend row has no person id, no cover and no season or volumes yet), age, and for open ones Approve (`/requests/approve/{id}`, a post with token and the row's version) and Reject (`/requests/reject/{id}` asks first; `UpdateRequestV1` takes no reason). No bulk actions yet (they need the floating dock). The old Requests page and menu stay until the cut-over.
- Stage 2, work page, slice 2 as built: actions on `/works/{id}` (`Pages/WorkActionPages.cs`, post doors with the token inside `BaseSessionBridge`, back to the page with the same season fold open via `?open=`): monitored (switch column per episode or volume, icon buttons in the title head and the season head; `StartWorkMonitoringV1`, `UpdateWantedV1`, `UpdateWantedUnitV1`), automatic search (magnifier for title as a queued run, season, episode; `SearchWantedAutomaticallyV1`; notice "Search started"), manual search (person icon linking to the old host's `/Admin/Wanted/{id}/Search`; the base results page comes later) and delete files of an episode, volume or season (`/works/{id}/delete/{unit}`: GET asks with file count and size, POST runs `DeleteWorkUnitFilesV1`). Not built: the floating dock, edit, metadata, rename.

**Stage 1: sign-in and desk through base (1 to 2 weeks).**
- `Jularr.Web` serves sign-in, the shell and the settings menu: password, TOTP, passkeys and "Sign in with JulOS"; `Embeddable` for the desk window.
- Accounts move once into base's users (a migration that keeps ids in a mapping table). The old PBKDF2 hashes are accepted once and replaced by Argon2id at the next sign-in.
  Step 1.2 is built (`AccountImport` in `Jularr.Web`, mapping table `AccountBaseUsers`, migration 0075) and stays off until `JULARR_IMPORT_PEOPLE=true`; before it is ever switched on in a deployed stack, the operator takes a backup of the database (base's own backup before migrations does not cover this one-time import).
  Step 1.3a is built: a browser signed in at `Jularr.Web` is signed in at the old host too. `BaseSessionHandler` (third choice of the `SessionScheme` policy, after a device token) resolves base's session cookie with `Base.Accounts.SessionReader` (it never rotates), maps the person through `AccountBaseUsers` (unmapped, blocked or ended: refused, no fallback) and finds or makes the account's `AccountSessions` row for that base session (migration 0076: `BaseSessionId`, `TokenHash` nullable, exactly one of them set; the account's main profile, no device). The old sign-in and its cookie stay until 1.8. The app id and schema are one file, `src/Shared/BaseHostIdentity.cs`, compiled into both hosts. `Jularr.Backend` references `Base.Accounts`, Npgsql 10.0.4 to match base. 1.3b (devices end with the person) is next.
  Step 1.3b is built: `Jularr.Web` registers one `IPersonChanged` (`PersonChangedHook` wiring, `PersonChangeLogic`, `PersonChangeData` with the SQL) that maps the person through `AccountBaseUsers` and, per change: blocked disables the account, bumps `CredentialRevision` and revokes its session rows; unblocked enables; role changed sets the mapped role (`AccountRoles`, both directions); password changed and signed out everywhere bump the revision and revoke the rows. A repeat changes nothing.
  `BaseSessionHandler` also revokes the account's browser rows whose base session is gone (`RevokeStaleBaseSessionsAsync`, one statement, no job). Next is 1.4, the sign-in page.
- The old host accepts base's session (a small authentication handler that looks the session up in base's table), so a person signs in once.
- Paths not moved yet go to the old host (path routing in the stack's proxy or inside the container); `/api/v1` with the TV and phone apps' device tokens stays in the old host.
- Deployed as a second process in the stack `jularr`, with a way back to the image before.
Done when the owner signs in through JulOS, Jularr opens in a desk window, and the TV app still works.

**Stage 2: pages move area by area (months, one branch per area).**
Order: account and settings pages, then admin (Dashboard, Downloads, Queue, System, ...), then browsing (Discover, Library, Details, Search),
player, reader and games last. Each area is rewritten on base's `[Page]` classes and the Kit, looked at at 375 and 1440, light and dark,
and removed from the old host in the same branch.

**Stage 3: the old host goes.** When no page is left, `Jularr.Frontend` is removed; `/api/v1` moves to an `ApiDoor` in `Jularr.Web`.

## How every step is checked (the owner's rule of 2026-12-11)

Step by step: a step is done only when all of this was run and looked at, and the next step starts only then.

1. **Plan first.** The chief (Opus) writes the step: files, what moves, what stays, what done looks like. A build agent (Sonnet) builds only that.
2. **Backend, technically.** The affected backend tests and the migration tests are green; for a data step also a copy of a real-sized database
   is migrated and counted (rows before and after); `/Admin/Performance` shows no page slower than before.
3. **Frontend, technically.** The walkthrough (light and dark, 375, 820 and 1440 px) has no console errors, failed requests or sideways scroll
   on any page; the moved pages load no asset of the old host.
4. **Function.** Each moved page is used by hand like a person would: sign in (password and JulOS), open in a desk window, the page's own
   actions (request, download, play, read), sign out everywhere; the TV and phone apps still pair and play.
5. **Review.** The chief (Opus) reads the diff and looks at the screenshots before the merge into `dev`; findings are fixed in the same branch.
6. **Way back.** Every deploy names the image before it; a data step has its backup and a tested restore.
7. **Issues.** The step's open issues (docs/ISSUES-BY-AREA.md) are fixed in the same branch or named in its plan with a reason; fixed ones are closed with a link to the commit.

## Parts base lacks (asked of the base chief; Jularr builds none of them itself, the owner's no-stopgap rule of 2026-12-13)

1. Backup before migrations (Jularr has it; base's `Migrator` has none).
2. Importing old password hashes (PBKDF2) once.
3. Device pairing and bearer tokens for native apps.
4. Its tables in their own schema of a database that already holds Jularr's tables (needed for stage 0).
5. Base's build settings for its projects inside an existing repository, without changing the old projects (needed for stage 0).
6. Built client code (Vite) for player, reader and emulator: base's rule CODE-06 allows no build. Decided (the owner, 2026-12-14): these three keep their Vite build as an exception to CODE-06; everything else follows CODE-06.

## Open questions for the owner

- Go for stage 0 and 1?
- ~~Player, reader and emulator keep their Vite build (exception to CODE-06)?~~ Yes (the owner, 2026-12-14).
