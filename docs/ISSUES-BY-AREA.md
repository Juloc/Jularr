# Open issues by step of the move onto base

Each open issue is sorted into the step of [BASE-MIGRATION.md](BASE-MIGRATION.md) where it gets handled (state of 2026-12-11, 106 open issues).
Counts: Stage 0 1; Stage 1 4; Stage 2a 6; Stage 2b 23; Stage 2c 10; Stage 2d 3; Stage 2e 8; Stage 2f 14; Stage 3 3; Not tied to the move 34; Maybe done or stale 8.
Rule: a step fixes its small issues and bugs in the same branch; features and epics are listed in the step's plan, with a reason if they are not done. "Maybe done or stale" issues are also listed in their step; check them first.

## Stage 0: base inside Jularr

| # | Title | Kind | Why here |
|---|---|---|---|
| #1456 | Dependency and container security checks in CI | small | CI is set up for the new host in this stage |

## Stage 1: sign-in and desk through base

| # | Title | Kind | Why here |
|---|---|---|---|
| #911 | Plex sign-in, account auto-provisioning, linking existing accounts | feature | sign-in and account linking move to base (password, passkeys, JulOS) |
| #1200 | Repair Plex PIN/OAuth connection | bug | Plex sign-in is part of the new sign-in |
| #926 | Canonical account and profile identity/session API for native clients | feature | accounts get new ids; the TV/phone apps must keep working |
| #1202 | Owner account and instance toggles in setup | small | owner account is created through base sign-in |

## Stage 2a: account and settings

| # | Title | Kind | Why here |
|---|---|---|---|
| #922 | Optional per-user Manual Adding permission | later | per-user permission on the account pages |
| #1329 | LibraryRoot access grants for accounts and profiles | feature | grants are edited per account and profile |
| #835 | Notification target model and channel preferences | feature | channel preferences live in user settings |
| #836 | Notification inbox semantics | feature | inbox is a user page |
| #837 | Notification delivery scheduler, Push/E-Mail, quiet hours | feature | quiet hours and digest are settings |
| #838 | Notification attention surfaces: bell, toast, live updates | feature | bell and toast sit in the new shell |

## Stage 2b: admin

| # | Title | Kind | Why here |
|---|---|---|---|
| #1988 | Wave 2 and open backlog after v0.2.57 | epic | performance plan; the Performance page moves here and is the check for every step |
| #1843 | Admin Media: more Sonarr elements (owner decision open) | feature | admin media pages |
| #1555 | Real connection test per metadata provider | small | Admin Providers page |
| #1344 | Management page: open items after #1321 | feature | Admin Works page |
| #1618 | Naming: file metadata before import, consistent rename | feature | media management settings page |
| #1619 | Media management: import options per media type | feature | media management settings page |
| #1620 | Media management: folders, Linux rights, recycle bin | feature | media management settings page |
| #1621 | Media management: analyse, rescan, propers/repacks | feature | media management settings page |
| #1599 | Shared download folder structure and file view | feature | downloads admin page |
| #1203 | Storage setup: mounts, dialog browser, root check | small | setup / admin storage page |
| #1199 | Finish setup reachable from every sub tab | small | setup wizard page |
| #1204 | Servarr takeover with naming and folders, unify UI | feature | setup / admin import page |
| #876 | Global instance branding (name, logo, hue) | feature | appearance admin page and the Kit tokens |
| #879 | Configurable Discovery cache and retention | later | admin settings page |
| #859 | Admin PostgreSQL performance diagnostics | later | new admin page |
| #860 | Application performance telemetry | later | extends the Performance page |
| #853 | Incident and error diagnostics | feature | admin errors page |
| #1190 | Recyclarr/TRaSH-Guides templates as profiles | later | admin profiles page |
| #865 | Automatic release selection policy and tiers | epic | profiles admin pages |
| #1744 | Profile follow-ups after #1711 | later | owner: build nothing further now |
| #1047 | Tautulli-level activity monitoring and statistics | later | admin statistics pages |
| #638 | AI access policies and Admin AI control center | later | admin AI page |
| #396 | Unify Wanted/Monitoring, replace the Arr apps and Seerr | epic | wanted and monitoring admin pages |

## Stage 2c: browsing (Discover, Library, Details, Search)

| # | Title | Kind | Why here |
|---|---|---|---|
| #1254 | Home hero: 8 random titles, continue row | small | Discover page |
| #1253 | Real trending/new/upcoming feeds for music and games | feature | Discover page |
| #1206 | Books discover and media type filter | later | Discover page |
| #1205 | Request button instant by default, advanced in dropdown | small | Details page |
| #1248 | Calendar month view and release-event semantics | later | Calendar page |
| #1247 | Person/Creator detail and role-aware credits | later | Details page |
| #886 | Open in Plex/Jellyfin or streaming service from Details | later | Details page |
| #878 | Books: region-capable discovery provider, pageable search | later | Search page |
| #1022 | Music / Lidarr parity | epic | music Library and Details pages |
| #440 | Audiobooks as first-class media type | epic | Library and Details pages |

## Stage 2d: player

| # | Title | Kind | Why here |
|---|---|---|---|
| #889 | Idle preparation of reusable streaming renditions | later | player start path |
| #1042 | Karaoke V1: UltraStar, microphone scoring, duet | epic | new player page |
| #856 | Jularr Connect: device targets, remote control, DLNA | epic | web player page and remote bar |

## Stage 2e: reader

