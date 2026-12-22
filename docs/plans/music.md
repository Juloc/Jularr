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

B1, so far: a file is bound to a song by its recording id, else by disc, number and title (from its tags, else from its name), by count and order only when it says nothing and every song has a file. Category 3030 is no music in the album search, RSS and judging (a release filed there is refused), and `.m4b` is no music in import and in a music library's scan; what was taken before stays.

B2: a length within three seconds only decides between songs of the same name; the edition and the artists are not stored yet (A1, B3).

B3: the job `musicArtists` reads kind, discography and picture (Wikimedia through MusicBrainz's Wikidata link, hosts `upload.wikimedia.org` and `thumb.wikimedia.org`, on MusicBrainz's route) of the library's artists, again after 30 days. API: `GET /api/v1/music/artists`, `/artists/{personId}`, `/artists/{personId}/picture?w=`. Following an artist is not built (open).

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

Album page, as built (new host, `/music/albums/{workId}`): cover, artist, kind, year, genre, song count and minutes; "Play", "Shuffle" and "To playlist" (a small round key on a phone); the songs with their number, a heart and the length, "File missing" for a song without a file; more albums of the artist. A liked heart always shows; an empty one is faint on a phone and shows on its line with a pointer. The player has the heart in the bar (wide screens) and in the big player, "+" for the song and "+ Playlist" for the whole queue. Not yet: the artist's picture on the album page, saving an album, the tabs "Details" and "Similar". The device that starts to play takes the queue over; another device playing the same queue is told at its next save, pauses and shows the queue paused.

Music start, as built (`/music`): one line with search, the tabs "For you" (the albums played last, the newest albums, the first artists), "Albums", "Artists", "Playlists" ("Liked", own lists, shared ones of others) and "Songs", and, where they apply, the genre filter (albums) and the order (albums, songs). The artists stand under each album. The search of a tab without its own is over the albums. "Songs" queues the songs of the page shown. On a wide screen there is no heading over the tabs and none over what was played last.

Artist page, as built (`/music/artists/{id}`): round picture, person or band, "own of all" counting albums proper, "Play" and "Shuffle" over the artist's songs, tabs by kind (albums, singles and EPs, live, more) for those that have something, our albums and, pale with a plus, the missing ones; author and licence of the picture below. The plus opens `/music/artists/{id}/missing/{release}` with "Request", which makes the album's title and requests it. Not yet: "get new albums" (following).

Playlists and liked songs, as built (`/music/playlists/{id}`, `/music/liked`; not in the approved pictures, so in the album page's look): head with Play and Shuffle, the track list with artist and hearts. The owner of a playlist also arranges it (up, down, remove; one post each, no dragging), renames and shares it, and deletes it after a question; another person only hears a shared one.
B6, as built (the lists and facts the pages show; all under `/api/v1/music`, `profile.media.read`, only albums with a file that the profile's library shows):

- Every music answer with a cover (queue, recent, playlists and their `coverUrls`, liked, album songs, `/albums`, `/songs`) names an address of Jularr's own: a cover still at its provider goes through `/api/v1/covers/external`.
- `GET /albums?page=&pageSize=&search=&genre=&order=`: `workId`, `title`, `artists` (`id`, `name`), `year`, `albumKindId`, `coverUrl`, `songCount` (songs with a file). `order`: `Newest` (default: arrived in the library), `Title`, `Artist`, `Year` (latest first). `search` is over title and artists. `GET /albums/genres`: `genre`, `count`, the most used first.
- `GET /songs?page=&pageSize=&search=&order=`: the songs with a file as everywhere (`SongV1`, which holds the album: `albumWorkId`, `albumTitle`, `coverUrl`). `order`: `Title` (default), `Artist`, `Album`, `Newest`. `search` is over title, album and artists. The page is taken in SQL before the songs are read in full.
- `PUT /queue` also takes `artistId`: the songs with a file of the albums credited to the artist, by the album's year, then disc and number (source artist). More than 2000 songs: as for a playlist.
- Missing albums on `GET /artists/{personId}` (`missing`) also have `coverUrl` and `workId` (when Jularr has a title of it already). `GET /artists/{personId}/missing/{releaseGroupId}/cover?w=` fetches the Cover Art Archive's cover through Jularr, only for a release group Jularr stored; without one 404, and it is not asked for again while the cache keeps that.
- `POST /artists/{personId}/missing/{releaseGroupId}/work` answers `workId`: the album as the title Discover would keep (the same way, one title however often asked). A page opens it, or requests it with `POST /api/v1/works/{workId}/requests`.
- `GET /artists/{personId}` also answers `ownAlbumCount` of `allAlbumCount`: albums proper (kind album without a secondary kind), ours of those we have and those we lack.

Order: B1 and B2 first (they repair what is wrong today), then B4 with W1, B3 with W3, then the rest. W and P start only after the owner's yes to the pictures.

The player (new host, the same one as for audiobooks, a queue item of kind "music"): shuffle, previous, next and repeat stand where audiobooks have 15/30, speed, sleep and chapters. "Up next" (sheet on a phone, side column on a computer) lists the song that plays and those after it, reordered by dragging or with the arrow keys on the grip. The place is saved every 15 s, on pause, at a song change and when the page hides; a queue changed elsewhere is taken over without a message. "Previous" goes to the song's start after 3 s. A song that cannot play is skipped once with a short message, at most three in a row. The next song's session is asked for 12 s before the end (no gapless playback yet). Audiobook and music share one sound element, so starting one pauses the other and keeps its place.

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

Polish round on the preview: the playlists tab has "New playlist" and tiles of up to four covers (the liked songs a filled heart); a playlist head holds play, shuffle and a "More" menu (order, rename and share, delete); lists over several albums show a cover per row and on a wide screen the album as its own column.
