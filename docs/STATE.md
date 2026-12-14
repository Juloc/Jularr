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
- 14 Dec: S1 (sign-in, live security bug) is on `dev` (PR 2111, full regression 18 of 18 green) and S2 (start and failure pages, plus the scheduled backup's missing-folder gap) too (PR 2112, full regression green; the pages looked at at 375 and 1440, light and dark).
- Owner decisions of 14 Dec: player, reader and emulator keep their Vite build (exception to CODE-06); he links the existing accounts to their JulOS persons by hand; the Plex sign-in is dropped (JulOS replaces it; Plex stays as a library source).
- **Next step:** (1) release 0.2.94 (S1) once the October commits are settled (see "Ready for release"). (2) Step 0.3: base's own-schema and build-settings parts are built in base by this chat (C-14), then `src/Jularr.Web` on them.

## Branches

- `base/0.2-copy`, `wip/stage-0.2-merge`: merged into `dev` (PR 2110); GitHub refused deleting the remote branch, it can go.
- `base/0.3-web-host`: draft of `src/Jularr.Web`; never built or run; holds the two parts base must offer instead (schema creation, path-conditional root props). Rework onto base's parts.
- `docs/readme-product-page`: no screenshots yet; the script never ran.
- `direct-download-resume` (#1625): **not on GitHub** (the owner: keep it local until its step). One commit, not through the full check; review findings B1-B6 (brief S9). Carried as `handover/carry/jularr-direct-download-resume.bundle` beside the repositories.
- 46 old local branches from before October cannot be pushed (old author addresses; history is not rewritten); they live only in the old bundles.

## Open owner questions

- Stage 1 (`docs/plans/stage-1.md`): sign-up mode; the TV app's session screen; profiles unchanged. The second factor (G1) is asked by the base chief.
- May a paired TV or phone device set or remove the PIN of its profile? Storage connections with a wake address are skipped by the storage check: intended?
- Colour of the new Jularr surface; the audit proposal #1456 (security checks in CI).

## Known faults

- The release run's deploy step ends in 403 from Dockhand since 0.2.90 (wrong webhook secret?); the image and the release are still made. Deploy by hand until it is fixed (the owner: later, no hurry).

## Only on the old PC (names only)

- The #1625 bundle above; the local git settings `core.hooksPath=.githooks` and the `/.claude/` exclude; the review scratch files (all their content is in `docs/reviews/`).
- Live is unchanged (`0.2.93`).

## Ready for release

The owner said yes to releasing S1 (14 Dec, release round through the coordinator). `dev` at 25ede176b passed Backend Full and Frontend; the tag v0.2.94 was not pushed: the six October commits in `dev`'s history (old author address) are refused by the authorship check on their way into `main`, on purpose. Waiting for the owner's choice (name them once in the check, or a content-only commit on `main`). 
