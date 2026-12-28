# Music

Plan for issue #1022 on today's `dev` (2026-12-21). Audiobooks have their own plan ([audiobooks.md](audiobooks.md)); the player, the bar and the queue are built once for both.
The state below was read from the code, not from running it.

## What is there

| Part | State |
| --- | --- |
| Albums | An album is a work (MusicBrainz release group), its tracks are units with disc and number. It has its kind and up to five genres, a song its length and recording id; albums imported earlier get them from the metadata job, a few at a time. Search, import, cover (Cover Art Archive, else the picture in the file), refresh and Discover work. |
| Scan | Files whose tags name the release group find their album; AcoustID for untagged folders. Other tags are not used. |
| Getting music | Request, search (category 3000), judging, profiles, import and the takeover from Lidarr work for albums. |
| Playback | Direct play and conversion, next track of the album, chapters, Media Session in the old player. |
| Missing for a listener | Player on base, queue, shuffle, repeat, artist page, playlists, liked songs, history, gapless and even loudness, background play on the phone. |
| Missing for the admin | Assigning files to tracks, artists to follow, kind of release (album, single, live), quality read from the file. |

## Traps to remove first

1. One single file makes a whole album count as present, so the rest is never searched again.
2. Search and RSS take every 3xxx category as music, audiobooks (3030) included, and `.m4b` counts as music.
3. A half-played song lands in "Continue" and starts in the middle.

## Model

- **Artist:** the person that exists already (role Artist, MusicBrainz id). New table `MusicArtists`: picture, kind (following new releases comes with A2). New table `MusicArtistReleases`: the discography as MusicBrainz names it; the work we have is found by its MusicBrainz id. So the artist page shows albums we lack without importing them.
- **Album:** the work, plus kind (album, EP, single; live, compilation, soundtrack), genres, and the edition whose tracklist is used.
- **Song:** the unit, plus length and recording id. A file is bound by recording id, else disc and number, else title and length; what stays unclear is shown to the admin. An incomplete album plays what is there.
- **Listening:** a song has no resume place. A play counts from half its length or four minutes (`MusicPlays`). "Recently played" shows albums, artists and playlists.
- **Queue:** one per profile (`PlayQueues`): songs in order, place, shuffle, repeat. It is kept on the server, so the phone goes on where the PC stopped. An audiobook is a queue of its own and never mixes with songs.
- **Playlists and liked songs:** per profile, songs across albums. A playlist can be shared with the household.
- **Loudness:** ReplayGain from the tags, applied when played; the file is never changed.

## Slices

Each is a branch from `dev`, under about 500 changed lines, with tests. B = backend, A = admin and getting, W = web on base, P = phone.

| | Slice | Page |
| --- | --- | --- |
| B1 | Binding files to songs (recording id, disc and number, title and length), incomplete and larger editions, "present" per song; `.m4b` and 3030 are no longer music | no |
| B2 | Kind, genres, song length and recording id from MusicBrainz, filled in for albums we have | no |
| B3 | Artists: table, picture, discography as a background job at MusicBrainz's pace; API for list, artist, albums | no |
| B4 | Queue, shuffle, repeat, plays, recently played; a song no longer lands in "Continue" | no |
| B5 | Playlists and liked songs with API | no |
| A1 | Work page: assign files to songs by hand, choose the edition, see what is missing | admin |
| A2 | Follow an artist: new releases become wanted, by kind | admin |
| A3 | Quality from the file itself (codec, bit depth, rate) for limit and upgrade; judging by year, edition and number of songs | no |
| W1 | Player and bar on base, shared with audiobooks: queue, shuffle, repeat, sleep timer, speed, keys, Media Session | yes |
| W2 | Music start, albums, songs | yes |
| W3 | Album and artist page | yes |
| W4 | Playlists, liked songs | yes |
| P1 | Phone: music and audiobooks with background play, lock screen, download for on the way | yes |
| later | Gapless and crossfade, mixes, lyrics, scrobbling, TV | yes |

