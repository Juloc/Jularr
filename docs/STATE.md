# State

A short hand-over page. History is in git and the GitHub releases.

- Live: `0.2.93` in the stack `jularr` (image `ghcr.io/juloc/jularr:latest`, own PostgreSQL 18). The stack `arr` beside it is not Jularr's.
- Branches: chats work on `dev` (see `AGENTS.md`); `main` is the last release.
- Not on `base` yet; the plan is `docs/BASE-MIGRATION.md`. Not in the JulOS store: Jularr keeps its own database server and needs the media folders (docker-app `docs/SCOPE.md`).
- Open work: GitHub issues; the backlog is issue 1988.

## Move onto base (2026-12-13)

- Stage 0, step 0.1 is done: the authorship check (`.githooks/pre-push`, `.github/workflows/authorship.yml`) no longer checks commits already on `origin/main` or `origin/dev`; a push to `main` still checks its whole range. `dev`, `fix/maintenance-page` and `docs/readme-product-page` are pushed.
- Next: step 0.2 (copy base into `base/`), only after the owner has looked at 0.1. Steps 0.3 (an empty `src/Jularr.Web` host beside the old one) and 0.4 (CI for it, with issue #1456) follow, each shown to him first.
- The owner's rule of 2026-12-13: open issues are done inside the steps of the move, not on their own, and nothing is called done until he has gone through every page and every piece of logic.
- Branch `fix/maintenance-page`: the failed-update page with step-specific text. **Not compiled, not tested, not looked at.**
- Branch `docs/readme-product-page`: README as an English product page. **No screenshots yet**; `scripts/readme-screens.cs` has never run.
- Issue #1625 (resuming direct downloads) is built with tests but uncommitted on a local branch; it waits for the owner's decision and the step it belongs to.
- Live is unchanged (`0.2.93`); nothing was deployed.
- Releasing `dev` into `main` later carries the six October commits into `main`'s range, which the check refuses there; that is decided with the owner before the first release.
