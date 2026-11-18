# Jularr agent rules

Jularr is a self-hosted media platform. Build, test, migration and release commands and the few code and UX rules: [Development](docs/DEVELOPMENT.md).
Find code with `rg`; the code is the reference.

## Owner

- Open product and UX questions are the owner's decision: ask briefly instead of guessing. Bugs and clearly scoped work need no question.
- No sub-agents unless asked.

## Safety

- Never commit or show secrets.
- Never touch a live or dev database. Tests run only against the isolated test database.
- The baseline `database/*.sql` is frozen. Schema changes are new `database/migrations/NNNN_name.sql` files.
- Do not overwrite other people's or uncommitted changes.

## Git

- One branch from `origin/main`, one PR, one result: aim under about 500 changed lines, split anything bigger.
  A PR stays open at most one day; if main moved, merge `origin/main` in instead of rebasing.
- Author and committer are exactly `Juloc <25334456+Juloc@users.noreply.github.com>`, with no AI attribution or co-author lines.
  GitHub's own squash and merge commits are the only other committer.
- Run `node scripts/install-git-hooks.mjs` before committing. Never use `--no-verify`, never force push, never merge into `dev`.
- Merge only with green checks and the owner's yes.
- If main is red, nobody merges until it is green again. An e2e test that turns red on main without a code cause goes
  into `NIGHTLY_E2E` (`scripts/ci-select-backend-tests.py`) the same day and gets its own fix PR.

## Checks

- Run only the affected builds and tests.
- Run `scripts/check.sh` before every push; push only when it is green.
