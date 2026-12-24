# Audiobooks and audio plays

Plan for issue #440 on today's `dev` (2026-12-21, base commit f526dc34f). The issue's list "already implemented" describes the old main line; none of its audiobook services exist on `dev`.

## What is there

| Part | State on `dev` |
| --- | --- |
| Library scan | A book library already takes `.mp3 .flac .m4a .m4b .ogg .opus .aac .wav .wv`. Every audio file is assigned on its own, as a further version of the book's plain edition; a file called "Chapter 3.mp3" even makes a chapter of the written book. |
| Probe | ffprobe reads duration, streams, language and up to 500 chapters of audio files too (`MediaChapters`). |
| Tags | `AudioTagReader` (TagLibSharp, already a package) reads title, disc, track and the embedded picture, for music only. |
| Editions | `WorkEditions` has language, format (`Audiobook` = 3) and publisher; `WorkPeople` can credit an edition; the role `Narrator` exists. Only the catalog fills them. |
| Progress | `MediaProgress` has one row per profile, work and unit. Reading a book and hearing it would share that row. |
| Playback | Sessions, direct play with ranges, HLS conversion and progress work for audio. One asset plays exactly one file (the one with the lowest id). |
| Web player | The old player plays music: bar that stays, chapters, speed, Media Session, one medium at a time. No sleep timer. `Jularr.Web` has no player yet. |
| Android | ExoPlayer with a `MediaSession`, speed and chapters. No service that keeps playing in the background, no audio screen, no sleep timer, on phone and TV. |
| Search, requests | Category 3000 for `AcquisitionKind.Audiobook`; `BookReleaseJudge` recognises an audiobook and refuses it. No request, no import of audio. |

Traps found: the library rename would call all parts `Title (2).mp3`, `Title (3).mp3` and lose their order; "keep only this version" would delete the other parts; a metadata refresh deletes every credit of a work, so also narrators read from files; an audio file makes a wanted e-book count as present (`WantedStateLogic` and others do not ask for the asset type).

## Who changes what now (2026-12-21)

- Redesign: `web/downloads-*` (PRs 2214, 2220) change `src/Jularr.Web/Pages/Download*.cs`, `Texts/de.txt`, `Texts/en.txt` and their tests. The user pages (`docs/plans/user-pages.md`) come next: library, details, home, discover.
- TV: PR 2219 (`tv/details`) changes `clients/android/app-tv` and `core-api`.
- Free for audio: database, `Jularr.Backend`, `Jularr.Integrations`, `Jularr.Workers` and `tests/Jularr.Backend.Tests`. Slices 1 to 6 stay in there. The texts of the two new formats go into the old front end's resources, which nobody changes.
- Slices 7 and later touch pages and apps. They start after the owner's yes to the pictures and after asking the redesign and TV chats.

## Model

An audiobook is an **edition of the book's work**, never a work of its own.

- **Edition:** format `Audiobook` (3, one reader or a few) or the new `AudioPlay` (5, divided roles), with language, publisher and year. `Name` tells two recordings of one language apart: the narrators of an audiobook, the publisher of an audio play.
- **People:** the narrators as `WorkPeople` of the edition, role `Narrator`; in an audio play `Credit` is the figure.
- **Asset:** one `MediaAssets` row (type Audio) is one whole audiobook, for the work or for one volume. All its files belong to it: `StoredFiles.PartNumber` (1, 2, 3 …) and `PartTitle`. One M4B is an audiobook with one part.
- **Chapters:** the chapters inside the files, moved by the length of the parts before; a part without chapters is one chapter with its title. Computed when read, never stored twice.
- **Progress:** a new table `ListeningProgress` per profile, edition and volume: position and length of the whole audiobook. Reading and listening keep their own place, and so do the German and the English recording. An audiobook heard to the end that later gets another part (Novel Studio adds chapters) is unfinished again and goes on there. A part is completed only as a part (the place moves to the next); a completed audiobook played again stays completed within its first and last minute. With a part of unknown length the whole length stays unknown and such a part counts as nothing.
- **Cover:** the picture in the first part, else a picture beside the parts, else the work's poster. It is kept in the existing cover cache, with its widths and its limits. A picture beside the parts is `cover`, `folder` or `front` (JPEG, PNG or WebP, up to 20 MB) in the parts' folder or the folder above its disc folders, never in the library folder itself and never through a link. Albums without a Cover Art Archive cover take it the same way; a stored album poster is not read again when the picture changes.

