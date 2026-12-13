# State

A short hand-over page. History is in git and the GitHub releases.

- Live: `0.2.93` in the stack `jularr` (image `ghcr.io/juloc/jularr:latest`, own PostgreSQL 18). The stack `arr` beside it is not Jularr's.
- Branches: chats work on `dev` (see `AGENTS.md`); `main` is the last release.
- Not on `base` yet; the plan is `docs/BASE-MIGRATION.md`. Not in the JulOS store: Jularr keeps its own database server and needs the media folders (docker-app `docs/SCOPE.md`).
- Open work: GitHub issues; the backlog is issue 1988.

## Move onto base (2026-12-13)

- Build phase (the owner, 13 Dec): chats build on `dev` without asking per step; he guards the user concept and a clean structure (logic, data and look apart); design questions and pictures go to him through the coordinator. No stopgaps: parts base lacks are asked of the base chief (`docs/BASE-MIGRATION.md`).
- Stage 0: 0.1 (authorship check skips public history) is on `dev`. 0.2 (`base/` = base 2.0.0, nothing references it yet) is on branch `base/0.2-copy`; it is merged into `dev` once the full check has run.
  0.3 (`src/Jularr.Web`, an empty base host) is a draft on branch `base/0.3-web-host`, never built or run; it waits for base to offer its own schema and build settings for an existing repository. 0.4 (CI for it) follows 0.3.
- Branch `fix/maintenance-page`: not compiled, not tested, not looked at. Branch `docs/readme-product-page`: no screenshots yet.
- Issue #1625 (resuming direct downloads): built with tests, committed only on the local branch `direct-download-resume`, not pushed, not through the full check.
- Review of 13 Dec: eleven areas read, every finding checked by a second reader; the confirmed ones are in `docs/reviews/2026-12-13-FIXES.md` as slices S1 to S11, nothing built yet. S1 (sign-in: a password change ends no other session) matters most and is live today.
- Live is unchanged (`0.2.93`); nothing was deployed.

## Ready for release

Not ready. Before a release: `fix/maintenance-page` checked and looked at, the README screenshots, the October commits in `dev`'s history (the authorship check refuses them on a push to `main`) settled, and `main`'s red nightly "Backend Full" and the red release run of v0.2.93 explained.
