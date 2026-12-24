# Downloads for on the go

Goal: films, series and anime can be kept on the phone and played without a network. Issue 1296 is the contract for every medium; this plan
builds its video part first, for Android, then for iPhone and iPad. The TV app gets no downloads.

Decided by the owner: the original or one smaller version, chosen when downloading; one episode, a whole season, or the next episodes by
itself on Wi-Fi; watched copies leave the phone one day later (can be switched off); every account may download unless an administrator
switches it off; 20 GB by default, 1 GB always stays free, Wi-Fi only unless changed. Nothing expires.

## 1. Server: contract and right

- `GET /api/v1/offline/media/{mediaAssetId}/manifest`: only reads, never starts work. The file (size, container, codec, bit depth, picture
  size, duration, ETag, check value), its audio tracks, its subtitles and fonts, markers and poster, each with the route that serves it, and the versions on offer.
- `GET .../content`: the file with `Range` and `If-Range`. The strong ETag is stored file, size and time of change; another file answers a
  resumed download with the whole new file, never with mixed bytes. The check value is SHA-256 over length, first and last 64 KiB: cheap for
  a file on a NAS, and it finds a cut or mixed copy.
- Right: `Accounts.MayDownload`, on by default, a switch beside the account's others. The client reads it as the permission
  `profile.offline`; without it both routes answer 403.
- Progress watched without a network: `PUT /api/v1/playback/assets/{mediaAssetId}/progress` takes the place, "completed", when it was watched
  and when it is sent, both by the phone's clock. The server counts it as watched as long ago as lies between the two, so a wrong clock cannot
  beat a newer state. The newer one wins, sending it again changes nothing. No second store of progress.
- A phone's download is not use of Jularr and does not hold background jobs up.

## 2. Server: the smaller version

- One size: 720p H.264 with stereo sound, a finished MP4, made by the existing hardware pipelines. Not offered when the original is no larger.
- It carries every audio track (at most 8) with its language, so every account finds its own; all subtitles come apart from it.
- Asked for with a `POST`, made by a queued operation: one at a time over the whole server, playback goes first, restart-safe.
- Its own folder and budget, apart from playback's: at most 8 GB, 10 GB of the disk stay free, else the job waits. A version goes 24 hours
  after it was fetched and 48 hours after it was made; leftovers go at start.
- A season is made one episode after another within the 8 GB; a copy that was fetched and checked makes room at once. The phone says why it waits.

## 3. Phone: the engine, nothing visible

- `core-app/downloads` holds the rules without Android types: states, storage rule, queue, next episodes, deletion, progress waiting to be
  sent. `app-mobile` adds the worker (WorkManager), the transfer and the files.
- A copy belongs to server address and profile, never to the sign-in slot: switching the account or a lost sign-in deletes nothing, another
  account's copies are neither named nor shown, only their space counts. A withdrawn right deletes that account's copies at the next contact.
- What was chosen by hand is loaded first and completely. "Next episodes by itself" only keeps three unwatched episodes on the phone, counting
  every copy and all that waits; it starts when fewer are left, in the size last used for the series, over the end of a season too. An episode
  taken off by hand does not come back by itself.
- When the phone cannot play the original (codec, bit depth), the smaller version is proposed and the original says why not.
- Signing out asks whether the copies go, "delete" first; switching the account keeps them all.
- Every sending of late progress sets the time it is sent anew.
- A new version of a file is loaded beside the old one and takes its place only when it is checked.
- Playing: the playback client is wrapped. A kept title answers with the local file and tracks and writes progress to the waiting list; all
  else goes to the server. `core-player` and the TV app stay as they are.
- The parts of the old `mobile.offline` that fit are moved over, the rest goes with the old web shell.

## 4. Pages

Pictures first: the button on the details page with the choice of size, the page "Downloads", settings, no network, too little room, errors.
The owner said yes to them on 24 December 2026; what differs from them is shown to him first. A size that does not fit says so in its line, for a
film and for a season. "Delete watched" is offered only when it frees enough on its own.

Later with the same contract: books, manga, music, audiobooks and games, and the browser.
