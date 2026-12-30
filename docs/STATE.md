# State

One page, true today (30 Dec 2026). History is in git and the GitHub releases.

## What runs

- Released: server `0.2.98` (30 Dec, no migration: archives are looked into before they are unpacked, 7-Zip pinned) after `0.2.97` (29 Dec, migrations 0106 to 0122), and the TV app `tv-v0.5.0`.
- The image is `ghcr.io/juloc/jularr:latest`, with a PostgreSQL 18 of its own. A tag `vX.Y.Z` on `main` builds the image and the GitHub release. The release's last step, telling the server, may fail; then the version is brought up by hand.
- Chats work on `dev`, `main` is the last release (`AGENTS.md`).
- On `base` since 0.2.97: every user page except the program of the video player and the reader, which keep their Vite build. Sign-in, people and settings come from base; the plan and what is left are in `docs/BASE-MIGRATION.md`. Not in the JulOS store.

## In work

- The old user pages go on `dev`; the old administration pages go one by one, as soon as the new page can do everything.
- Six functions of the old pages come back on the new ones: remove from "Continue", the filters in Discover, related titles, AniList lists in the favorites, filter and order of requests, search in the calendar.
- Then games and notifications, with the owner; then the administration.

## Open

- The page where a television's browser is paired (`/Devices/Link`) stays old until the owner decides how such a browser signs in.
- The old sign-in tables and code (`AccountPasswords`, `AccountPasskeys`, `AccountTotpFactors`, `AccountRecoveryCodes`, `AccountAuthChallenges`) are still there. Dropping them destroys data: only with the owner's yes and a backup that was restored once.
- `direct-download-resume` (issue 1625) is one commit on the branch `offen/direct-download-resume`, kept until its step; what it still needs is in `docs/plans/fix-S9-download-resume.md`.
- Storage connections with a wake address are skipped by the storage check: intended?
- Issues are on GitHub, by area in `docs/ISSUES-BY-AREA.md`; the backlog is issue 1988.
