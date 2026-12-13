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
| Sign-in | Cookie + PBKDF2 (ASP.NET Identity hasher), TOTP, Plex sign-in, owner-approved sign-up | Argon2id, TOTP, passkeys, sessions, **sign-in through JulOS** (OIDC), sign out everywhere |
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
- 0.2: `base/` is a copy of base **v2.0.0** (the stable release of 2026-12-13; the plan named the pre-release `2.0.0-dev.74`, the stable tag differs from it by chart fixes and docs only),
  made as `scripts/new-app.sh` and `sync-base.sh` copy it (`base/MANIFEST` lists every file; never edit inside `base/`, change it in the base repository and run `sync-base.sh` again).
  Nothing references it yet, so the old projects are untouched; their full build runs before the merge into `dev`.
- 0.3 (written, NOT yet built or run: the build queue never gave a slot; check before accepting): `src/Jularr.Web` is an empty base host (no pages, no migrations of its own; `/settings` is its only place, admin its only role) and `tests/Jularr.Web.Tests` tests it, both in `Jularr.sln`.
  Base's tables live in the schema `base` of Jularr's own database (the connection's Search Path); the host makes the schema before base runs its migrations (`JularrWebHost.EnsureSchemaAsync`; a stopgap until base offers it, the base chief is asked for proper support). Only `base/`, `src/Jularr.Web` and `tests/Jularr.Web.Tests`
  take base's build settings by a path condition (`eng/base-projects.props`, imported from the root `Directory.Build.props`; central package versions in `Directory.Packages.props`), also a stopgap until base supports an existing repository; the old projects' properties were compared before and after and are equal.
  Start locally: `JULARR_DB='Host=127.0.0.1;Database=jularr_dev;Username=...;Password=...' dotnet run --project src/Jularr.Web` (a throwaway database, never the live one) listens on `http://127.0.0.1:5180`
  (`--urls` or `ASPNETCORE_URLS` change it). Settings: `BASE_DB` (a full connection string with `Search Path=base`; wins over `JULARR_DB`), `JULARR_DB` (the old host's string; `Search Path=base` is added), and base's own `BASE_SECRET_KEY`,
  `BASE_SETUP_CODE`, `BASE_DATA`. Tests: `JULARR_TEST_DB` (the isolated test server of `docs/DEVELOPMENT.md`; every test makes and drops its own database), `dotnet test tests/Jularr.Web.Tests`.

**Stage 1: sign-in and desk through base (1 to 2 weeks).**
- `Jularr.Web` serves sign-in, the shell and the settings menu: password, TOTP, passkeys and "Sign in with JulOS"; `Embeddable` for the desk window.
- Accounts move once into base's users (a migration that keeps ids in a mapping table). The old PBKDF2 hashes are accepted once and replaced by Argon2id at the next sign-in.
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

## Parts base lacks (C-14: built here as a stopgap, handed to base)

1. Backup before migrations (Jularr has it; base's `Migrator` has none).
2. Importing old password hashes (PBKDF2) once.
3. Device pairing and bearer tokens for native apps.
4. Built client code (Vite) for player, reader and emulator: base's rule CODE-06 allows no build. Needs the owner's decision: an exception for these parts, or a rewrite without a build.

## Open questions for the owner

- Go for stage 0 and 1?
- Player, reader and emulator keep their Vite build (exception to CODE-06), yes or no?
