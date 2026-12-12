# State

A short hand-over page. History is in git and the GitHub releases.

- Live: `0.2.93` in the stack `jularr` (image `ghcr.io/juloc/jularr:latest`, own PostgreSQL 18). The stack `arr` beside it is not Jularr's.
- Branches: chats work on `dev` (see `AGENTS.md`); `main` is the last release.
- Not on `base` yet; the plan is `docs/BASE-MIGRATION.md`. Not in the JulOS store: Jularr keeps its own database server and needs the media folders (docker-app `docs/SCOPE.md`).
- Open work: GitHub issues; the backlog is issue 1988.

## Paused (2026-12-12, the owner's focus is JulOS and the main apps)

- On `dev`: the restart of `dev`, the family's git way, the plan `BASE-MIGRATION.md` (every step planned and accepted with the owner), `ISSUES-BY-AREA.md`, and the walkthrough with a dark pass that stops on the maintenance page.
- Branch `fix/maintenance-page`: the failed-update page self-contained with step-specific text. Built and committed, **not compiled, not tested, not looked at**. Next: the affected backend tests and `verify-ui-resources.mjs`, then screenshots at 375 and 1440, light and dark.
- Branch `docs/readme-product-page`: README as an English product page, the old text moved to `OPERATIONS.md` and `ARCHITECTURE.md`, and `scripts/readme-screens.cs`. **No screenshots yet**, the README links to missing PNGs; the script has never run (check that it lets the app's own images under `/build/` through). Next: run it on a test instance and look at every picture.
- Nothing of the move onto base is built. Next: plan stage 0 in small steps with the owner.
- Live is unchanged (`0.2.93`); nothing was deployed.
- **Not pushed yet.** Jularr's authorship check (`.githooks/pre-push` and `.github/workflows/authorship.yml`) checks every commit between the old `dev` and the new one; that range holds `main`'s history and the six October commits, some with an old committer address, so the push is refused (and would turn CI red). First step when work goes on: let the check skip commits already on `origin/main` or `origin/dev` (they are public and cannot change), then push `chief/dev-revive` to `dev` and the two branches. The branches are safe in the local repository and its worktrees `.claude/worktrees/chief`, `maintenance-page` and `readme`.