W1 as built on the title page: `ListenPlayer` hangs in the bar of the frame (`BaseAppOptions.FrameBar`) and keeps playing from page to page; an album plays from `/title/{id}` with Play, Shuffle or a track. Its lists, backdrop and picture inks are stopgaps in `ListenParts` and `listen-player.css` until base has them (base branch `feat/player-parts`).

B1, so far: a file is bound to a song by its recording id, else by disc, number and title (from its tags, else from its name), by count and order only when it says nothing and every song has a file. Category 3030 is no music in the album search, RSS and judging (a release filed there is refused), and `.m4b` is no music in import and in a music library's scan; what was taken before stays.

B2: a length within three seconds only decides between songs of the same name; the edition and the artists are not stored yet (A1, B3).

B3: the job `musicArtists` reads kind, discography and picture (Wikimedia through MusicBrainz's Wikidata link, hosts `upload.wikimedia.org` and `thumb.wikimedia.org`, on MusicBrainz's route) of the library's artists, again after 30 days. API: `GET /api/v1/music/artists`, `/artists/{personId}`, `/artists/{personId}/picture?w=`. Following an artist: see A2. With the owner's fanart.tv project API key (provider `fanarttv`, stored protected) the picture is fanart.tv's first: `artistthumb` (API v3.2, key in the `api-key` header, pictures only from `assets.fanart.tv`, page address the artist's page there, no author or licence), Wikimedia's when it has none or fails. A source that cannot be read keeps the stored picture; a refused key shows in the health check; saving a key makes every artist due once. No key, no request.

A2, as built (under `/api/v1/music`, per profile; no page yet):

- `GET /artists/{personId}/follow`: `personId`, `isFollowing`, `loadsAtOnce`, `includesAlbums`, `includesEps`, `includesSingles`, `includesLive`, `includesCompilations`, `followedAt`. `PUT` takes the six switches (albums on, the rest off), `DELETE` ends following and drops its proposals. `GET /following?page=&pageSize=`: the followed artists by name.
- The job `musicArtists` reads a followed artist after a day instead of 30 and then proposes: a release that is out, whose date is not before the day of following, of a kind that counts (live and compilation need their switch besides the kind; soundtracks, remixes and the rest never). A date of only a month or year must start after following and be over. Once per profile and release.
- `GET /new-releases?page=&pageSize=`: newest first, without what the library has or hides and what the profile requested (rejected and withdrawn requests do not count): `id`, `personId`, `artistName`, `releaseGroupId`, `title`, `albumKindId`, `secondaryKindIds`, `firstReleaseDate`, `workId`, `coverUrl`, `proposedAt`. `DELETE /new-releases/{id}` puts one away. It is opened and requested as a missing album of the artist.
- The bell: one notice in base's notifications per profile for what is new in a run, to the account that switched following on; an account without a base person gets none. The old host's own notification list does not show it (a new kind there needs page texts).
- "Loads at once" requests what is proposed from then on, as that account: exclusions, blocked media, limit and approval apply. It is tried once; what is refused stays a proposal.

A1, the API (no page yet), under `/api/v1/admin/music/albums/{workId}`, `media.manual.update`:

