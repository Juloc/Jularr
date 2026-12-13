# Fix slice S9: resuming direct downloads, issue #1625 (from the review of 2026-12-13)

Builder brief. Findings: `docs/reviews/2026-12-13-acquisition.md` B1-B6. Works on the local branch `direct-download-resume` (one commit with the feature, not pushed; the owner wants it kept local until its step), in its own worktree.

GOAL: a kept part survives a source that stays down for longer than a minute, is never adopted from a foreign file, and the resume loop ends after a bounded number of rounds.

SPEC: `src/Jularr.Integrations/Logic/Common/DirectDownload.cs` (DownloadAsync :87-98, SaveAsync :226-279, note/WriteResume, CanResume, Continues :160-162, rule at :140), `src/Jularr.Backend/Service/System/Acquisition/V1/AcquisitionServices.cs` (job catch block ~:1079-1100, ReportAsync ~:1009-1028), `src/Jularr.Backend/Service/Admin/Wanted/V1/DirectSources.cs` (:240-249 Anna wait), `src/Jularr.Integrations/Logic/AnnasArchive/AnnasArchiveClient.cs` (DownloadFileAsync), tests `tests/Jularr.Backend.Tests/DirectDownloadResumeTests.cs`, `SourceTests.cs`.

BUILD (one commit each):
1. B1: the `.resume` note is written only after the destination file was created with `CreateNew`; if creation fails, no note is left behind.
2. B2 + B6: the note carries `Attempts` (rounds without growth) and `Rounds` (all rounds). A round that adds no byte keeps the part while `Attempts < 5`, with the next try after 1, 2, 4, 8, 15 minutes; growth resets `Attempts`. After 5 rounds without growth, or 20 rounds in all, the part is discarded and the job reports `download_interrupted` as today. Anna's slow-page countdown counts as a round without growth, not as a failed grab.
3. B3: in the 200 branch, check for a page answer before discarding the part.
4. B4: after an Anna's Archive download that used a resumed part, hash the finished file against the record's MD5; on mismatch discard and count a failed round.
5. B5: speed and ETA use only the bytes of this round (`done - kept`).

NOT: no new packages, no UI change, no change to other download kinds, no stopgap or copied logic; MD5 through .NET's own `System.Security.Cryptography.MD5` (no own hashing code).

TESTS: foreign file at the destination stays untouched and gets no note; a source down for three rounds then back resumes from the kept length; five rounds without growth discard; twenty rounds cap; a stitched Anna file with a wrong MD5 is discarded; speed counts only new bytes.

CHECK: quick check only through `devq nice -n 10` (build + `DirectDownloadResumeTests`, `SourceTests`, the acquisition job tests); the full check runs before the merge into `dev`.

DONE: five commits on `direct-download-resume`, tests above green, `README.md` resume sentence updated (bounded retries), branch stays local until the owner decides.
