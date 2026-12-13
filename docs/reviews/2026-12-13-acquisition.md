# Verified: acquisition

Read-only check by reading the code; nothing was built or run. Paths relative to `src/`. "Confirmed" means the code path was traced; behaviour of outside programs (indexer, qBittorrent) was not observed.

# Part 1: origin/dev

## CONFIRMED

### D1 (finding 1) — Medium — qBittorrent password is wiped by every update
- `Jularr.Backend/Logic/Acquisition/AcquisitionConnectionLogic.cs:390`
- `"ProtectedPassword" = CASE WHEN @AcquisitionConnectionTypeId = 7 THEN COALESCE(...) END`. The service protects a password for type 7 and 9 (`AcquisitionConnectionServices.cs:458-459`), the INSERT stores it (:327), the UPDATE keeps it only for 7.
- Input: any PUT on a qBittorrent connection (type 9), with or without a new password, by `acquisition.manage`. Result: `ProtectedPassword` = NULL; grab (`WantedAcquisition.cs:584`), monitor (`AcquisitionServices.cs:657`) and cleanup log in without a password. Only a client without login keeps working.
- Fix: `CASE WHEN @AcquisitionConnectionTypeId IN (7, 9) THEN COALESCE(@ProtectedPassword, connection."ProtectedPassword") END`, best with the same type guard as the API key three lines above (keep only if the type did not change). Touches: `AcquisitionConnectionLogic.cs` (+ one test).

### D2 (finding 2) — Medium — a download without a work cannot be removed
- `Jularr.Backend/Logic/Acquisition/DownloadLogic.cs:1423-1472` (RemoveDownloadAsync), caller `Service/Admin/Activity/V1/DownloadActionServices.cs:141-173`.
- The counted statement is the final `UPDATE "WantedItems"`. A work-less download (`WantedAcquisition.cs:514`, WantedItemId null; `DownloadLogic.cs:594`) joins no wanted item -> 0 rows -> KeyNotFoundException -> the batch (with the operation's and release's updates) rolls back. The client's job was already removed at :143-167.
- Input: admin removes a work-less download from the queue. Result: error, job gone in the client, row stays in the queue; every further try fails the same way. Such downloads are "never imported by themselves", so removing is their normal exit.
- Same shape, lower: `FailDownloadAsync` (:1058-1110) returns no row for a work-less download, so no activity event and no staff notice (the operation itself is failed correctly). Low.
- Fix: count the `removed` CTE, not the wanted update (e.g. end the statement with `SELECT count(*) FROM removed` / `RETURNING` from the operation and run the wanted update inside a CTE). For FailDownloadAsync return the row from `failed` with a LEFT JOIN to the wanted item. Touches: `DownloadLogic.cs`.

### D3 (finding 3) — Medium — a torrent reservation of Jularr's own engine that never got its file is never swept
- `Jularr.Backend/Service/System/Acquisition/V1/TorrentServices.cs:53-64`, `AcquisitionServices.cs:647-651`.
- The torrent cycle takes only `ExternalId == "torrent"` or `ProtectedDownloadUrl is not null`. The monitor skips types Usenet/Torrent. Usenet has the sweeper (`AcquisitionServices.cs:385-393`), SABnzbd has RecoverAsync, qBittorrent has LostAfter (:700-705); the native torrent has none.
- Input: anything that leaves SendAsync between ReserveDownloadAsync and StartDownloadAsync for a native torrent: restart, cancelled request, an exception FetchReleaseFileAsync does not catch in the torrent branch (`WantedAcquisition.cs:714-749` catches only Newznab/InvalidData/IO). Result: operation stays status 1; `ReserveDownloadAsync` (`DownloadLogic.cs:617-644`) answers "in_use" for that target until an admin removes the row by hand.
- Fix: the same sweep as Usenet in DownloadTorrentsV1: `ExternalId is null`, no protected link, older than the grace -> `_import.FailAsync(..., InterruptedReasonKey, now + retry)`. Touches: `TorrentServices.cs`.