- An album keeps the edition (MusicBrainz release) its tracklist is from (`MusicAlbums.ReleaseId`); a refresh reads that edition again, or the earliest official one when MusicBrainz no longer has it. A song with a file, like, playlist entry, queue place or play is never removed by a refresh or another edition.
- `GET`: `songCount` and `presentCount` (of the edition), `sizeBytes`, `songs` (`workUnitId`, disc, number, title, length, `isInEdition`, `file`), `looseFiles` (the album's files on no song, `bestWorkUnitId`, `isBetter`). A file has `storedFileId`, name, size, length, quality, bit rate.
- `GET /editions`: MusicBrainz's official releases (format, country, year, songs, `fittingFiles`, `isChosen`), kept an hour; a failure is an error.
- `PUT /edition` (`releaseId`): songs of both (recording, else title and length) keep their unit. Songs only the old edition has go when nothing hangs on them, else they are numbered from 1001 and named in `keptSongs`; no import or scan expects a file for them. Loose files Jularr placed itself are then matched again.
- `PUT /songs/{workUnitId}/file` (`storedFileId`, a file of this album) and `DELETE`: the file that was there stays with the album as a loose file; scans leave a person's choice alone.

B4, as built (all under `/api/v1/music`, the profile's own data):

- `GET /queue`: version, current item, place, shuffle, repeat (1 none, 2 all, 3 one) and the songs in play order. A song whose file is gone stays, without `mediaAssetId`.
- `PUT /queue` starts one from `albumWorkId` (its songs with a file) or `workUnitIds`, with `startWorkUnitId`, `shuffle`, `source`. `POST /queue/items` adds (`next` or at the end), `PUT /queue/items/{itemId}` moves before `beforeItemId`, `DELETE` takes out, `DELETE /queue` empties.
- `PUT /queue/state` saves `version`, `currentItemId`, `positionMs` and, when given, `isShuffled` and `repeat`. A version from before the queue was last started or emptied is answered `outdated_version`; else the last report wins. With `takeOver: true` the device that starts to play takes the queue over: every version read before counts as old from then on, so another device that goes on playing is told at its next save.
- `GET /albums/{workId}/songs`: every song, with or without a file. `GET /recent?page=&pageSize=`: albums played, latest first.
- A play counts once per playback session after half the song or four minutes. Heard is what the progress reports moved on within the time since the last one (at most a minute); a jump counts nothing.
- A song keeps no place in `MediaProgress`, only its completion. Its session starts at 0, or at the `positionMs` the player sends when it starts it.

B5, as built (under `/api/v1/music`; reading needs `profile.media.read`, changing `profile.playback`):

- `PUT` and `DELETE /songs/{workUnitId}/like`; `GET /liked?page=&pageSize=`: latest first. Every song answered anywhere has `isLiked`.
- `GET /playlists?page=&pageSize=`: own first, then the shared ones of others: `id`, `name`, `isShared`, `isOwn`, `ownerName`, `songCount`, `durationMs`, `coverUrls` (up to four albums), `version`, `createdAt`, `updatedAt`. Songs of albums the reader's library does not show are neither counted nor listed.
- `POST /playlists` (`name`, `isShared`), `GET /playlists/{id}` (`playlist`, `items` with `itemId`, `addedAt`, `song`), `PUT /playlists/{id}` (`name`, `isShared`, `version`), `DELETE /playlists/{id}`.
- `POST /playlists/{id}/songs` (`albumWorkId`: its songs with a file, or `workUnitIds`) answers `added` and `version`; `PUT /playlists/{id}/songs/{itemId}` moves before `beforeItemId`, `DELETE` takes out.
- Somebody else's private playlist is 404; changing a shared one of somebody else is 403.
- `PUT /queue` also takes `playlistId` or `liked: true` (source playlist, only songs with a file). More than 2000 songs: a stretch holding the start song, shuffled a random choice.

B6, as built (the lists and facts the pages show; all under `/api/v1/music`, `profile.media.read`, only albums with a file that the profile's library shows):

- Every music answer with a cover (queue, recent, playlists and their `coverUrls`, liked, album songs, `/albums`, `/songs`) names an address of Jularr's own: a cover still at its provider goes through `/api/v1/covers/external`.
- `GET /albums?page=&pageSize=&search=&genre=&order=`: `workId`, `title`, `artists` (`id`, `name`), `year`, `albumKindId`, `coverUrl`, `songCount` (songs with a file). `order`: `Newest` (default: arrived in the library), `Title`, `Artist`, `Year` (latest first). `search` is over title and artists. `GET /albums/genres`: `genre`, `count`, the most used first.
- `GET /songs?page=&pageSize=&search=&order=`: the songs with a file as everywhere (`SongV1`, which holds the album: `albumWorkId`, `albumTitle`, `coverUrl`). `order`: `Title` (default), `Artist`, `Album`, `Newest`. `search` is over title, album and artists. The page is taken in SQL before the songs are read in full.
- `PUT /queue` also takes `artistId`: the songs with a file of the albums credited to the artist, by the album's year, then disc and number (source artist). More than 2000 songs: as for a playlist.
- Missing albums on `GET /artists/{personId}` (`missing`) also have `coverUrl` and `workId` (when Jularr has a title of it already). `GET /artists/{personId}/missing/{releaseGroupId}/cover?w=` fetches the Cover Art Archive's cover through Jularr, only for a release group Jularr stored; without one 404, and it is not asked for again while the cache keeps that.
- `POST /artists/{personId}/missing/{releaseGroupId}/work` answers `workId`: the album as the title Discover would keep (the same way, one title however often asked). A page opens it, or requests it with `POST /api/v1/works/{workId}/requests`.
- `GET /artists/{personId}` also answers `ownAlbumCount` of `allAlbumCount`: albums proper (kind album without a secondary kind), ours of those we have and those we lack.

A3, as built (no page changed):

- A scan reads codec, bit depth, sample rate and bitrate of each audio file of a music library with the tag reader (not ffprobe), 200 files a pass, once per version of a file.
- The quality comes from that: FLAC, WAV and WavPack by bit depth (`FLAC`, `FLAC-24`), `ALAC`, `AAC`, `OPUS` (new), MP3 as `MP3-320` (315 kbit/s and up), `MP3-V0` (variable, from 220, or from 170 when the name says V0) or `MP3`, anything else `AUDIO`. The name counts only where the stream says nothing. A quality a person set stays until the file changes.
- An album is as good as the weakest of its present songs; the release it came from is never taken again. With songs missing it also takes another release of at least its quality.
- A release whose years are all before the album's, or that names fewer than half its songs, waits for a person; the album's year and number of songs weigh more.
- A manual import shows the name's quality until the next scan has read the file.

Unrecognised music files are listed with the audiobooks ([audiobooks.md](audiobooks.md), "Unrecognised files").

Order: B1 and B2 first (they repair what is wrong today), then B4 with W1, B3 with W3, then the rest. W and P start only after the owner's yes to the pictures.

## Getting audiobooks (belongs to slice 12 of audiobooks.md)

- "Request" on a book asks for what: e-book, audiobook, or both, with the language. The wish is kept per kind, so an e-book never fulfils a wish for the audiobook.
- Search in category 3030; judged by title, author, language, unabridged or abridged, narrator, and size against length.
- Import takes a folder with parts through the same recognition as the library scan.
- The admin sees and corrects: book, volume, narrators, order of the parts, and files that found no book.

## Decisions

- 2026-12-22, the owner: the look is that of the second pictures (chapters and songs as a calm list, a sheet of buttons for the sleep timer, the page head of the details page, one bar at the bottom while something plays: joined with the menu on a phone, with the cover's ring as progress; a wide player bar on a computer). Audiobooks have a menu entry of their own between books and music, as drawn.
- 2026-12-22, the owner: following an artist only proposes new albums, it does not load them; a switch per artist can load them at once.
- 2026-12-22, the owner: artist pictures come from Wikimedia and, in addition, from fanart.tv; the key is his own and he enters it in Jularr.
- 2026-12-22, the owner: new albums of followed artists show as a row "Neu von deinen Künstlern" on the music page and as a notification at the bell.
- 2026-12-22, the owner: audio play series and audiobook authors can be followed the same way (only proposing, with a switch to load at once), after following artists.
- 2026-12-22, the owner: after the pages comes administration first (assign files by hand, choose the edition).
- 2026-12-22, the owner: all four extras are wanted, last: gapless playback, lyrics, even loudness, a mix from the own library.
- 2026-12-22, the owner: the request dialog of a book shows two cards, e-book and audiobook, each switched on or off, both on means both; e-book is preselected.