## Which files belong together

1. Files of one folder; the folders `CD 1`, `Disc 2`, `Teil 3` below it count as the same folder. A file directly in the library is on its own.
2. Within the folder the files with the same album tag; without albums, the files with the same volume number.
3. Order: disc and track tag when every file has one and none is double, else the natural order of the paths (2 before 10).
4. The book: a file a person placed (protected) keeps its work and volume, else the ids in the tags (ISBN, AniList), then a work already assigned to one of the files, then the title and author of the tags as the scan matches books today (known works first, then the catalog), then the folder's name. No single hit: the files stay unassigned for a person, as with books. A work found by ids or title is not taken when the tags name an author and no last name agrees with the work's.
5. A file assigned earlier as a plain edition is moved into its audiobook by the next scan; its work stays unless an id in the tags names another.
6. A folder is read again only when a file in it is new, changed or not yet part of an audiobook; a folder of more than 1000 audio files is left alone.
7. When the narrators, language, format or volume of a recording change, the listening places move with it (the newer one stays where both have one) and the emptied audio edition is removed.

## The contract with Novel Studio (and any other tool)

Layout: `<book library>/<book title>/<volume>/<file>`; the volume folder only for a book with volumes.

- **One M4B per volume** with chapters, or **one M4B per chapter** in the volume's folder, with the same album and rising track numbers. New chapters may be added later; the audiobook grows.
- Write under a name that does not end in an audio extension (`….partial`) and rename when done; the scan reads whatever has the right ending.

| Meaning | M4B/M4A | MP3 | Needed |
| --- | --- | --- | --- |
| Book title, with the volume ("Title, Band 3") | `©alb` | `TALB` | yes |
| Author | `aART`, else `©ART` | `TPE2`, else `TPE1` | yes |
| Chapter title (file per chapter) | `©nam` | `TIT2` | for files per chapter |
| Order | `trkn`, `disk` | `TRCK`, `TPOS` | for files per chapter |
| Chapters | chapter track | `CHAP` | for one file per volume |
| Audio play | `©gen` = `Hörspiel`, `Audio play`, `Audio drama` or `Radio play` | `TCON` | for an audio play |
| Narrators, separated by `;`, the figure in brackets: `Anna (Erzählerin); Ben (Kai)` | `©nrt`, else `©wrt` | `TXXX:NARRATOR`, else `TCOM` | wanted |
| Language | language of the audio stream, else `----:com.apple.iTunes:LANGUAGE` | `TLAN` | wanted |
| Publisher ("Novel Studio") | `----:com.apple.iTunes:PUBLISHER`, else `©pub` | `TPUB` | wanted |
| Year | `©day` | `TDRC` | wanted |
| Volume, when the title does not say it | `----:com.apple.iTunes:VOLUME` or `SERIES-PART` | `TXXX:VOLUME` or `SERIES-PART` | no |
| Surest match | `----:com.apple.iTunes:ISBN`, `ANILIST_ID` | `TXXX:ISBN`, `TXXX:ANILIST_ID` | wanted |
| Cover, JPEG or PNG | `covr` | `APIC` | wanted |

Codec: AAC-LC in M4B, which every browser, Android and the TV play without conversion. The index (`moov`) at the front (`-movflags +faststart`), so a phone starts at once.

## API

All under the modules `Library` and `Playback`, for the signed-in profile, with the visibility check of playback. Only audio files of books that are present count; anything else is 404 (the list of a book is then empty). Reading and changing need `profile.media.read`; playing needs `profile.playback`.

