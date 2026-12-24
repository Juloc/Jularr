# Games

Plan for games on today's `dev` (2026-12-22). It replaces the order of work in issues #725, #771 and #799 to #804, which are older than the code.
The state below was read from the code, not from running it.

## What is there

| Part | State |
| --- | --- |
| Playing | 17 cartridge systems (NES, SNES, N64, GB, GBC, GBA, DS, Virtual Boy, Mega Drive, Master System, Game Gear, Atari 2600, Lynx, PC Engine, Neo Geo Pocket, WonderSwan, WonderSwan Color) run in the browser with EmulatorJS 4.2.3, served by Jularr itself. On-screen buttons on a touch device; gamepads through EmulatorJS. |
| Saves | Save memory and one save state per person and file, on the server. A file without its game keeps its saves in the browser. |
| Play time | Added up per game; shown on the play screen and in the statistics. |
| Library | A scan hashes ROMs (also a single one inside a `.zip`), names them by the libretro No-Intro lists, and makes a game of a file no game fits. |
| Games from IGDB | Search, details, cover, platforms, people. Lists: Popular, New, Top, Upcoming, Retro. Needs a Twitch application's id and secret. |
| Getting games | Request per platform, search, judging by title and platform, download, import below the platform's folder. |
| Pages on base | `/games/files` (a table; "Play" of a game's file opens `/play`, of a file without a game the old host) and the play screen `/play`, also for a phone. Discover, library and details exist on the old host only. |
| Missing for a player | "Continue" never shows a game, no page marks one as finished or shows the versions (see "Versions, state address and finished"), no download of a game the browser cannot play, nothing offline, nothing in the TV app. |
| Missing for the admin | Platform when assigning a file, BIOS files, patches. |

## Traps to repair first

1. **Saves mix between people.** Every person in one browser shares EmulatorJS's save folder. A person who starts a game for the first time goes on with the save of whoever played before, and it is stored as their own.
2. **Saves vanish with the file.** Repaired (B2): a save is kept when its file, asset, game or library folder goes, and is found again when the same ROM comes back (see Model).
3. **The last save wins.** Repaired on the server (B3): a write names the revision it was made from, an older one is kept beside the current save, and earlier versions stay. The old player sends no revision, so its writes still become current; the new play page has to send it and ask the person.
4. **A wrong platform sticks.** After a file is taken off a game, the next one gets the old platform, so the wrong emulator starts.
5. **Repaired (A1).** A game download that needs a person is settled by hand, and a PC game made of installer files (`setup.exe` with `.bin`, `.iso`) or a loose Mega Drive `.md` is placed by itself. What the main file may be depends on the wanted platform, so a `README.md` or a tool's `.exe` never becomes a game elsewhere. A library scan keeps the file a game holds, and a rename leaves installers alone. By hand a game is only its own waiting download; the chosen files and what lies in their common folder are one release.
6. **Repaired (A2).** Sets of files fell apart: of two discs only the larger became the game; of `.cue` and `.bin` only the `.cue` was known, and deleting it left the rest on the disk.
7. **Repaired (A3).** Games named by their file stayed bare: no cover, year or description, no request, because nobody looked them up at IGDB afterwards.
8. **Repaired (A4).** One platform blocked the others: whoever had the SNES version could not request the one for the Switch. A platform is open for a person while no file of it is here and the person has no running request for it.
9. **Upgrades pile up.** A better file never replaces the old one, and the saves stay with the old file.

## Model

- **Game:** the work, as today. **Release:** the work's version with its platform. Region, languages and revision are read from the verified name, else from the file name, and not stored, so two files of one game can be told apart.
- **File set:** a release has one or more files in order (disc 1, disc 2; `.cue` with its `.bin`). It is started, moved, renamed and deleted as one.
- **Save:** belongs to person, game, platform and ROM (hash, else file name), no longer to the file's asset. The asset is only the current link and may go; a file that comes back finds its saves again: the save linked to the asset, else one of the same platform and hash, else one of the same platform and file name where a hash is unknown, the game is the same or gone, and the save's own file is gone. The person's saves of one ROM are one set of entries:
  - Save memory: one current entry with a revision, and the newest 10 earlier versions. An overwrite keeps the replaced content when the newest kept version is older than 10 minutes. A write that names an older revision leaves the current one and is kept as a version; the person can make any version current, and the replaced one is kept.
  - Save states: one automatic state that is replaced, and up to 30 others with name and picture (PNG, at most 512 KiB), which only the person removes.
- **Play session:** person, release, start and length. "Continue", "recently played" and the statistics per period come from it. Finished is set by the person.
- **System:** the one list `GameRomMatching.Systems` says name, file types, emulator and, later, needed BIOS files. No separate runtime registry (#800): there is one runtime, and a second one would be the time to add it.
- **BIOS files:** given by the admin, checked by hash, kept outside the libraries. Jularr never searches or downloads them.

## Slices

Each is a branch from `dev`, under about 500 changed lines, with tests. B = backend, A = admin and getting, W = web on base.

| | Slice | Page |
| --- | --- | --- |
| B1 | Saves per person in a shared browser (trap 1) | no |
| B2 | Built: saves hang on person, game, platform and ROM and survive the file (trap 2) | no |
| B3 | Built: earlier versions of a save, and no silent overwrite by an older one (trap 3; the server half of #862) | no |
| B4 | The platform follows the file; a renamed ROM is known again by its hash (trap 4). Built: region, languages and revision per version, read from the name (`ReadGameVersionsV1`) | no |
| A1 | Done: import by hand for games, with platform; `.exe` installers and Mega Drive files are placed (trap 5). The import page still chooses every file of a game and imports them one by one; it should choose only the proposed main file (A4 or W4) | no |
| A2 | Built: file sets: discs, `.cue` with `.bin`, `.m3u` (trap 6, see "File sets") | no |
| A3 | Built: games named by their file are looked up at IGDB (trap 7, see "Lookup of file-named games"); the page for the proposals waits for the owner | no |
| A4 | Request another platform: built (trap 8). An upgrade replaces the old file of the same platform and keeps the saves (trap 9): waits for the owner | button on an existing page |
| B5 | Built: finished (no button on a page yet), play sessions and the games played last (see "Play sessions"). Statistics per period wait for the statistics page of the redesign | rows on existing pages |
| B6 | Built: faster start: ROM and emulator are kept by the browser and checked by their mark instead of loaded again (see below) | no |
| W1 | Play screen on base: `/emulator` on the new host with its own security rule; full screen, gamepad, touch, save states with picture and time | yes |
| W2 | Games start: continue, systems, lists, filter by system | yes |
| W3 | A game on `/title/{id}` (its look is open, see "Versions, state address and finished"): versions with region, saves, play time, finished; "Download" for a game the browser cannot play | yes |
| W4 | Admin: assign a file with its platform, BIOS files | admin |
| L1 | PlayStation 1 and other disc systems (needs A2, W4 and a test on real devices) | small |
| L2 | A real trending list and "within 30 days" from IGDB (#1253) | list names |
| later | DOS games, offline play (#851, #1296), TV with gamepad, translation patches and ROM hacks (#771), AI help (#776, #777), Elden Ring guide (#1331) | yes |

Order: B1 to B4, then A1 and A3, then B5 and B6 with W1. What comes after that is the owner's choice (see "Open"). W slices start only after his yes to the pictures.
A1 changes `ImportPlacementLogic.cs`, which the music and audiobook chat changes too: agree on it first.

## The issues against the code

| Issue | State |
| --- | --- |
| #725, #799, #803, #804 | Goal reached another way (one work model, the shared import and services); what is left is A1, A2, W2, W3. |
| #771 | Built for cartridge systems; open: disc systems, DOS, patches. |
| #778 | Built (hash lists, IGDB and the lookup of A3). |
| #800 | Not needed as a part of its own, see Model. |
| #801 | Not built: W4. |
| #802 | Built in a first form; open: B1 to B3, B5. |
| #851, #862, #1296 | Not built, except that B3 lays the ground for #862. |
| #1253 | Popular, New, Top, Upcoming and Retro exist for games; a real trending list is missing (L2). |
| #776, #777, #1331 | Not built; later. |

## Versions, state address and finished

Built without a page of their own:

- `ReadGameVersionsV1` (`GET /api/v1/games/works/{workId}/versions`, permission `profile.playback`): each present file of a game the profile sees, up to 50, with its platform's name, the emulator (none when the browser cannot play it; a file without a platform goes by its extension), regions, languages, revision, the profile's save set that fits it and the game's play time. A hidden game gives an empty list.
- Region, languages and revision are read from the verified dump's name, else from the file name (`GameRomName`). Nothing is stored.
- `/play/{id}?state={entry}` loads this save state after the start, once. Only one of the person's own states of this game counts; anything else starts the game as usual. "Zurück" of the play page leads to `/title/{workId}`.
- Finished is the title's progress mark (`IsCompleted`), set and taken away by the progress service. It lives on the row of the play time, which stays.

Open (2026-12-23): how a game looks on `/title/{id}`, the shared title page of the redesign or the pictures of 2026-12-22 (PR 2348). The owner wants to see both first; until then no page is built.

## Play sessions and games played last (B5)

Built without a page of their own:

- Each play time report goes into `MediaProgress` as before and, in the same transaction, into `GamePlaySessions`: the profile's newest session of that file goes on while its last report is at most 15 minutes old, else a new one begins. A session stays when its file goes. Play time from before has no sessions.
- `ReadRecentGamesV1` (`GET /api/v1/games/recent?unfinished=&limit=`, at most 50, permission `profile.playback`): the games the profile played, newest first, with play time, last play, finished, the file to go on with (the last session's, else the one with the newest save, else the first one the browser plays) and the newest save state of that file's save set. Games without such a file, and games the profile does not see or hides, are left out; `unfinished=true` also leaves out finished games and those taken out of the continue rows, until they are played again.
- `ReadGameSessionsV1` (`GET /api/v1/games/works/{workId}/sessions`, paged): the profile's own sessions of one game.

## Lookup of file-named games (A3)

The job `metadataFill` asks IGDB for three games a pass (`MatchGamesV1`): games in the library without an IGDB entry whose title nobody edited.

- **Clear hit** (`GameMatching`): the only candidate on one of the game's platforms with its name, else with its title as an alternative name. Accents and "&" do not set names apart. A game without a known platform takes none by itself.
- An entry no game holds: the game takes it as with the admin's match. An entry another game holds: that game takes the files with their platform, the saves, play time and finished marks, lists and requests, and the file-named game goes. With something that cannot move (facts set by hand, a franchise set by hand) it waits for a person.
- No clear hit: up to five proposals wait (`GET /api/v1/admin/games/matches`, decided with `POST /api/v1/admin/games/matches/{workId}`: an IGDB id or "none"). Nothing to propose is asked again after 30 days. IGDB not set up or not reachable marks nothing.
- No page shows the proposals yet; it waits for the owner.

## File sets (A2)

One rule (`GameFileSet`): an `.m3u` with its discs; a `.cue` or `.gdi` with the tracks it names (only its folder and below; without its text those named like it); discs whose names differ only in "(Disc 1)", "(Disk 2)", "(CD 3)", "(Disc A)" or "Disc 1 of 2". Cartridge files never form a set by name. What is unclear is no set.

- The set's start (`.m3u`, else disc one) is the game. `StoredFiles.PartNumber` orders it: the start 1, discs 2, 3, ..., tracks none. Everything that needs one file of a game takes a present one, then by that order.
- The scan takes `.bin`, `.img`, `.raw`, `.wav`, `.m3u` and `.gdi` in only as part of a set. A set without a game counts as one unassigned file (its start); the others carry a part number above 1 and the lists of unassigned files leave them out. A set with one asset takes its unassigned files; two assets are never merged.
- Assigning a file by hand queues a scan of its library, which gives the rest to the same game. Taking one file off takes all files of its asset off.
- Deleting a game's file deletes all of its asset; once one cannot be moved, the others not yet moved stay. A waiting set without a game is deleted file by file.
- Renaming keeps the names, as before: a folder with several files, and a library with a `.cue` or `.m3u`, are left alone.

## The play screen (W1)

The look is the one of the approved pictures (outside the repository, notes folder `games-play-screen`). Wide: the menu stays, the game large in the middle, one bar below it (pause, save, faster, sound, full screen), at the right the game, its saves with picture and time, and the controls with the connected gamepad. Phone: upright the picture on top and the buttons below, sideways the buttons left and right; "Pause" opens a sheet with go on, saves, save, sound, button size, start over, end.

The emulator runs in a frame of its own that holds nothing else, sandboxed without the origin (`sandbox="allow-scripts allow-pointer-lock"`, and the same as `sandbox` in the frame's own policy, so opening its address directly is no way around it). Tried on 2026-12-22 with EmulatorJS 4.2.3, the core mgba and a homebrew ROM in headless Chromium: the game runs, sound runs, a save state comes out, save memory goes out to the page and back in, eight gamepad places and full screen are allowed; the frame reads neither the cookie nor the page nor the app's answers. Not tried: the other cores, Firefox, Safari, a real gamepad, a real phone.

What the frame needs:

- Its own policy only on its own answer: `script-src 'self' blob: 'wasm-unsafe-eval' 'unsafe-eval'` (the core stops without `unsafe-eval`), `worker-src blob:`, `connect-src 'self' blob: data:`, `style-src 'self' 'unsafe-inline'`, `frame-ancestors 'self'` and whoever base lets frame the page (the hub). No page of Jularr gets any of this. If base cannot give one answer its own policy, base gets that part.
- `Access-Control-Allow-Origin: *` on the files under `/emulator` (public files, nothing personal), because the frame has no origin.
- `allow="gamepad; fullscreen; autoplay; screen-wake-lock"` for the frame, `EJS_disableDatabases`, `EJS_disableLocalStorage`, and `localStorage` taken off `window` before the loader runs (reading it throws there).
- The page fetches the ROM and the save and hands them over by message; it takes a message only from its own frame and checks kind and size, because what comes back is foreign data. Nothing of a person stays in the browser, so the parking of saves in the old player goes with the old page. A save the server did not take must be kept by the page, under the person's id, until it is taken.

| | Slice | Page |
| --- | --- | --- |
| P1 | Built: saves hang on person, game, platform and ROM (B2) | no |
| P2 | Built: several save states with name, picture and time, one automatic; earlier versions of the save memory; no silent overwrite (B3) | no |
| P3 | `/emulator` and the frame on the new host, tried with generated test ROMs (built, see below) | no |
| P4 | Built: the play page, wide: picture, bar, saves, full screen (see below) | yes, approved |
| P5 | The play page on a phone: own buttons per system, sideways, the pause sheet | yes, approved |
| P6 | Built: controls: connected gamepad, keys and gamepad buttons changed, button size (see below) | yes, approved |

P3 as built: the new host serves `/emulator/**` (the old host's built folder, or the folder of the setting `JULARR_EMULATOR`), `/game-frame` with its script `/game-frame.js`, and the page's module `Assets/game-frame-host.js` (`createGameFrame`). No page uses them yet. The messages, each with a `kind`:

- page to frame: `start` (ROM bytes, file name, core, language, save memory, volume), `pause`, `resume`, `save-state`, `load-state`, `restore-memory`, `volume`, `fast-forward`, `button-down`, `button-up`, `end`;
- frame to page: `ready`, `started`, `memory` (the changed save memory), `state` (bytes and a small PNG), `paused` (after `end` with `ended`, once the last memory is out), `input` (a key or a finger reached the frame), `error` (a short code).

The page takes a message only from its own frame and drops save memory over 16 MiB, states over 32 MiB (it packs them before they are stored) and pictures over 512 KiB.

P4 as built: `/play/{mediaAssetId}` in `Jularr.Web` (`Pages/GamePlayPage.cs`, `Pages/GamePlayView.cs`, `Assets/game-play.js`, `game-play-logic.js`, `game-play.css`), for every signed-in person who may see the game. It reads and writes through the doors under `/play/{id}/` (`Game/GamePlayDoors.cs`): ROM, save memory with its revision, states, pictures, names, restore, play time; raw bytes, writes with base's form token. States are stored gzip-packed, so the old player cannot load them. The save memory is kept in this browser before each upload and sent again before the next start when the server did not take it. An automatic state is stored when the person leaves after more than a minute; a browser that closes the page at once may not get that far. Keys are the emulator's defaults (changing them is P6). Save memory is kept for the DS too: with a generated card ROM the DS core (melonds) gave its EEPROM to the page and read it back at the next start (headless Chromium). The frame now gives the keyboard to the emulator at start and whenever it gets the focus (before, keys went nowhere until a click), and no longer reports an untouched save memory.

P5 built: on a phone or tablet the game fills the window without the app's bars (upright the buttons below the picture, sideways at its sides; `game-play.css`, the hiding of base's bars there is a stopgap until base has a switch for it). P5, the pause sheet: the round button at the top opens it: go on, the newest two save states with load, save, all states (rename, delete, earlier versions, the same server-written list as on a computer), sound, button size, start over (asks, keeps the automatic state first), end. A hidden page opens it too. The size of the touch buttons (P6): "Tasten" in the sheet opens a small sheet with Klein, Mittel (the start) and Groß; the buttons behind it change at once, and every target stays at least 44 px. The size belongs to this device: kept in the browser per person. With a gamepad connected the sheet leads to the dialog of the gamepad buttons. P5, the touch buttons: on a device whose main pointer is a finger (`(pointer: coarse)`) the page draws each system's own buttons (`Assets/game-pad-logic.js`, `game-touch.js`) and sends them to the frame. A connected gamepad or a key puts them away, a touch brings them back (the frame reports both, it has the focus). Not on the pad yet: the C buttons of the Nintendo 64 (its cross is the stick), the second cross of the Virtual Boy and of the WonderSwan.

P6, the keys and gamepad buttons (built): "Tasten ändern" in the controls card opens a dialog with a row per button of the system and a column for the keyboard and, with a gamepad connected, one for it. A field waits for the next key or gamepad input; one that is used already changes places with the old one; Escape, the F keys, Tab and the Windows and Cmd keys are refused. It applies to the running game at once (message `controls` to the frame) and is stored per profile and emulator system, not per game: table `GameControls`, only what differs from the emulator's default, `Reset` removes the row. Doors `/play/{id}/controls` (read, write, delete). What binds what by default is a copy of the emulator's table in `Assets/game-controls-logic.js`, checked against `emulator.js` by `Tools/emulator-controls.test.mjs` of the old host, whose build brings that file. Punctuation keys are named as on a US keyboard.

B6 built: the second start of a game loads neither the ROM nor the emulator again. The ROM door answers `private, no-cache` with a strong mark (the file's id, size and time of last change on the disk) and 304 for the same mark, after the checks of right, visibility and module; every other answer of the doors stays `no-store`. The frame has no origin, so the browser keeps nothing it loads: it asks the page by message (`file`) for `loader.js`, `emulator.min.js`, the language file and what the emulator downloads itself (core, core report, unpackers), and the page answers only for a plain path below `/emulator/data/` up to 32 MiB; without an answer the frame loads the file itself. The style sheet stays loaded by the frame, its policy takes no blob address for it (about 9 KB each start). The emulator's progress percentage is not shown for files the page hands over. Measured with headless Chromium on the machine itself (a made-up 4 MiB ROM, mGBA): second start 5,544 KB before and 13 KB after, also after a browser restart; time from opening to `started` about 1.7 s either way locally, so the gain shows over a real network. Not tried: Firefox, Safari, a real phone.

"Play" of a game's file in `/games/files` leads to the new page. The old host's page stays for its own links and for files without a game; it goes with the old host's games pages.

## Decisions

- 2026-12-22, the owner: retro games in the browser matter most. PC games and newer consoles come after them.
- 2026-12-22, the owner: the play screen looks like the pictures of that day and is built first; the games pages (W2, W3) come after it, with pictures of their own.

## Open (the owner's choice)

- Known and accepted: signing out clears a save the browser still keeps unsent (the sign-out clears the site's storage).
- Known and accepted: the old player cannot load packed states; nothing leads to the new page until the old one goes.
- The look of the games start and the details page of a game (pictures first).
- After them: PlayStation 1 with BIOS files, or something else.
