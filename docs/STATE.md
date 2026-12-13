# State

A short hand-over page. History is in git and the GitHub releases.

- Live: `0.2.93` in the stack `jularr` (image `ghcr.io/juloc/jularr:latest`, own PostgreSQL 18). The stack `arr` beside it is not Jularr's.
- Branches: chats work on `dev` (see `AGENTS.md`); `main` is the last release.
- Not on `base` yet; the plan is `docs/BASE-MIGRATION.md`. Not in the JulOS store: Jularr keeps its own database server and needs the media folders (docker-app `docs/SCOPE.md`).
- Open work: GitHub issues; the backlog is issue 1988.

## Move onto base (2026-12-13)

- Build phase (the owner, 13 Dec): build on `dev` without asking per step; he guards the user concept and a clean structure (logic, data and look apart); design questions and pictures go to him through the coordinator. No stopgaps: parts base lacks are asked of the base chief (`docs/BASE-MIGRATION.md`, `docs/plans/stage-1.md`).
- On `dev`: step 0.1 (authorship check skips public history), the review of 13 Dec (`docs/reviews/2026-12-13-*.md`, fix list `-FIXES.md`, slices S1-S11), exact briefs `docs/plans/fix-S1-sign-in.md`, `fix-S9-download-resume.md`, the stage 1 plan `docs/plans/stage-1.md` (nine steps, base gaps, owner questions).
- 13 Dec night: step 0.2 is on `dev` (PR 2110: `base/` = base v2.0.0, nothing references it; the full regression on GitHub was green, 18 of 18 jobs).
- **Next step:** (1) `fix/maintenance-page` (S2): re-run `DatabaseMigrationTests|StartupStatusTests|UiLocalizationTests` (fix commit 9545144fa not run yet), look at the pages at 375 and 1440, light and dark (rendered HTML from the builder is not kept), full check on GitHub (PR to `dev`, label `ci/full`), merge. (2) `fix/s1-sign-in` (S1, live security bug): finish the brief `docs/plans/fix-S1-sign-in.md` from its WIP commit, then the same. (3) Step 0.3: base's own-schema and build-settings parts are built in base by this chat (C-14), then `src/Jularr.Web` on them.

## Branches

- `base/0.2-copy`, `wip/stage-0.2-merge`: merged into `dev` (PR 2110); GitHub refused deleting the remote branch, it can go.
- `base/0.3-web-host`: draft of `src/Jularr.Web`; never built or run; holds the two parts base must offer instead (schema creation, path-conditional root props). Rework onto base's parts.
- `fix/maintenance-page` (S2): all six findings built (front 1, 2, 4, 6; core-data 1, 3), one commit each; builds; 87 of 89 tests green, the 2 red were test mistakes, fixed in 9545144fa but not re-run; no screenshots yet. Found beside it: the scheduled backup (`BackupServices.cs`) has the same missing-folder gap as core-data 1; other locales lack the new texts (English fallback).
- `fix/s1-sign-in` (S1): step 1 (password change ends other sessions) started, WIP commit, not tested; steps 2-4 open.
- `docs/readme-product-page`: no screenshots yet; the script never ran.
- `direct-download-resume` (#1625): **not on GitHub** (the owner: keep it local until its step). One commit, not through the full check; review findings B1-B6 (brief S9). Carried as `handover/carry/jularr-direct-download-resume.bundle` beside the repositories.
- 46 old local branches from before October cannot be pushed (old author addresses; history is not rewritten); they live only in the old bundles.

## Open owner questions

- Stage 1 (`docs/plans/stage-1.md`): JulOS and existing accounts; Plex sign-in kept or dropped; sign-up mode; the TV app's session screen; profiles unchanged. The second factor (G1) is asked by the base chief.
- May a paired TV or phone device set or remove the PIN of its profile? Storage connections with a wake address are skipped by the storage check: intended?
- Colour of the new Jularr surface; the audit proposal #1456 (security checks in CI).

## Only on the old PC (names only)

- The #1625 bundle above; the local git settings `core.hooksPath=.githooks` and the `/.claude/` exclude; the review scratch files (all their content is in `docs/reviews/`).
- Live is unchanged (`0.2.93`); nothing was deployed.

## Ready for release

Not ready. Before a release: `fix/maintenance-page` checked and looked at, the README screenshots, the October commits in `dev`'s history (the authorship check refuses them on a push to `main`) settled, `main`'s red nightly "Backend Full" and the red release run of v0.2.93 explained, and slice S1 fixed.