### D4 (finding 4) — Low (lowered from Medium) — exceptions after the reservation skip the release
- `Jularr.Backend/Service/Admin/Wanted/V1/WantedAcquisition.cs:573-652`.
- Confirmed paths: UnauthorizedAccessException rethrown (:699-703); `PrepareIncompleteAsync` outside the try (:673 and the torrent branch); `ExternalJobDirectory(client.RemotePath!)` (:588) throws ArgumentException for an empty RemotePath (`DownloadWorkspaceLayout.cs:41`), reachable for a work-less qBittorrent download because RequireClientImportSourceAsync is skipped (:543). None is caught, so neither ReturnIndexerGrabAsync nor FailDownloadAsync runs.
- Result: HTTP 500 and one indexer grab counted for nothing. The held reservation heals by itself for Usenet (2 min sweeper) and qBittorrent (15 min LostAfter); it is permanent only for the native torrent, which is D3. Hence low.
- Fix: wrap the hand-over in SendAsync in try/catch that returns the grab and fails the reservation, then rethrows. Touches: `WantedAcquisition.cs`.

### D5 (finding 5) — Low to Medium — an NZB that cannot be parsed is retried forever
- `Jularr.Backend/Service/System/Acquisition/V1/AcquisitionServices.cs:485-489`, `Jularr.Integrations/Logic/Usenet/NzbReader.cs:35-37,73`.
- `NzbReader.Read` throws `UsenetException(InvalidResponse)` for invalid XML or an NZB without files; the generic `catch (UsenetException)` ends it as `download_interrupted` + 30 min. That key is no release fault (`DownloadLogic.cs:25`), and no attempt counter exists.
- Input: an indexer that answers 200 with a non-HTML body that is no NZB (an XML error document, an empty file). An HTML page is already refused at grab (`DirectDownload.cs:124-129`). Result: same release every 30 min, one grab and one staff notice each time. How often indexers answer so was not observed.
- Fix: `catch (UsenetException e) when (e.Failure == UsenetFailure.InvalidResponse)` -> fail at once with a release-fault key (`usenet_...` or `download_not_a_file`). Touches: `AcquisitionServices.cs`.

### D7 (finding 7) — Medium — a withdrawn request leaves the shared target paused for the next request
- `Jularr.Backend/Logic/Acquisition/WantedLogic.cs:31-34`, `AcquisitionRequestLogic.cs:221-254`.
- Withdrawing an approved request sets `IsPaused = TRUE` when nobody else waits and nothing was imported. A later approval runs RecordRequestTargetAsync; its ON CONFLICT updates only WorkId and NextSearchAt. No statement in Logic sets IsPaused back except the admin's own update (`WantedLogic.cs:117`). The due search and the grab skip paused targets (`DownloadLogic.cs:364`, `:608`).
- Input: user A requests, gets approved, withdraws; user B (or A again) requests the same work, it is approved. Result: request stays "approved", never searched. Any user with the request right can trigger it.
- Fix: add `"IsPaused" = FALSE` to the ON CONFLICT branch (an approval is an explicit wish to search). Touches: `WantedLogic.cs` (+ one test).

### D8 (finding 8) — Low — stored SABnzbd key is sent to a changed address (qBittorrent part refuted)
- `Jularr.Backend/Service/Admin/Acquisition/V1/AcquisitionConnectionServices.cs:232-246, 437-443`, `AcquisitionConnectionLogic.cs:364-367`.
- On update without key, `stored` is read only for SABnzbd (:235); DiscoverCompleteFolderAsync then sends the stored key to `Data.BaseUrl` before saving. For qBittorrent `stored` stays null on update, so the stored password is not sent there (that half of the finding is wrong). The UPDATE also keeps the key when only the address changes, so later calls send it to the new address too.
- Reach: only `acquisition.manage`, an admin right. Low.
- Fix: require a new key (and password) when BaseUrl/host changes; in the UPDATE keep the secret only when address and type are unchanged, and check that before the folder discovery. Touches: `AcquisitionConnectionLogic.cs`, `AcquisitionConnectionServices.cs`.

### D9 (finding 9) — Low — OPDS acquisition links may point at any host
- `Jularr.Integrations/Logic/Opds/OpdsClient.cs:126` (Resolve), `:56-60` (DownloadAsync), registration `Jularr.Backend/Service/Core/ServiceApi.cs:412` (no handler; the Anna client at :414 has `PublicNetwork.CreateHandler`).
- Input: a catalog an admin added returns an entry whose link is `http://<local address>/...`. Result: the server GETs it; a non-HTML answer is stored as the book (HTML is refused, so mostly a blind request). Credentials are bound to the catalog's address.
- Note for the fix: a catalog may itself be on the local network (a home Calibre), so a plain public-only handler on the whole client would break that.
- Fix: accept an acquisition link only when it is on the catalog's own host, or else resolves to a public address (a second client with the public handler for foreign hosts). Touches: `OpdsClient.cs`, `ServiceApi.cs`.

