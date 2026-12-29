# State

A short hand-over page. History is in git and the GitHub releases.

- Released: `0.2.97` (29 Dec, migrations 0106 to 0122; tried on a copy of a large library that came from 0.2.96: 20 s backup, 13 s migrations, all counts kept) and the TV app `tv-v0.5.0`. Before it: `0.2.96` (23 Dec, migrations 0095 to 0105), `0.2.95` (22 Dec, migrations 0074 to 0094) with `tv-v0.4.0`, `0.2.94` (14 Dec, S1 sign-in fix), live on the Cubi since 14 Dec (deployed by hand by the coordinator, healthy), and `0.2.93` in the stack `jularr` (image `ghcr.io/juloc/jularr:latest`, own PostgreSQL 18). The stack `arr` beside it is not Jularr's.
- Branches: chats work on `dev` (see `AGENTS.md`); `main` is the last release.
- On `base` since 0.2.97: every page except the video player, the reader and the old account and error addresses; the plan is `docs/BASE-MIGRATION.md`. Not in the JulOS store: Jularr keeps its own database server and needs the media folders (docker-app `docs/SCOPE.md`).
- Open work: GitHub issues; the backlog is issue 1988.

## Move onto base (2026-12-13)

- Build phase (the owner, 13 Dec): build on `dev` without asking per step; he guards the user concept and a clean structure (logic, data and look apart); design questions and pictures go to him through the coordinator. No stopgaps: parts base lacks are asked of the base chief (`docs/BASE-MIGRATION.md`, `docs/plans/stage-1.md`).
- On `dev`: step 0.1 (authorship check skips public history), the review of 13 Dec (`docs/reviews/2026-12-13-*.md`, fix list `-FIXES.md`, slices S1-S11), exact briefs `docs/plans/fix-S1-sign-in.md`, `fix-S9-download-resume.md`, the stage 1 plan `docs/plans/stage-1.md` (nine steps, base gaps, owner questions).
- 13 Dec night: step 0.2 is on `dev` (PR 2110: `base/` = base v2.0.0, nothing references it; the full regression on GitHub was green, 18 of 18 jobs).
- 14 Dec: S1 (sign-in, live security bug) is on `dev` (PR 2111, full regression 18 of 18 green) and S2 (start and failure pages, plus the scheduled backup's missing-folder gap) too (PR 2112, full regression green; the pages looked at at 375 and 1440, light and dark).
- Owner decisions of 14 Dec: player, reader and emulator keep their Vite build (exception to CODE-06); he links the existing accounts to their JulOS persons by hand; the Plex sign-in is dropped (JulOS replaces it; Plex stays as a library source).
- G1 (owner, 14 Dec): old accounts move over during the sign-in itself, no setup link; in the same sign-in base asks for a second factor (authenticator or passkey, AUTH-06) unless the person signs in through JulOS, a step the owner has not seen yet (told to the coordinator).
- 14 Dec evening (the owner present): his answers for stage 1: sign-up keeps his approval, the TV app keeps listing and ending all sessions, profiles go (accounts are enough; extra profiles are deleted with their data, the one an account named as its main stays; a TV may later hold several accounts).
- Base parts built here and merged by the base chief: own schema and build settings (v2.0.1-dev.18, PR base#23); hook before migrations, `IPersonChanged`, `SessionReader`, import of old ASP.NET Identity hashes with the second factor set up in the first sign-in, unfinished imports expire after `ImportValidFor` (default 30 days) (v2.0.1-dev.23, PRs base#24, base#25, decisions 754-757).
- Steps 0.3, 0.4 and 1.1 on `dev` (PR 2115): empty base host `src/Jularr.Web` on base v2.0.1-dev.18, base's tables in schema `base`, roles admin/member/media manager, CI job `web-host`; full regression green.
- Profiles go: PR 2116 (migration 0074) is in `dev` since 19 Dec (full regression green).
- 20 Dec: `base/` synced to v2.0.1-dev.66 (Kit: Chip tone, Chips wrap, Badge/StateChip with a ready text and the paused state, for the Downloads page).
- 19 Dec: `base/` synced to v2.0.1-dev.65 (PR 2119). Password-only sign-in is base's default since then (`SecondFactor = Optional`), a host test keeps it. Before the host is deployed behind Caddy: `BASE_PROXY_TRUSTED` names the proxy (base CHANGELOG, forwarded headers). Profiles go (PR 2116) is in `dev`.
- **Next step:** steps 1.2 (people import, off unless `JULARR_IMPORT_PEOPLE=true`), 1.3a (the old host reads base's session) and 1.3b (the `IPersonChanged` hook in `Jularr.Web`: block, role, password, sign-out-everywhere reach the account and end its sessions and devices) are built. Next is 1.4, the sign-in page; it stops first for the owner's pictures. Ask him then which `ImportValidFor` Jularr uses (base default 30 days) and when the live import runs (after a backup).

## Branches

- `base/0.2-copy`, `wip/stage-0.2-merge`: merged into `dev` (PR 2110); GitHub refused deleting the remote branch, it can go.
- `base/0.3-web-host`: old draft, replaced by PR 2115 (merged); it can go.
- `docs/readme-product-page`: no screenshots yet; the script never ran.
- `direct-download-resume` (#1625): **not on GitHub** (the owner: keep it local until its step). One commit, not through the full check; review findings B1-B6 (brief S9). Carried as `handover/carry/jularr-direct-download-resume.bundle` beside the repositories.
- 46 old local branches from before October cannot be pushed (old author addresses; history is not rewritten); they live only in the old bundles.

## Ready from base (15 Dec)

- Password-only sign-in (owner decision of 15 Dec) is base's default `SecondFactor = Optional` since the sync to dev.65: a person without an authenticator signs in with name and password, a person with one still gets the code. The JulOS button hides when no hub is linked.

## Open owner questions

- Storage connections with a wake address are skipped by the storage check: intended?
- Colour of the new Jularr surface; the audit proposal #1456 (security checks in CI).

## Known faults

- The release run's deploy step ends in 403 since 0.2.90: Caddy's country rule (Germany only) sits before every route, so GitHub's runners abroad never reach Dockhand's webhook of the `jularr` stack; the secret is not the cause. The image and the release are still made; deploy by hand until Caddy lets that one signed path through. The owner chose that (14 Dec, option A): the caddy chat builds the path exemption, the coordinator applies it live; the next release shows whether it deploys by itself.

## Only on the old PC (names only)

- The #1625 bundle above; the local git settings `core.hooksPath=.githooks` and the `/.claude/` exclude; the review scratch files (all their content is in `docs/reviews/`).
- Live: see the top line.

## Ready for release

`dev` holds S2 beyond 0.2.94 (full regression green). Before a release: the README screenshots (`docs/readme-product-page`). Releases leave `dev` through a PR into `main` (protected: PR and the `authorship` check); the six October commits may enter `main` (DECISIONS.md, 2026-12-14).
