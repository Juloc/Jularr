# Jularr agent rules

Jularr is a self-hosted media platform. Build, test, migration and release commands and the few code and UX rules: [Development](docs/DEVELOPMENT.md).
Find code with `rg`; the code is the reference.

## Owner

- Open product and UX questions are the owner's decision: ask briefly instead of guessing. Bugs and clearly scoped work need no question.
- A chief chat plans and reviews; build agents build from its plan (the owner's rule).

## Build it right the first time

The owner's fixed rule. Clean comes before quick; there is no "repair it later".

- Before the first line: where does this belong? What more than one page could use, or what a part of `base/` lacks, is built in the base repository
  (on a branch there), lifted, and only then used here. Waiting for the lift is fine, a stopgap in Jularr is not.
- Never lay a repair over something: no CSS that restyles a part of base, no `!important`, no rule that takes back another one, no script that corrects
  what the server or the CSS should do, no copy of a part under another name. Change the cause where it stands and delete what it replaces.
- One thing is one element with one goal. Text is text, not a second link.
- `python3 base/tools/kit-override.py` is red for every rule that restyles base and is not on `scripts/kit-overrides.txt`. The list only shrinks; never add a line.
- Look for faults yourself before the owner does: every state, hover, open and closed, long texts, all widths. What the owner has to report is your miss.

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

## Speed: seconds, not hours

- A change is seen running within minutes: build only the project you changed, start it with made-up data, look at it at 390, 900 and 1440 px, light and dark, and press what you changed. Nobody waits for tests to look at a page.
- While you work, run only the tests of what you changed. The long runs (all backend tests, browser walks) belong to GitHub and the night; go on with the next piece meanwhile.
- **Looks, words and handling** go into `dev` when the build and the tests of what changed are green. **Data, database, sign-in, rights, downloads and deletion** go in only when the full run is green.
- One piece at a time, small, finished: a real page with made-up data instead of a drawing first. What is broken is taken back, a small flaw is fixed in the next round.
- No test for its own sake: a test protects data, sign-in, rights or a rule that is easy to break. One that fails now and then without a cause in the code goes to `NIGHTLY_E2E` the same day.
- Before you say "done": name the three weakest points of what you built and fix them.

## Checks

- Before a push: the build and the tests of what you changed, plus `node scripts/verify-repository-hygiene.mjs` and `python3 base/tools/kit-override.py`.
- The full run is on GitHub, not on the machine: a PR to `dev` with the label `ci/full`. It has to be green before the merge for data, database, sign-in, rights, downloads, deletion and a new version of `base/`; for the rest it may finish after the merge, and what it finds is fixed first.
  `scripts/check.sh` stays for a check without GitHub.
