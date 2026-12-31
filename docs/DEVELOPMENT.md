# Development

## Stack

- .NET 10 (C#): ASP.NET Core Razor pages rendered on the server, htmx 4 for in-place navigation, TypeScript and SCSS built by Vite.
- PostgreSQL 18 only.
- One process per database: `Jularr.Frontend` is the only web host; Backend, Workers and Integrations are libraries inside it.

## Folders

- `src/Jularr.Frontend`: host, pages, components, assets. `src/Jularr.Backend`: services, logic, SQL.
- `src/Jularr.Workers`: background timers and queues. `src/Jularr.Integrations`: external providers.
- `database`: frozen baseline and `migrations/`. `tests`: Backend tests and Playwright browser tests.
- `clients/android`: phone and TV apps. `clients/apple`: iPhone and iPad app (SwiftUI, no packages). `scripts`, `.github/workflows`: tooling and CI.
- The pages a person uses are the ones of `src/Jularr.Web`, served in the program with base's sign-in as the one sign-in. The addresses of the old user pages lead to them (one table: `OneProgram/OldPageAddresses.cs`). `JULARR_NEW_PAGES` decides about the administration alone: `admin` or `all` serve the new one beside the old one, `off` (the default) leaves the old one; the words of single user areas (`calendar`, `discover`, `library`, `favorites`, `requests`, `statistics`, `title`) are accepted and do nothing. The way back is the version before: data is as it was and base's tables stay in the schema `base`, unused.
  At each start, what changed meanwhile is brought to base: changed passwords, ended sessions, disabled and lowered accounts. The start ends on the
  maintenance page when no enabled Owner can administer base, or when base would keep more for somebody than the account allows. A backup holds base's
  `secret.key` too; after restoring one, restart.
- `JULARR_PREVIEW=true` starts a Jularr to click through on a copy of the data: no background job runs and no other machine is reached (only covers come from the providers' public image
  hosts); what a button would start stays queued. Mount the media folders read-only, because a file is deleted by the request itself. Never set it on the real instance: it would stop working. `scripts/preview-copy.sql` takes the sign-ins and stored secrets out of the copy first.
- A part of `base` in the making is tried here at once with `BASE_WORK=<work folder of base> scripts/with-base.sh <build or test command>`; what is committed builds with the copy in `base/`.
- `src/Jularr.Web`: the pages on base. A host starts them in three steps of `JularrWebHost`: `Add(builder, hostHasJularrServices)`,
  `Map(app)` (base's middleware covers every request that passes it), `PrepareAsync(app)`, then its own start. Base's data folder is
  `BASE_DATA`, else `base` under `DataPath`.

## Commands

```bash
dotnet build Jularr.sln
cd src/Jularr.Frontend && npm ci && npm run check && npm test && npm run verify:ui
```

Tests need the isolated test server (never the dev database). Where `/tmp` is tmpfs or overlay, set `TMPDIR` to a folder on the real disk.

```bash
docker run -d --name jularr-test-pg -p 127.0.0.1:15433:5432 -e POSTGRES_USER=jularr_test \
  -e POSTGRES_PASSWORD=isolated-test-password -e POSTGRES_DB=jularr_test_admin postgres:18 \
  -c fsync=off -c synchronous_commit=off -c full_page_writes=off   # throwaway data only: tests do not wait for the disk
export JULARR_TEST_DB='Host=127.0.0.1;Port=15433;Username=jularr_test;Password=isolated-test-password;Database=jularr_test_admin'
dotnet test tests/Jularr.Backend.Tests --filter "FullyQualifiedName~StorageTests"
```

Backend tests that render Razor pages need the built frontend assets: in a fresh worktree run `npm ci && npm run build` in `src/Jularr.Frontend` once, otherwise they fail with `storage_unavailable`.
On the shared development machine, run tests through `devq` with `JULARR_TEST_DB` set as above; it sends them to the remote test machine, which has its own isolated test server on the same port. Storage and download test classes (`SourceTests`, `BrowserAssistanceTests`, the download and library storage tests) fail there with `storage_unavailable`, because that container has only an overlay filesystem; run those classes locally (`nice -n 15`, after building the frontend assets). The full regression runs on GitHub (PR label `ci/full`), not locally.

`scripts/check.sh` runs what CI would run for the changes against `origin/main` (commits and working tree): the selected backend tests,
the frontend check and the browser smoke, each only when its files changed; it ends with `check: green` or `check: red (...)`.

Browser tests need `npm run build` in the frontend first:

```bash
dotnet build tests/Jularr.E2E.Tests -c Release
pwsh tests/Jularr.E2E.Tests/bin/Release/net10.0/playwright.ps1 install chromium
dotnet test tests/Jularr.E2E.Tests -c Release --no-build --filter "FullyQualifiedName~LayoutShiftTests"
```

Locally, `eval "$(scripts/local-ffmpeg.sh)"` fetches CI's pinned FFmpeg (no root), so the playback tests run without CI.
`scripts/dev-instance.sh` starts a Jularr to click through on the test server: a catalog and library in the live proportions, covers, progress and
real files that play; it prints the address and sign-in, logs warnings to `~/.cache/jularr-dev/host.log` and is removed again on Ctrl+C.
`scripts/test-instance.sh` keeps a local Jularr with its own database on the test server and folders in `~/.local/share/jularr-test`: the Owner enters a real indexer, download server and VPN once, `save` keeps that state and `copy` makes a fresh instance of it for every test. The update backup of the instance runs the PostgreSQL tools of the test server itself (`scripts/test-pg-tool.sh`, `docker exec`), because a local `pg_dump` older than the server cannot dump it. The states hold the entered keys and never leave the machine.
Before a PR that changes something visible, run `scripts/walkthrough.sh` (a fresh copy of `eingerichtet`) or `scripts/walkthrough.sh <address>` and look at the pictures: screenshots of the main pages and every admin page at 375, 820 and 1440 px in light mode and at 375 and 1440 px in dark mode (files with `-dark`) in `~/.local/share/jularr-test/walkthrough/`, with console errors, failed requests, sideways scroll (and what sticks out) and load time per mode in `summary.md`. It stops with exit code 1 when the instance serves the maintenance or start-up page (HTTP 503), so a run never looks green when the app is not up.

Android (in `clients/android`, JDK 17, Android SDK 36): `gradle :app-tv:testDebugUnitTest :app-mobile:testDebugUnitTest`.
The phone app to try on a phone (shrunk like a release, signed with the debug key): `gradle :app-mobile:assemblePreview`.

Apple (in `clients/apple`, Xcode 26): there is no Mac, so GitHub builds it (workflow `Apple`, branches `apple/**` and PRs that touch it). It takes pictures of every demo screen on an iPhone and an iPad simulator, each in two jobs side by side (`player`: the long tests named in the workflow, `rest`: all others); the unit tests run on the iPhone. The pictures are in the run's artifacts `pictures-iphone-*` and `pictures-ipad-*`. For a real device the workflow `Apple device build` packs an unsigned app after every change on `dev` (artifact `Jularr-unsigned-ipa`); whoever installs it signs it with an own Apple account. Demo data only shows with the launch argument `-demo <screen>` (`App/DemoLaunch.swift`). `-demo-width <points>` with it narrows the window as split screen does; the iPad pictures `ipad-schmal-*` (375 pt) and `ipad-halb-*` (590 pt) use it. Without it, a connected account opens Start, Library, Watchlist and Search with its server's titles (`Data/Server`) and plays their videos (`Data/Server/ServerPlayback`, `Features/Player`). In the player the buttons under the slider and the gear open a panel at the right (iPad, phone held sideways) or a sheet from below (upright phone, narrow window); tapping, double tapping, holding and pinching work on the video, a swipe up in its lower half opens the chapters, a swipe down from its upper half closes the player, and the lock screen shows and controls what plays. Screenshots of the upright player have `-hoch` in their name, so the workflow does not turn them. A person under a title's cast has a page with their titles. Search loads further pages of the library and of the film and series search as the viewer reaches the end; the anime catalog answers once. While a request is waiting, searching or loading and a page shows, one loop asks about one title every 10 s (`Model/RequestPolling`). The account menu of the four tabs opens the settings (`Features/Settings`): appearance and accent colour and the subtitle look stay on the device; playback, languages, signed-in devices and statistics are the server's. Covers, the last start page and the last searches are kept per account in the app's Caches and go with the account. The connect page asks every address of the own network (at most a /24) on UDP 37812 (`Data/Discovery`, the server needs `DeviceDiscovery` turned on) and keeps a server's public address when the server there names the same one (the list shows it as soon as that is confirmed); the simulator has no local network permission, so the question and its refusal show only on a real device.

CI runs on PRs to `main` and `dev`; the label `ci/full` adds the full regression. The required checks of `dev` are `test` and `authorship`; `test` is decided by one Backend run per head commit (`backend-pr.yml`, concurrency group per PR). Adding `ci/full` starts a Backend run with the full regression that replaces the running one; while the label is set, every push runs the full regression, so add it when the PR is ready to merge and merge only after that run is done. A draft runs no tests and its `test` fails until it is ready for review. In every workflow only a newer push of the same PR cancels a run; runs on `dev`, `main` and tags and nightly runs are never cancelled. A `test` cancelled by hand blocks the merge until `gh run rerun <run-id>`. In `backend.yml` the smoke and shard jobs have `needs: build` (no polling for the artifact): they start only when the build is done and hold no runner while it waits in the queue; the `gate` still fails when the build, smoke or a shard is not `success`. The classes in `NIGHTLY` / `NIGHTLY_E2E` of `scripts/ci-select-backend-tests.py` run only nightly (or `gh workflow run backend.yml -f nightly=true`) and in PRs that touch their area.

## Migrations

- New file `database/migrations/NNNN_short_name.sql`: the next number without gaps, plain SQL without `BEGIN`/`COMMIT`, guards such as
  `IF NOT EXISTS` where they help.
- Never change a released migration; fix it with the next one. Test it in `DatabaseMigrationTests` (baseline, data, migration, data kept).
- The account-only test host (`AuthenticationTests.Host` without library) applies only the migrations it names. A new column that code reads on every host (for example `InstanceSettings`, read by the worker) goes into that list, and the PR runs with label `ci/full`.
- On start Jularr backs up the database and keys, then runs all pending migrations in one transaction. On failure nothing changes and a
  maintenance page is shown (the process stays up, so a proxy shows the page and a restart policy does not loop).
- The page's text follows the failed step and the `Code` of the `DatabaseUpgradeException` (a short safe word, never the message, which can hold paths):
  `database_newer`, `history_mismatch` and `changed_during_backup` are refusals (nothing ran, so no "rolled back" and a to-do of their own); `install_failed` is a failed first installation (no previous version to start); `database_unreachable` is a database that stayed closed after waiting up to a minute for it (a wrong sign-in fails at once), so a database that is only late delays the start instead of ending the process. Any other exception in the update becomes `database_error` (step `database`); only the host's own cancel passes through. The update backup goes only to the default folder or to a folder the Owner chose that exists and is writable (`backup_folder_unusable`, shown as a hint); it never creates the Owner's path.
  A new refusal gets a code and the keys `maintenance.databaseUpdate.text.<key>` and `.todo.<key>` (`UiResources.cs`, `de.json`) in
  `DatabaseMaintenance.CodeKeys`; test it in `DatabaseMigrationTests`. The status and failure pages read the German catalog once (`DatabaseMaintenance.GermanTexts`), never per request.
- `node scripts/freeze-baseline.mjs` is for releases only.

## Release

Chats work on `dev` (see `AGENTS.md`). A release merges `dev` into `main` with the owner's yes. The release commit's Frontend and
Backend Full runs are green (`gh run list --commit <sha>`; start Frontend by hand with `gh workflow run Frontend --ref main` if the
commit changed no frontend file). A docs-only commit (`docs/**`, `AGENTS.md`, `README.md`) gets no Backend Full on push: start it with
`gh workflow run backend.yml --ref main`. Then:

```bash
git fetch origin && git tag vX.Y.Z origin/main && git push origin vX.Y.Z
```

A dev release needs no yes: a prerelease tag on a commit of `dev` (`v0.2.94-dev.1`), after Frontend and Backend Full are green for it
(`gh workflow run backend.yml --ref dev`). It gets only its version tag, never `latest`.
A suffix (`v0.3.0-rc.1`) makes a prerelease; the TV app has its own tag `tv-vX.Y.Z`. A server updates with `JULARR_VERSION` in `.env` and
`docker compose pull && docker compose up -d`.

The owner's local preview (`scripts/run-main-preview.ps1`) runs only `origin/main` from its own checkout; do not develop in it.

## Code rules

- Pages call Backend services through DI, never over HTTP or with their own SQL. Browser scripts use the same service API or server-rendered fragments.
- The Backend owns permissions, validation, transactions and storage. Services read; writes and business rules live in `Logic`; one service call is
  one transaction. Workers only run System services.
- SQL is written in the executing method with bound parameters and explicit columns. Lists read one bounded page, without counts.
- No new third-party library or native dependency without the owner's yes.
- Never log tokens, codes or passwords, and never put them in URLs.
- Unreachable storage never counts as deleted: an offline NAS or empty mount point removes no files or inventory.
- Store timestamps as UTC and render them with `LocalTime`.
- Server-rendered HTML from the C# components; every route works without JavaScript.
- Every visible text is a UI resource key declared in English in `src/Jularr.Frontend/Localization/UiResources.cs`; no hard-coded language.
  The iPhone and iPad app's keys are listed in `Localization/apple-keys.txt` (its own are `apple.*`); every one has a text in English, German and Indonesian (`UiLocalizationTests`; a further language also joins the list there).
  The TV app's texts are keys `tv.*` there too: it loads them at start (`/api/v1/localization/texts/current?prefix=tv.`) and uses `tvString`,
  never `stringResource`; its `strings.xml` keeps the same English as the fallback (`Tools/tv-texts.test.mjs` checks both).
  The TV home's rows and their order come from `/api/v1/tv/home` (`ReadTvHomeV1.DiscoverRows`); the app draws the kinds it knows and skips the rest.
  The TV side menu comes from `/api/v1/tv/menu` (`ReadTvMenuV1`): an entry whose module is off or whose permission is missing is left out. The app always keeps home and settings. It also puts the Library before Favorites (the server names no Library entry yet) and draws the profiles entry as the account circle at the foot.
  The TV's look (dark or light, accent, reduced motion) is chosen on the TV itself and kept there (`settings/ThemeChoice.kt`); all colours come from `TvTheme.kt`, where the accent is the scheme's inverse pair. The player is always dark. `/api/v1/tv/look` stays for older apps.
  Raise `ReadTvAppV1.MinimumVersion` when the server sends something older TV apps cannot show: they then show "update needed" on their home.
- Covers keep only their widths (`CoverPaths.Widths`): the downloaded original leaves once every width is made, to keep the data volume small; a browser without the stored format (JPEG XL: Edge, older browsers) gets a copy
  made once from the width itself and kept in the cache of external images, bounded by the Owner's days and size. What Discover shows first is made ready by the job `covers`
  (`PrepareDiscoverCoversV1`), so nobody waits for a download or an encoder there.
- Trickplay sheets exist only for videos played within `GenerateTrickplayV1.KeepDays` (90); the job removes the others first, to keep the data volume small.
- Use the design tokens (`src/Jularr.Frontend/Modules/Appearance/Theme.scss`, `Palette.ts`), never literal colours, radii, shadows or font sizes.
  Change a look in its token or the shared component, and reuse shared components instead of copying them.
- No layout shifts: images have dimensions, script-only controls show through `@media (scripting: enabled)` and keep their room.
- Personal rankings such as "For you" are precomputed: a background job (`RefreshDiscoverTasteV1`, job `discoverTaste`) stores them (`ProfileTaste*`), the request only
  reads the stored rows, and the job's own query is bounded (`ExternalWorkLogic.TasteCandidates`). Never rank or sort a catalog inside a request.
- A page's reads that need nothing of each other run together (`Task.WhenAll`; every service call has its own connection). A statement keeps one text for one shape: the web lane
  prepares it, and a value written into the text would be planned anew each time.
- Speed budget: a page answers in 0.03 s server time, a part loaded afterwards in 0.1 s. A part that cannot is a `DeferredSection` (skeleton of
  fixed height, loaded right after the page); a click always answers at once, and a page slower than 0.1 s shows the wait bar and a skeleton.

## UX rules (owner)

- The breadcrumb in the top bar is the only page title; never repeat it as a heading.
- At most one row of tabs per page.
- Flat and quiet: no grey surfaces, glass, gradients or extra shadows. One stroke-only icon set (`src/Jularr.Frontend/Assets/Icons`).
- Settings are inputs in their card, saved by the page's one save pill. Dialogs only add something new or confirm a destructive step.
- Actions post through htmx and swap only their region; their result is the short hint at the bottom, not page content.
- Admin lists use the shared list kit, 25 rows per page (Next only when the page is full) and the floating action dock. User lists scroll endlessly.
- Every row of a list looks alike; nothing moves while content loads.
- On phones every tap target is at least 44x44px. Truncated text shows its full value on hover, focus and tap.

## Traps

A trap seen twice becomes a line here; remove lines that no longer apply.

- A change to the web player (`Modules/Player`) gets the label `ci/full`: the PR checks skip the browser tests, and #2094 stopped every player on main.
- A change to a list's default, bar, tab or label: search `tests/Jularr.E2E.Tests` for it and fix the test in the same PR; main went red this way (#1918, #1929, #1947).
- E2E checks only its own downloads, commands and rows: the background search or the next release may already have acted (#1872, #1876, #2041).
- E2E tests switch the keyless catalogs off; otherwise a health check or a live catalog races them (#1866, #1918, #1929).
- Tests count library titles, not Discover catalog titles; the catalog fills itself (#1674, #1708).
- Test folders live on disk (`TMPDIR`), not in a RAM-backed `/tmp`: download storage refuses tmpfs (#1748, #1840).
- Layers use the `--z-*` tokens of `Theme.scss`, never a bare number; menus slid under tabs and off the phone screen (#1823, #1891).
- Phone taps use `HitArea.phone-hit-area`, and an absolute child (tap area, hidden label) needs a positioned parent inside its overflow wrapper,
  or it escapes its pane or widens the page (#1853, #1871, #2043).
- Nothing is wider than the shell: `.app-main` clips sideways overflow, so a too-wide part is cut, not scrolled. Wide tables scroll in their own
  wrapper; a new page goes into `NoSidewaysScrollTests`, which finds what the clip hides (#2043, #2053).
- After merging main, build and run `UiLocalizationTests`: merges dropped keys and allowlist entries and broke main (#1503).
