# State and hand-over

The one page to start from, true on 31 Dec 2026, 03:20. History is in git and the GitHub releases. What is open and concerns security is not listed here (this repository is public); the owner's work computer has that list.

## What runs

- Released: server `0.2.98` (30 Dec, no migration), after `0.2.97` (migrations 0106 to 0122), and the TV app `tv-v0.5.0`. A tag `vX.Y.Z` on `main` builds the image and the release and brings it up by itself: **only with the owner's own yes, after a backup**.
- `dev` is far ahead of the release: base 2.0.1-dev.191 (JulOS opens an app in its desk with several kept accounts only from 188 on), the six functions of the old pages (remove from "Continue", more filters in Discover, related titles, AniList lists in the favorites, state and order of the own requests, search in the calendar), stored secrets that stay with their server, deleting that keeps track of every file, downloads that end clean, the settings page "Name and icon".
- The demo follows the branch `claude/lucid-babbage-790o4k` by itself: `git push origin origin/dev:refs/heads/claude/lucid-babbage-790o4k`. It has no internet, so the filters that ask a provider find nothing there. It shows `dev` of 31 Dec, 03:20.

## Goes on here, in this order

1. **PR 2495 `fix/books-subtitles-data`** (nine faults of books, subtitles and title data): built, the code was read once, nothing looked at in a browser. Merge when green.
2. **PR 2486 `web/old-user-pages`**: the old user pages go. The only branch with unfinished work.
   - Its last commit but one ("In work, not built") was never built: requests show the percent of a download and follow it without a reload, cards of books say their language, sign-up is no longer a switch among the functions. First build it and run `RequestsPageTests` and `MediaCardsTests`.
   - Browser tests still to move to the new pages: DiscoverLayout, DiscoverCatalog, HoverPreview, LibraryFilters, ListFilter, CoverSize, LayoutShift, PhoneTapTargets, ModeSwitch, DetailsTabs, AniList, FilmPath, MusicPath, Tracks, CastQueue (one walk must really cast through `/watch/{id}/queue`), HeaderSearch, Speech; check Profiles, GamePath, GameSaves, ContentAvailability, Failure, the reader walks and TimeZone in the next run. A test of a behaviour walks the new page and is never weakened; one that only looked at old markup goes.
   - `DevicePairingTests.TvShowsCode` is red because the owner has not decided (below).
   - It holds a real repair of the reader: a turn pressed while the pages were laid out was lost.
   - Then look at it (phone, about 900, wide, light and dark), merge, renew the demo, show the owner: notices per kind, paired devices, the page of a film series.
3. **Three old pages are left:** Details, Discover, Reader (only the PDF original views stay), each in a branch of its own; about 65 backend tests still read their markup. The old Settings page goes too, everything of it has a new home; `/settings` must go on leading to `/account`, the settings pages lead back to it.
4. The rest of the audit's faults (two packages: outside connections, small and double code), from the list that is not public.
5. Then with the owner: games and notifications (forms first), the open issues of the user pages, then the administration, page by page. Noted for it: on a phone "Save" of a source stands outside the picture.

## Open for the owner

- How a television's browser signs in: pairing by code leads to the sign-in page since the new pages. Proposal: sign in as everywhere; the page `/Devices/Link` goes. The TV app is not concerned.
- His word on the six functions, the page "Name and icon" (on a real iPhone too), the player, the reader and the music pages. Finished is what he calls perfect.
- One rule file: `CLAUDE.md` of one page in place of `AGENTS.md` (rule C-35).
- Dropping the old sign-in tables (`AccountPasswords`, `AccountPasskeys`, `AccountTotpFactors`, `AccountRecoveryCodes`, `AccountAuthChallenges`) destroys data: only with his yes and a backup that was restored once.
- Storage connections with a wake address are skipped by the storage check: intended?

## Good to know

- GitHub runs no tests for a draft pull request; the label `ci/full` starts everything. A push cancels the run before it.
- Work on base goes to its branch `jularr` and comes in with base's `scripts/sync-base.sh`; `base/` is never edited here.
- A walk that closes a window and opens another address waits for `!history.state?.baseStep` first: a window is a step of the history.
- `offen/job-requests-across-hosts` holds four commits of 22 Dec ("Run now" reaches a worker process on another machine); never merged, nobody looked at it since.
- `direct-download-resume` (issue 1625) is one commit on `offen/direct-download-resume`; what it needs is in `docs/plans/fix-S9-download-resume.md`.
- Issues are on GitHub, by area in `docs/ISSUES-BY-AREA.md`; the backlog is issue 1988. Never checked: a real phone, Firefox, Safari, casting in a browser, unpacking on the real server.
