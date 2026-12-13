# State

A short hand-over page. History is in git and the GitHub releases.

- Live: `0.2.93` in the stack `jularr` (image `ghcr.io/juloc/jularr:latest`, own PostgreSQL 18). The stack `arr` beside it is not Jularr's.
- Branches: chats work on `dev` (see `AGENTS.md`); `main` is the last release.
- Not on `base` yet; the plan is `docs/BASE-MIGRATION.md`. Not in the JulOS store: Jularr keeps its own database server and needs the media folders (docker-app `docs/SCOPE.md`).
- Open work: GitHub issues; the backlog is issue 1988.

## Move onto base (2026-12-13)

- Build phase (the owner, 13 Dec): build on `dev` without asking per step; he guards the user concept and a clean structure (logic, data and look apart); design questions and pictures go to him through the coordinator. No stopgaps: parts base lacks are asked of the base chief (`docs/BASE-MIGRATION.md`, `docs/plans/stage-1.md`).
- On `dev`: step 0.1 (authorship check skips public history), the review of 13 Dec (`docs/reviews/2026-12-13-*.md`, fix list `-FIXES.md`, slices S1-S11), exact briefs `docs/plans/fix-S1-sign-in.md`, `fix-S9-download-resume.md`, the stage 1 plan `docs/plans/stage-1.md` (nine steps, base gaps, owner questions).
- Next step: the full check of `wip/stage-0.2-merge`, then merge 0.2 into `dev`; then S1 (a password change ends no other session, live today); 0.3 waits for base's own-schema and build-settings parts.

## Branches

- `base/0.2-copy`: `base/` = base 2.0.0, nothing references it. Checked: manifest. Not checked: full build of the old solution.
- `wip/stage-0.2-merge`: old `dev` + `base/0.2-copy` merged; the full check never ran (devq was full). Merge `origin/dev` in, run the check, then fast-forward `dev`.
- `base/0.3-web-host`: draft of `src/Jularr.Web`; never built or run; holds the two parts base must offer instead (schema creation, path-conditional root props). Rework onto base's parts.
- `fix/maintenance-page`: never compiled or tested; review findings front 1, 2, 4, 6 belong to it (slice S2).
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