### D10 (finding 10) — Low — NZB segment without size waits forever
- `Jularr.Backend/Service/Admin/Wanted/V1/UsenetJob.cs:93-98`, `Jularr.Integrations/Logic/Usenet/NzbReader.cs:47` (missing or bad `bytes` -> 0).
- Result: `Waiting` with attention `usenet_disk_budget` on every cycle; nothing ends it but an admin's removal, and the message names the wrong cause.
- Fix: `segment.Bytes <= 0` -> `UsenetPassState.Failed` with its own `usenet_...` key (release fault); keep Waiting for the real budget case. Touches: `UsenetJob.cs` (+ text of the new key).

### D11 (finding 11) — Medium (raised from Low) — the cleanup ledger key is wrong for Jularr's own downloaders
- `Jularr.Backend/Logic/Acquisition/DownloadCleanupLogic.cs:155,169,204`; unique key `database/migrations/0005_sabnzbd_incomplete_paths.sql:26` `UNIQUE ("AcquisitionConnectionId", "ExternalId")`; rows are never deleted, only `CompletedAt` set.
- The finding as written (key `operation-<id>`, retried operation) holds: a retry reuses the operation row (`DownloadLogic.cs:685`), the old completed ledger row blocks the new one.
- Wider than written: a started native job has `ExternalId` = the constant `"usenet"` / `"torrent"` (`UsenetJob.cs:53`, `TorrentJob.cs:14`, set by StartDownloadAsync `DownloadLogic.cs:729`; FailDownloadAsync does not clear it). So the key is `(connection, 'usenet')`: after the first faulty release on a native connection, every later one hits ON CONFLICT DO NOTHING (and the NOT EXISTS of the catch-up at :166-170) and its job folders are never cleared. No other sweeper removes them (`RemoveCompleted` has only this caller plus the manual remove and the torrent success path). The test (`tests/Jularr.Backend.Tests/AcquisitionTests.cs:3729`) seeds native operations with ExternalId NULL, so it does not see this. Traced by reading only.
- Fix: for types 6 and 12 always key by `'operation-' || operation."Id"`, and on conflict re-arm a completed row (`DO UPDATE SET "CompletedAt" = NULL, "RetryAt" = now(), "AttemptCount" = 0 WHERE "CompletedAt" IS NOT NULL`) instead of DO NOTHING; same expression in the NOT EXISTS of the catch-up, which then must also ignore completed rows older than the operation's FinishedAt. Touches: `DownloadCleanupLogic.cs`, the test seed in `AcquisitionTests.cs`.

### D12 (finding 12) — Low — dead code
- `Jularr.Backend/Logic/Acquisition/SearchPlanner.cs:73` PlanText: no caller in src or tests. `ImportPlacementLogic.cs:29` AllSourceFilesSelected: only `tests/Jularr.Backend.Tests/DownloadCleanupSafetyTests.cs`.
- Fix: delete both and the test of the second. Touches: those three files.

### D13 (finding 13) — Low — duplicated blocks
- The "completed -> CompleteAsync -> PlaceAsync" block is the same text in `AcquisitionServices.cs:516-530` and `TorrentServices.cs:183-200`; the fault key list twice (`DownloadLogic.cs:25`, `DownloadCleanupLogic.cs:146`); the game-platform check exists at `DownloadLogic.cs:83-91` and `:406-414` and not in the later block. Confirmed as duplication; no wrong result was traced from the drift.
- Fix: one shared helper per block. Touches: `AcquisitionServices.cs`, `TorrentServices.cs`, `DownloadLogic.cs`, `DownloadCleanupLogic.cs`.

## REFUTED / UNSURE

- Finding 6 (qBittorrent grab by URL, 10 s poll) — UNSURE. The code is as described (`QbittorrentClient.cs:55-78`: 20 x 500 ms, then "grab failed", nothing is removed from the client; a retry of the same link would get "Fails."). Missing: whether qBittorrent really adds the torrent later than 10 s after a slow indexer, which needs a run against the client. Cheap hardening if wanted: on timeout delete by tag, or let the monitor adopt a torrent that carries the operation's tag.
- Finding 8, qBittorrent half — REFUTED: on update the stored row is read only for SABnzbd (`AcquisitionConnectionServices.cs:235`), so no stored qBittorrent password reaches the discovery call. The SABnzbd half is D8.

