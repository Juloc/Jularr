# Jularr agent rules

Jularr is a self-hosted media platform. Build, test, migration and release commands and the few code and UX rules: [Development](docs/DEVELOPMENT.md).
Find code with `rg`; the code is the reference.

## Owner

- Open product and UX questions are the owner's decision: ask briefly instead of guessing. Bugs and clearly scoped work need no question.
- A chief chat plans and reviews; build agents build from its plan (the owner's rule).

## Safety

- Never commit or show secrets.
- Never touch a live or dev database. Tests run only against the isolated test database.
- The baseline `database/*.sql` is frozen. Schema changes are new `database/migrations/NNNN_name.sql` files.
- Do not overwrite other people's or uncommitted changes.

## Git

- Chats work on `dev`: one branch from `origin/dev` per piece of work, merged into `dev` by the chat itself with green checks
  (a PR to `dev` or a local merge, never a force push). Aim under about 500 changed lines per branch, split anything bigger.
  If `dev` moved, merge `origin/dev` in instead of rebasing.
- `main` only gets `dev` merged in with the owner's explicit yes (a release). Small fixes without new behaviour may go straight to `main`;
  the owner gets a short note, and `main` is merged back into `dev` the same day.
- Author and committer are exactly `Juloc <25334456+Juloc@users.noreply.github.com>`, with no AI attribution or co-author lines.
  GitHub's own squash and merge commits are the only other committer.
- Run `node scripts/install-git-hooks.mjs` before committing. Never use `--no-verify`, never force push.
- If `main` or `dev` is red, nobody merges into it until it is green again. An e2e test that turns red without a code cause goes
  into `NIGHTLY_E2E` (`scripts/ci-select-backend-tests.py`) the same day and gets its own fix.

## Checks

- Before a push: the build and the tests of what you changed, plus `node scripts/verify-repository-hygiene.mjs`.
- The full run is on GitHub, not on the machine: a PR to `dev` with the label `ci/full` for code; merge only when it is green. `scripts/check.sh` stays for a check without GitHub.