| # | Title | Kind | Why here |
|---|---|---|---|
| #1334 | Smart PDF phase 3: hard layouts, scan repair | later | reader page |
| #1333 | Smart PDF phase 2: OCR, simple hybrid reader | later | reader page |
| #846 | Manga smart text layer: panels, OCR, TTS | epic | reader page |
| #845 | Universal reading inputs for the unified reader | epic | reader page |
| #834 | Live translation streamed into the unified reader | later | reader page |
| #985 | Universal book translation pipeline | epic | reader page controls |
| #1299 | Speech: model catalog, profile preferences, neural voices | feature | reader and profile settings |
| #1676 | Smart Book for scanned books | epic | reader page |

## Stage 2f: games

| # | Title | Kind | Why here |
|---|---|---|---|
| #725 | Isolated Games module plan | epic | games pages as a whole |
| #771 | Browser retro gaming with EmulatorJS + DOS | epic | emulator page keeps the Vite build (open question) |
| #776 | Plan AI retro remastering | later | games pages |
| #777 | Plan AI help for Games imports and metadata | later | games pages |
| #778 | Games metadata providers and ROM identification | feature | games pages |
| #799 | Games completed-download import and placement | feature | games pages |
| #800 | Games runtime registry and LaunchPlan | feature | games pages |
| #801 | Games BIOS and firmware handling | feature | games pages |
| #802 | Per-profile Games saves and play history | feature | games pages |
| #803 | Games application API, read models, admin commands | feature | games pages |
| #804 | Games consumer and Admin UI integration | feature | games pages |
| #851 | Games: device-local offline/install support | later | games pages |
| #862 | Games: reconcile offline saves across devices | later | games pages |
| #1331 | Elden Ring guide and progress plan | later | games pages |

## Stage 3: the old host goes

| # | Title | Kind | Why here |
|---|---|---|---|
| #1298 | Native app contract: library, watchlist, playback, progress | feature | moves to an ApiDoor in Jularr.Web |
| #1508 | Android TV + phone remote control with secure pairing | feature | device pairing and bearer tokens are a base gap |
| #647 | Test Inter as UI font | later | font is decided once, in the Kit, when all pages are on it |

## Not tied to the move

Backend, integrations, native apps and infra work that the move does not touch.

| # | Title | Kind | Why here |
|---|---|---|---|
| #1901 | Nyaa RSS feed and anime search | feature | indexer integration, backend |
| #1625 | Direct downloads: HTTP range resume and integrity | feature | download resume, backend |
| #1624 | Anna: source download fallback and diagnostics | feature | Anna source download, integration |
| #1600 | Release gate: download integration on real NAS and clients | later | release gate on real NAS and download clients |
| #1505 | Android TV: online subtitle providers | feature | Android TV app |
| #1504 | Android TV: chronological watch history API and view | feature | Android TV app and V1 API |
| #1482 | TranslateGemma: mobile local inference | later | mobile inference |
| #1480 | TranslateGemma: chapter QA, Book Bible, glossary | later | translation QA, AI |
| #1451 | Audit 22.10.2026: all findings, discuss with owner | epic | audit, discussed with the owner first |
| #1450 | Anna's Archive: full end-to-end and security audit | epic | Anna's Archive audit, integration |
| #1449 | Module operation end to end (Arr-only, MediaServer-only) | epic | module operation end to end, backend |
| #1448 | Light novel sources, crawler reuse | epic | light novel sources, crawler |
| #1391 | AniList: optional browser fallback for GraphQL | small | AniList client fallback, integration |
| #1390 | AniList: cache-first request router and rate limit | small | AniList request router, integration |
| #1349 | TV search: search word suggestions | small | TV app search suggestions |
| #1297 | Android clients in CI, shared player tokens | feature | Android CI and design tokens |
| #1296 | One offline download contract for all media types | epic | offline download contract, backend and apps |
| #1295 | Learning: deferred by the owner | later | learning, deferred by the owner |
| #1217 | Radarr/Sonarr naming token parity | feature | naming tokens, backend |
| #906 | Android TV: mockup parity | feature | Android TV mockup parity |
| #894 | Android TV player: remote-first controls | feature | Android TV player |
| #887 | WAN upload budget and fair streaming | feature | streaming budget, backend |
| #881 | Managed optional runtimes (TranslateGemma) | later | optional runtimes, AI |
| #861 | Device-local offline package lifecycle | later | offline package lifecycle, device-local |
| #858 | Persisted statistics tables and read projections | feature | statistics tables, backend |
| #857 | Resource governor and performance budgets | later | resource governor, backend |
| #854 | Optional native iOS/iPadOS shell | later | native iOS shell |
| #848 | Local inference foundation | later | local inference, AI |
| #840 | Offline actions in consumer detail surfaces | later | offline actions in consumer surfaces |
| #839 | True offline cold start, local reader repository | later | offline cold start, device-local |
| #820 | Localized work metadata and artwork | later | localized metadata, backend |
| #609 | On-device TTS for iOS | later | iOS TTS, native |
| #1643 | Import the owner's 308-book list | feature | book import list, backend |
| #69 | Android + Android TV clients | epic | Android clients |

## Maybe done or stale

These stay in their step above; check them before building.

| # | Topic | What was found |
|---|---|---|
| #1247 | Person/Creator detail | ReadPersonV1 and Pages/User/Person exist; issue itself says it is a gap check |
| #1248 | Calendar month view | Pages/User/Calendar exists; issue itself says it is a gap check |
| #876 | Instance branding | commits for appearance page, logo and hue (#876) are in git log; check what remains |
| #1344 | Management page open items | several slices landed (#1347, #1348, #1350); items need the owner's decision |
| #911 | Plex-first sign-in | docs commits only; code state unclear, verify before Stage 1 |
| #1199 | Finish setup button | button exists, only placement was wrong; may be fixed with the wizard |
| #1988 | Wave 2 after v0.2.57 | plan of 2026-11-11, a month old; measure again before using |
| #1744 | Profile follow-ups | owner said build nothing further; parked |