# Part 2: branch direct-download-resume (unpushed, #1625)

Read with `git show direct-download-resume:<file>` and the diff against origin/main.

## CONFIRMED

### B1 — Low (lowered from Medium) — the note is written before the file is created
- `Jularr.Integrations/Logic/Common/DirectDownload.cs` SaveAsync :234-237 (WriteResume) before CopyAsync :270 (`FileMode.CreateNew`).
- Input: a file without note already at the destination. Result: CreateNew throws, the note now lies beside the foreign file; the next call sees `CanResume` true and either appends to it (same identity, length < total; the length check then passes) or deletes it in Discard. Breaks the rule stated at :140.
- Reach today: none in production. Every caller of DownloadAsync/SaveFileAsync comes through `DirectSources.DownloadAsync` from the job, which discards a part without note first (`AcquisitionServices.cs` branch :1004). Latent fault of the helper, so low.
- Fix: write the note only after the file was created (pass it into CopyAsync, or create the file in SaveAsync first), and delete the note if creation fails. Touches: `DirectDownload.cs`, one test in `DirectDownloadResumeTests.cs`.

### B2 — Medium — a retry that brings no new byte throws the kept part away
- `Jularr.Backend/Service/System/Acquisition/V1/AcquisitionServices.cs` branch catch block (:1079-1100): kept only if `Length > kept`, where `kept` is the length at the start of this attempt.
- Input: the retry after ResumeRetry (1 min) fails before the first byte: source still down (HttpRequestException -> Unavailable, `DirectDownload.cs:333-337`), 5xx, 429, or Anna's slow page without a file (`DirectSources.cs:240-249`: DownloadWaitUntil is still set after the resume wait, so the countdown branch is skipped and "acquisition_grab_failed" is thrown). Result: Discard + `download_interrupted` + 30 min; the next grab starts from zero. The resume survives only outages shorter than about a minute.
- Fix: keep a resumable part across a small fixed number of attempts without growth (a counter in the `.resume` note, or on the operation), with a growing wait; discard only when that number is used up. The same counter can cap B6. Touches: `AcquisitionServices.cs`, `DirectDownload.cs` (note record), a job-level test.

### B3 — Very low — a 200 answer discards the part before the page check
- `DirectDownload.cs` DownloadAsync :94-98: Discard, then SaveAsync finds the HTML page (:226-232).
- Real loss is small: "not a file" is a release fault and the job discards the part anyway; a gate page on the Anna path goes to the browser, which starts anew by design (:66). Only an OPDS source that shows a check page loses a part it could have continued.
- Fix: in the 200 branch check `IsPageType` before Discard (or let SaveAsync discard after its page check). Touches: `DirectDownload.cs`.

### B4 — Low — nothing checks the content of a stitched file
- `DirectDownload.cs` :87-91, Continues :160-162. A source that serves `Range` but ignores `If-Range` passes when the total length is unchanged. `AnnasArchiveClient.DownloadFileAsync` checks only that the result is a document (IsDocumentAsync), not the MD5 that is its identity.
- Needs a source that breaks HTTP; not observed.
- Fix: for Anna's Archive hash the finished file against the MD5 and treat a mismatch as a failed attempt with Discard. Touches: `AnnasArchiveClient.cs`.

### B5 — Low — speed and ETA count the kept bytes
- `AcquisitionServices.cs` branch ReportAsync (:1009-1028): `speed = done / elapsed`, `done` starts at the kept length (`DirectDownload.cs` :243, :279).
- Fix: `speed = (done - kept) / elapsed`. Touches: `AcquisitionServices.cs`.

### B6 — Low — no cap on resume rounds
- Same catch block: any growth, even a few bytes per 15-minute stall limit, keeps the operation alive without end.
- Fix: the attempt cap from B2 (total rounds or a minimum growth per round). Touches: `AcquisitionServices.cs`.

## REFUTED / UNSURE

- None. The reviewer's reading of the core resume logic (note required, Range + If-Range, exact Content-Range check, 200 and 416 start over, length checked on append) matches the code.