- `GET /api/v1/works/{workId}/audiobooks`: the recordings of a book: `mediaAssetId`, `format`, `title` (the recording's, else the book's), `editionName`, `languageCode`, `narrators` (name, figure), `publisher`, `releaseYear`, `volumeNumber`, `totalDurationMs` (null when a part's length is unknown), `partCount`, the own place (`positionMs`, `isCompleted`, `updatedAt`) and `coverUrl`. The started ones first, latest first, then by volume, language and name.
- `GET /api/v1/audiobooks/{mediaAssetId}`: `audiobook` (as above), `book` (id, title, authors, series), `parts` (number, title, offset, length), `chapters` over the whole length (number, title or null, start, length, part number; a part without chapters is one chapter with its title; at most 1000 parts and 5000 chapters) and `resume` (part number, position in it).
- `GET /api/v1/audiobooks/{mediaAssetId}/cover?w=250|500|1280`: the picture inside the first part, else the one beside the parts, kept in the cache of covers that are not of Works; without either the book's poster. A file without a readable picture is remembered until the file changes. `v` in `coverUrl` names the file, so browsers keep the picture inside it. A picture beside the parts, or the poster, is asked again every time (ETag, 304). Only this endpoint looks into the audiobook's folder, once a day at most per audiobook (kept in memory, renewed behind the answer), so lists never touch the storage and a changed picture shows a day later.
- `GET /api/v1/listening/continue?page=&pageSize=`: started and not completed (or grown since), latest first: asset, book, volume, edition name, current chapter, place, length, cover.
- `DELETE /api/v1/listening/continue/{mediaAssetId}`: takes it off until it is played again.
- `PUT /api/v1/audiobooks/{mediaAssetId}/progress` with `isCompleted`: true is heard, false starts over.
- `POST /api/v1/playback/assets/{mediaAssetId}/sessions` as today, with an optional `partNumber`; without one it starts the part the account is in. The position in the session is that of the part, as the file plays; the server keeps the place in the whole audiobook. So every existing player goes on at the right place without a change. Another part than the one the account is in starts at its beginning; the answer also names the part, the part count, the part's start and the whole length. Tracks, chapters, markers and fonts of the playback API are still those of the first part.

The overview (all `profile.media.read`, only what the profile's library shows, no storage access):

- `GET /api/v1/audiobooks?page=&pageSize=`: one entry per audiobook: `mediaAssetId`, `workId`, `title`, `volumeNumber`, `authors`, `narrators` (name, figure), `languageCode`, `kind` (audiobook or audio play), `seriesId`, `seriesName`, `seriesPosition`, `totalDurationMs`, `coverUrl`, `addedAt` and the own place (`positionMs`, `isCompleted`, `updatedAt`). Filters `kind`, `query` (title, author, narrator), `narratorId`, `seriesId`, `language`, `state` (new, started, finished; a finished one that grew is started). `sort`: added (newest first, the default), title, author, last heard.
- `GET /api/v1/audiobooks/narrators` and `/series` (paged, by name): `id`, `name`, `number`, `coverUrl`.

## Admin API

Module `Library`, permission `media.manual.update`. A recording is corrected whole, never part by part.

- `GET /api/v1/admin/works/{workId}/audiobooks`: every recording of a book: `mediaAssetId`, `kind` (null for files that are no audiobook yet), `narrators` (name, figure), `languageCode`, `volumeNumber`, `durationMs` (null when a part's length is unknown), `sizeBytes`, `quality`, `parts` (number, title, durationMs, storedFileId) and `missingPartNumbers` (only numbers below the highest one of the parts that are there).
- `PUT /api/v1/admin/audiobooks/{mediaAssetId}` with `workId`, `volumeNumber`, `kind`, `narrators` (name, figure) and `languageCode`: all files of the recording at once; what is left out is emptied. Listening places move along. The answer is `mediaAssetId`, which can be a new one. The recording is then protected: a scan saves later parts as it was set, not as the tags say, and no automatic import or upgrade replaces or deletes its files (only a replacement an admin confirms does). Each file gets a part number of its own: files that are there keep theirs first, a second one of a number or one without a number takes a free one behind the highest.

A book without an e-book and without a poster shows its audiobook's cover (the picture in the first file, else the one beside it), taken by the library scan; a poster wins.

## Following an audio play series

As built (data and API, no page; module `Library`; per profile). Following proposes; a proposed episode can be requested, and a switch per series requests new ones at once. Authors: see below; any page comes later.

- The source is MusicBrainz's "Release group series" (no new service, no key). Several series carry nearly the same name, so the person picks one from the search.
- `GET /api/v1/audiobooks/series-sources?query=` (`profile.requests.update`): `id` (MusicBrainz), `name`, `disambiguation`.
- `PUT` and `DELETE /api/v1/audiobooks/series-follows/{seriesId}` (`profile.requests.update`): PUT takes `loadsAtOnce` (off by default, also when followed again without it); a series not stored yet is read first (503 when MusicBrainz is away). Ending drops its proposals. `GET /series-follows?page=&pageSize=`: `seriesId`, `name`, `loadsAtOnce`, `followedAt`.
- The job `musicArtists` reads a followed series once a day, three per run, and proposes each entry that is out and dated on or after the day of following (month and year dates as for artists). Once per profile and episode. A failure keeps what was stored.
- `GET /api/v1/audiobooks/new-episodes?page=&pageSize=`: newest first: `id`, `seriesId`, `seriesName`, `number`, `title`, `firstReleaseDate`, `coverUrl` (`/new-episodes/{id}/cover?w=`), `proposedAt`, `isInLibrary` (a file of this release group is there), `isRequested` (the profile asked for its audiobook). `DELETE /new-episodes/{id}` puts one away.
- One notice per profile and run at base's bell, without episodes the library has, to the account that followed.
- `POST /api/v1/audiobooks/new-episodes/{id}/request` (`profile.requests.update`, modules `Library` and `Requests`): only the profile's own proposal that is not put away. Makes the episode's Work and an ordinary request for the audiobook alone, in the profile's language, with its limit and approval; a refusal leaves nothing behind. Answers `id` of the request; asked again it is the same one.
- With the switch on, the daily run requests each episode proposed from then on, as the account that switched it on, five per run and each once. A refused one stays a proposal and stops no other; the notice goes out as before.
- The episode's Work is a plain book with title, year, the release group as `musicbrainz` identity, the Cover Art Archive's cover address, and the series as franchise (place from a plain number). Such a book takes no details from MusicBrainz, and a release group that is a book is neither opened nor loaded as an album. One already held as an album is refused (`in_use`).
- Finding it: for such a wish a release that says audio play is not marked. It has to name the title's words and the episode's number (leading zeros and "Folge" count as nothing, `ß` and umlauts as release names write them); beside them only the series' words, "Fragezeichen" for "???" and a bit rate. Any other word or number (another episode or series, a box) keeps it from the automatic choice. The search also asks for series and number. Other books are judged as before.

## Following a book author

As built (data and API, no page; module `Library`; per profile). Following proposes; a proposed title can be requested, and a switch per author requests new ones at once.

- Two sources: the catalog of the Deutsche Nationalbibliothek (`services.dnb.de/sru/dnb`, no key, one request a second; German, and the source of who the author is) and Apple's public search (below). A person is known by the GND id. Read are all records of the author (`aunidref`, at most ten pages of a hundred), of them the spoken word (336 `spw`) in German. The catalog's own language filter is not used: it leaves older audiobooks out, and their reissues would look new.
- One title is one entry across CDs, downloads and reissues: without article, additions in brackets, "X liest Y," and "- Kein Thriller". An audio play is an entry of its own. Its date is the earliest of its records: the month of the imprint or the announced month, else the year.
- Apple (`itunes.apple.com/search`, `media=audiobook&attribute=authorTerm&limit=200`, the German and the American store, no key, one request at a time, four seconds apart) is asked by the author's name. A result counts only when one of the persons it names (split at "," and "&") is that name, case and accents aside, and its description is clearly German or English; the description is not stored, and no cover, sample or link is taken (Apple allows those only to promote its shop). "Hörspiel" or "Dramatized Adaptation" in the title makes an audio play. The date is the month.
- An entry has a language (`de`, `en`; every DNB entry is German) and both sources fill the same one by the same title key; its date is the earliest of both. Each source has its own read and try time on the author, so one being away neither stops nor delays the other. What the first full read of a source finds counts as there before; a source that answers 200 results in a store removes nothing. Apple writes a subtitle into the title: "Title: Subtitle" is not proposed beside "Title" of the same year, nor when the DNB has "Title" and only Apple the longer one.
- A title is proposed to a profile only in one of its content languages (first or second), to a profile without any in German. "In the library" and "requested" count per language.
- `GET /api/v1/audiobooks/author-sources?query=` (`profile.requests.update`): `authorId` (GND), `name`, `lifeDates`, `recordCount` (among the first hundred records found).
- `PUT` (`loadsAtOnce`) and `DELETE /api/v1/audiobooks/author-follows/{authorId}` (`profile.requests.update`): of an author not stored yet only the first page is read, for name and life dates (503 when the DNB is away, 404 when it shows no such author), and the job is woken to read the titles. Ending drops the proposals. `GET /author-follows?page=&pageSize=`: `authorId`, `name`, `lifeDates`, `personId` (the library's author of the same name, else null), `loadsAtOnce`, `followedAt`.
- The job `musicArtists` reads an author just followed first, then each followed one once a day, three per run, and proposes, once per profile and title: a title of a month from the month of following on, when that month begins; a title of a year alone (most new downloads) when that year has begun, is not before the year of following and the title appeared after following. What the first full read of an author found counts as there before. A failure keeps what was stored.
- `GET /api/v1/audiobooks/new-audiobooks?page=&pageSize=`: newest first: `id`, `authorId`, `authorName`, `title`, `kind` (edition format 3 audiobook, 5 audio play), `narrators`, `firstReleaseDate`, `isbns`, `proposedAt`, `language`, `isInLibrary` (an audio file of one of the ISBNs, or of a book of the author with this title, read or played alike), `isRequested` (the profile has a request for the book's audiobook that is not rejected or withdrawn; a request that names no recording counts for reading and audio play). `DELETE /new-audiobooks/{id}` puts one away.
- One notice per profile and run at base's bell, without titles the library has, to the account that followed.
- `POST /api/v1/audiobooks/new-audiobooks/{id}/request` (`profile.requests.update`, modules `Library` and `Requests`): only the profile's own proposal that is not put away. An ordinary request for the audiobook alone that names the proposed recording (reading or audio play), searched in the title's language (not the profile's), with its limit and approval; refused (`in_use`) while the profile has a running audiobook request for the book in another language; a refusal leaves nothing behind. Answers `id` of the request; asked again it is the same one.
- The book is a plain book the library already has (one of the ISBNs, or a title of the author's, its own, an edition's or a localized one), else a new one with title, year and author. Never a second Work beside the e-book.
- The request's audiobook wish keeps the kind (`AcquisitionRequests.AudioEditionFormatId`: 3 reading, 5 audio play, empty either; migration 0112; the ordinary request API leaves it empty). For a play a release that says audio play is taken, any other waits for a person (marked `OtherEdition`, a text of its own is open), and the search also asks "title Hörspiel". The wanted target has a kind only while every request behind it names the same one.
- A book has one audiobook wish so far: a play is refused (`in_use`) while the book has a reading's files or a running audiobook request that is not for a play, and a reading while it has a play's files or a running play request. Open: two wishes of one book side by side, a wanted state met only by the edition of its format, and the import saving a play wish's files as an audio play even without the tag.
- With the switch on, the daily run requests each reading and audio play proposed from then on, as the account that switched it on, five per run and each once, without what the library has or the profile asked for. A refused one stays a proposal, is logged and stops no other; the notice goes out as before.
- Later: a page.

## Slices

Each is a branch from `dev`, under about 500 changed lines, with its tests, merged with green checks.

| | Slice | Shows on a page |
| --- | --- | --- |
| 1 | Data: migration 0083 (format, part columns, `ListeningProgress`), saving an audiobook, credits that survive a metadata refresh | no |
| 2 | Recognition: tags, grouping, order, book matching taken out of the scan for both, the scan step; rename and replacement leave audiobooks alone | no |
| 3 | Playback: sessions per part, the place in the whole audiobook, "continue" of books no longer takes audio | no |
| 4 | API: list, one audiobook with chapters, cover, continue listening | no |
| 5 | An audiobook is not the e-book: wanted, requests and book languages ask for the asset type | no |
| 6 | A work without an e-book gets the audiobook's cover as poster; the parts of an audiobook are one row in the admin's file lists | admin |
| 7 | Pictures of player, bar, book page and home row for the owner | pictures only |
| 8 | Web player on base: chapters, speed per audiobook, 15 s back and 30 s on, sleep timer (minutes or end of chapter), Media Session, bar that stays | yes |
| 9 | "Listen" on the book page, a row "Continue listening", the menu entry, as the owner decides | yes |
| 10 | Phone: audio screen, `MediaSessionService` for background and lock screen, download for on the way | yes |
| 11 | TV: listening on the book page, player with cover and chapters | yes |
| 12 | Search and requests: category 3030, judging by language, narrator and unabridged, import of parts, LibriVox as a free source | yes |

Slice 5 as built, where it differs:

- A book's card and library state count an audiobook as before, also in its language flags; only the answer whether it may be requested asks for the e-book.
- The editions of recordings (`Audiobook`, `AudioPlay`) also no longer want or ban a language of an e-book search, and no longer count as an edition somebody reads in the asked language.
- Deleting an audiobook no longer switches its volume's monitoring off.
- A book's file list puts the e-book before the audiobook, so the page opens reading first; the pages themselves are unchanged.
- Requests already completed because of an audio file stay completed.

Slices 8 and 9 as built in the new front end: the book page is the shared `/title/{id}`. Each recording is a card beside the e-book with its own square cover, narrator, length and progress; its chapters stand below, unless it is in one piece. A recording that was begun is the head's main key on every tab, with reading second; a book that is only here to listen to starts with listening and shows the square cover. The bar and the big player (`ListenPlayer`) show chapters, speed and the sleep timer. The row "Continue listening" and the menu entry are still open.

Slice 12, first part as built (the wish, search and judging; data and API, no page):

- A plain book (no manga, no light novel) is wished for as e-book, audiobook or both (`bookWantTypeId` 1, 2, 3 on a request and on "monitor"; without it the e-book). Both make two wishes, `WantedItems.IsAudiobook`; each counts only its own kind of file, and the request completes when both are there.
- A request asks only for the kinds no running request of the same profile and language asks for, so an approved request is never widened. Approval and limits apply as to any request.
- Search and feed use category 3030 alone; the feed asks for it only while an audiobook wish is open. M4B ranks first, then MP3, M4A and FLAC; "unabridged" gets points; a release with German words of audiobooks (Hörbuch, Lesung, ungekürzt …) and no named language counts as German; "abridged" and audio plays (Hörspiel) wait for a person; e-book formats and their size limits do not apply.
- Still open: narrators in the judging, LibriVox, any page.

Getting audiobooks, as built (the import of a finished download, also by hand):

- The work is the wish's, never guessed. The parts are read and ordered by the code of the library scan and saved as the scan saves them, so the next scan finds the same audiobook. "Title (CD 2)" as album tag is a disc of "Title".
- Folder: the one the book's naming gives its e-book, else the whole name when that folder is not the book's own. A folder that holds audio already is left alone and the release goes to "Title (2)": two releases never share a folder. As with e-books a second release is another version beside the first.
- File names stay, cleaned; of their folders only disc folders stay. A `cover`, `folder` or `front` picture beside them is copied into the folder.
- Only audio is taken (beside an M4B no other audio); an e-book stays out. A download without audio is excluded and searched again. Files that are no one recording (two albums, two files of one name) wait for a person.
- All parts are placed and then saved in one transaction; a failure or a cancel removes what was placed. A process that dies while copying can leave files in the folder.
- Manual import: an audiobook wish takes audio only, an e-book wish never takes it. The answers of the manual import and of the admin wanted list carry `isAudiobook`.

Not planned: making audio (Novel Studio does that), protected files (AAX), podcasts.

## Decisions

- 2026-12-22, the owner: the look of the second pictures and the menu entry "Hörbücher" (see [music.md](music.md), which shares player and bar).
- A wanted book does not mean its audiobook: the request asks for e-book, audiobook or both.

## Unrecognised files (admin, music and audiobooks)

`GET /api/v1/admin/library/unidentified?kind=&level=&page=&pageSize=` (`media.manual.update`, module `Library`): the unassigned audio files of book and music libraries, one row per folder with its disc folders, else per file in the library itself. `kind`: 1 music, 2 audiobook; `level`: 1 sure, 2 check, 3 unknown; sure rows first.

- A row: `libraryRootId`, `kind`, `name`, `folder`, `storedFileIds`, `fileCount`, `durationMs` (null when a file's is unknown), `level`, `suggestion` and up to three `alternatives` (`workId`, `title`, `creator`, `coverUrl`), `reasons`, `missingPartNumbers`, `missingSongCount`.
- Judged from the paths and probed lengths alone, against the works of our library: no file is opened, no provider asked, so there is no percentage.
- `reasons`: 1 title exact, 2 title in the name, 3 creator named, 4 creator not named, 5 several works, 6 parts missing, 7 songs missing, 8 files that fit no song, 9 length matches, 10 length differs, 11 nothing matches.
- Sure: exactly the title, the author or artist named, no other work as good, nothing missing and, for an album, every file fits a song with a fitting length.

`POST /api/v1/admin/library/unidentified/accept` with `rows` (at most 200): `storedFileIds` (all files of the row) and `workId` (its suggestion or one of its alternatives). Answers `acceptedCount` and `failed` (`storedFileIds`, `workId`, `reason`: `row_changed`, `unknown_reference` or `invalid_transition`); a row is taken whole or not at all, and a failed one stops no other.

- The files count as placed by hand. An audiobook is formed from the paths; the next scan reads its tags (narrators, language) and keeps the work.
- An album's files take the songs they fit; a file that fits none joins the album alone and stays open for the scan.
