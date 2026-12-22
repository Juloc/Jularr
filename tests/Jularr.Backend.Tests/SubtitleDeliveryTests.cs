using System.Net;
using System.Net.Http.Json;
using Jularr.Backend.Data.Admin.Library.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Library;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Logic.Playback;
using Jularr.Backend.Data.Public.Authentication.V1;
using Jularr.Backend.Data.User.Playback.V1;
using Jularr.Backend.Logic.Playback;
using Jularr.Backend.Service.User.Playback.V1;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class SubtitleDeliveryTests
    {
        [TestMethod]
        public async Task Timing_IsSavedPerTrack_ReadBack_Reset_AndBounded()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            using var tools = new LibraryTests.TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, tools.Path);
            var asset = "/api/v1/playback/assets/" + await CreateFilmAsync(host, storage.Path);
            var sidecar = (await TracksAsync(host, asset)).Single(track => track.Key.StartsWith('f')).Key;

            foreach (var (key, offset, tempo) in new[] { (sidecar, 600_000, 1.1m), ("s4", -600_000, 0.9m) })
            {
                using var saved = await host.SendAsync(HttpMethod.Put, asset + "/subtitles/" + key + "/sync", new SubtitleSyncDataV1(offset, tempo));
                Assert.AreEqual(HttpStatusCode.OK, saved.StatusCode, await saved.Content.ReadAsStringAsync());
            }

            var tracks = await TracksAsync(host, asset);
            Assert.AreEqual((600_000, 1.1m), Timing(tracks, sidecar));
            Assert.AreEqual((-600_000, 0.9m), Timing(tracks, "s4"));
            Assert.AreEqual((0, 1m), Timing(tracks, "s3"));
            Assert.AreEqual((0, 1m), Timing(tracks, "s1"));

            foreach (var data in new[] { new SubtitleSyncDataV1(600_001, 1m), new SubtitleSyncDataV1(-600_001, 1m), new SubtitleSyncDataV1(0, 1.11m), new SubtitleSyncDataV1(0, 0.89m) })
            {
                using var refused = await host.SendAsync(HttpMethod.Put, asset + "/subtitles/" + sidecar + "/sync", data);
                Assert.AreEqual(HttpStatusCode.BadRequest, refused.StatusCode);
            }

            using var audio = await host.SendAsync(HttpMethod.Put, asset + "/subtitles/s1/sync", new SubtitleSyncDataV1(1, 1m));
            Assert.AreEqual(HttpStatusCode.NotFound, audio.StatusCode);

            using var reset = await host.SendAsync(HttpMethod.Delete, asset + "/subtitles/" + sidecar + "/sync");
            Assert.AreEqual(HttpStatusCode.OK, reset.StatusCode, await reset.Content.ReadAsStringAsync());
            tracks = await TracksAsync(host, asset);
            Assert.AreEqual((0, 1m), Timing(tracks, sidecar));
            Assert.AreEqual((-600_000, 0.9m), Timing(tracks, "s4"));

            // Another account neither sees the timing nor, without access to the film, changes it.
            await SignInAsync(host, "b@example.test");
            Assert.AreEqual((0, 1m), Timing(await TracksAsync(host, asset), "s4"));
            await RemoveAccessAsync(host, 42);
            using var put = await host.SendAsync(HttpMethod.Put, asset + "/subtitles/s4/sync", new SubtitleSyncDataV1(1, 1m));
            Assert.AreEqual(HttpStatusCode.NotFound, put.StatusCode);
            using var delete = await host.SendAsync(HttpMethod.Delete, asset + "/subtitles/s4/sync");
            Assert.AreEqual(HttpStatusCode.NotFound, delete.StatusCode);
            Assert.AreEqual(-600_000, await host.ScalarAsync("SELECT \"OffsetMs\" FROM \"PlaybackSubtitleSync\""));
        }

        [TestMethod]
        public void Fonts_AreKeptUpToTheSizeCaps()
        {
            Assert.IsTrue(PlaybackFonts.Fits(PlaybackFonts.MaximumFontBytes, 0));
            Assert.IsFalse(PlaybackFonts.Fits(PlaybackFonts.MaximumFontBytes + 1, 0));
            Assert.IsFalse(PlaybackFonts.Fits(0, 0));
            Assert.IsTrue(PlaybackFonts.Fits(1, PlaybackFonts.MaximumTotalFontBytes - 1));
            Assert.IsFalse(PlaybackFonts.Fits(2, PlaybackFonts.MaximumTotalFontBytes - 1));
        }

        [TestMethod]
        public async Task Fonts_OfAFileTheAccountMayNotOpen_AreRefused()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            using var tools = new LibraryTests.TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, tools.Path);
            var asset = "/api/v1/playback/assets/" + await CreateFilmAsync(host, storage.Path);
            await RemoveAccessAsync(host, 41);

            using var list = await host.SendAsync(HttpMethod.Get, asset + "/fonts");
            Assert.AreEqual(HttpStatusCode.NotFound, list.StatusCode);
            using var font = await host.SendAsync(HttpMethod.Get, asset + "/fonts/8");
            Assert.AreEqual(HttpStatusCode.NotFound, font.StatusCode);
        }

        [TestMethod]
        public void RememberedChoice_TellsForcedAndStyledApart_AndMissesAnUnknownLanguage()
        {
            PlaybackChoiceTrack[] tracks =
            [
                new("s2", MediaTrackType.Subtitle, "ger", false, true),
                new("s3", MediaTrackType.Subtitle, "de", false, false),
                new("s4", MediaTrackType.Subtitle, "deu", false, false, true)
            ];
            Assert.AreEqual("s3", PlaybackTracks.ChooseRemembered(tracks, "de", false, false)?.Key);
            Assert.AreEqual("s4", PlaybackTracks.ChooseRemembered(tracks, "de", false, true)?.Key);
            Assert.AreEqual("s2", PlaybackTracks.ChooseRemembered(tracks, "de", true, true)?.Key);
            Assert.AreEqual("s4", PlaybackTracks.ChooseRemembered(tracks, "de", false, false, "s3")?.Key);
            Assert.IsNull(PlaybackTracks.ChooseRemembered(tracks, "fr", false, false));
        }

        [TestMethod]
        public async Task Choice_IsRememberedForEveryEpisode_OffIncluded_AndFallsBackWithoutTheLanguage()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            using var tools = new LibraryTests.TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, tools.Path);
            var assetId = await CreateFilmAsync(host, storage.Path);
            var asset = "/api/v1/playback/assets/" + assetId;
            // A second episode of the same work: French and German embedded text, and one with English only.
            await host.Fixture.RunSqlAsync($$"""
                INSERT INTO "WorkUnits" ("Id", "WorkId", "WorkUnitTypeId", "Number") SELECT episode, "WorkId", 2, episode - 9800 FROM "MediaAssets", (VALUES (9801), (9802)) AS wanted (episode) WHERE "MediaAssets"."Id" = {{assetId}};
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "WorkUnitId", "MediaAssetTypeId") SELECT "Id", "WorkId", (SELECT "WorkVersionId" FROM "MediaAssets" WHERE "Id" = {{assetId}}), "Id", 1 FROM "WorkUnits" WHERE "Id" IN (9801, 9802);
                INSERT INTO "StoredFiles" ("Id", "LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MediaAssetId") SELECT 9801, "Id", 'next.mkv', 1, now(), now(), 9801 FROM "LibraryRoots";
                INSERT INTO "StoredFiles" ("Id", "LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MediaAssetId") SELECT 9802, "Id", 'last.mkv', 1, now(), now(), 9802 FROM "LibraryRoots";
                INSERT INTO "MediaTracks" ("StoredFileId", "StreamIndex", "MediaTrackTypeId", "Codec", "Language", "IsDefault", "IsForced") VALUES
                    (9801, 1, 2, 'aac', 'eng', TRUE, FALSE), (9801, 2, 3, 'subrip', 'ger', FALSE, TRUE), (9801, 3, 3, 'subrip', 'ger', FALSE, FALSE), (9801, 4, 3, 'ass', 'ger', FALSE, FALSE),
                    (9801, 5, 3, 'subrip', 'eng', FALSE, FALSE), (9802, 1, 2, 'aac', 'eng', TRUE, FALSE), (9802, 2, 3, 'subrip', 'eng', TRUE, FALSE);
                """);
            var german = (await TracksAsync(host, asset)).Single(track => track.Key.StartsWith('f')).Key;
            const string next = "/api/v1/playback/assets/9801";
            const string last = "/api/v1/playback/assets/9802";
            var preferred = Selected(await TracksAsync(host, last));

            await ChooseAsync(host, asset, german, "s3");
            Assert.AreEqual(("s3", "s5"), Selected(await TracksAsync(host, next)));
            Assert.AreEqual((preferred.Item1, "s2"), Selected(await TracksAsync(host, last)));

            await ChooseAsync(host, next, "s4");
            Assert.AreEqual(("s4", null), Selected(await TracksAsync(host, next)));
            await ChooseAsync(host, next, "s2");
            Assert.AreEqual(("s2", null), Selected(await TracksAsync(host, next)));
            await ChooseAsync(host, next, null);
            Assert.AreEqual((null, null), Selected(await TracksAsync(host, next)));
            Assert.AreEqual((null, null), Selected(await TracksAsync(host, last)));

            using var unknown = await host.SendAsync(HttpMethod.Put, next + "/subtitle-choice", new SubtitleChoiceDataV1("s1"));
            Assert.AreEqual(HttpStatusCode.NotFound, unknown.StatusCode);

            await SignInAsync(host, "b@example.test");
            await RemoveAccessAsync(host, 42);
            foreach (var data in new[] { new SubtitleChoiceDataV1(null), new SubtitleChoiceDataV1("s3") })
            {
                using var refused = await host.SendAsync(HttpMethod.Put, next + "/subtitle-choice", data);
                Assert.AreEqual(HttpStatusCode.NotFound, refused.StatusCode);
            }

            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"PlaybackSubtitleChoice\""));
        }

        [TestMethod]
        public async Task PictureTracks_AreMarked_AndOnlyTheyHavePictures()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            using var tools = new LibraryTests.TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, tools.Path);
            var asset = "/api/v1/playback/assets/" + await CreateFilmAsync(host, storage.Path);

            var tracks = await TracksAsync(host, asset);
            CollectionAssert.AreEqual(new[] { "s4" }, tracks.Where(track => track.IsPicture).Select(track => track.Key).ToArray());
            Assert.IsFalse(tracks.Single(track => track.Key == "s4").IsSupported);
            foreach (var key in new[] { "s1", "s3", tracks.Single(track => track.Key.StartsWith('f')).Key })
            {
                using var refused = await host.SendAsync(HttpMethod.Get, asset + "/subtitles/" + key + "/pictures");
                Assert.AreEqual(HttpStatusCode.NotFound, refused.StatusCode, key);
            }

            await RemoveAccessAsync(host, 41);
            using var hidden = await host.SendAsync(HttpMethod.Get, asset + "/subtitles/s4/pictures");
            Assert.AreEqual(HttpStatusCode.NotFound, hidden.StatusCode);
        }

        [TestMethod]
        public async Task Pictures_OfAPgsTrack_ArriveAsMatroskaWithTheirTiming()
        {
            // Opt-in: JULARR_TEST_FFMPEG names an ffmpeg executable; ffprobe stands beside it.
            if (Environment.GetEnvironmentVariable("JULARR_TEST_FFMPEG") is not { Length: > 0 } ffmpeg)
            {
                Assert.Inconclusive("JULARR_TEST_FFMPEG is not configured.");
                return;
            }

            var ffprobe = Path.Combine(Path.GetDirectoryName(ffmpeg)!, OperatingSystem.IsWindows() ? "ffprobe.exe" : "ffprobe");
            using var storage = new LibraryTests.TemporaryDirectory();
            using var tools = new LibraryTests.TemporaryDirectory();
            var sup = Path.Combine(tools.Path, "cue.sup");
            File.WriteAllBytes(sup, PgsCue(startSeconds: 0, endSeconds: 1));
            var mkv = Path.Combine(tools.Path, "clip.mkv");
            await RunAsync(ffmpeg, "-hide_banner", "-loglevel", "error", "-y", "-f", "lavfi", "-i", "color=c=black:s=64x64:d=4", "-itsoffset", "2", "-i", sup,
                "-map", "0:v", "-map", "1:s", "-c:v", "mpeg4", "-c:s", "copy", mkv);

            await using var host = await LibraryTests.CreateHostAsync(storage.Path, razor: true, settings: new Dictionary<string, string>
            {
                ["Media:FfmpegPath"] = ffmpeg,
                ["Media:FfprobePath"] = "",
                ["Media:TranscodeCachePath"] = Path.Combine(tools.Path, "cache")
            });
            var assetId = await CreateFilmAsync(host, storage.Path);
            File.Copy(mkv, Directory.GetFiles(storage.Path, "Film.mp4", SearchOption.AllDirectories).Single(), true);
            await host.Fixture.RunSqlAsync("DELETE FROM \"MediaTracks\" WHERE \"StreamIndex\" <> 4; UPDATE \"MediaTracks\" SET \"StreamIndex\" = 1");

            using var pictures = await host.SendAsync(HttpMethod.Get, "/api/v1/playback/assets/" + assetId + "/subtitles/s1/pictures");
            Assert.AreEqual(HttpStatusCode.OK, pictures.StatusCode, await pictures.Content.ReadAsStringAsync());
            Assert.AreEqual("video/x-matroska", pictures.Content.Headers.ContentType!.MediaType);
            var result = Path.Combine(tools.Path, "result.mks");
            await File.WriteAllBytesAsync(result, await pictures.Content.ReadAsByteArrayAsync());
            var facts = await RunAsync(ffprobe, "-v", "error", "-show_entries", "stream=codec_name:packet=pts_time", "-of", "compact", result);
            StringAssert.Contains(facts, "codec_name=hdmv_pgs_subtitle");
            StringAssert.Contains(facts, "pts_time=2.0");
            StringAssert.Contains(facts, "pts_time=3.0");
        }

        private static async Task<string> RunAsync(string tool, params string[] arguments)
        {
            var start = new global::System.Diagnostics.ProcessStartInfo(tool, arguments) { RedirectStandardOutput = true };
            using var process = global::System.Diagnostics.Process.Start(start)!;
            var output = await process.StandardOutput.ReadToEndAsync();
            await process.WaitForExitAsync();
            Assert.AreEqual(0, process.ExitCode, tool);
            return output;
        }

        // One white 8 by 2 picture cue in the PGS stream format (.sup): a display set that shows it and one that clears it.
        private static byte[] PgsCue(int startSeconds, int endSeconds)
        {
            var bytes = new List<byte>();
            void Segment(int seconds, byte type, params byte[] data)
            {
                var clock = seconds * 90_000;
                bytes.AddRange([(byte)'P', (byte)'G', (byte)(clock >> 24), (byte)(clock >> 16), (byte)(clock >> 8), (byte)clock, 0, 0, 0, 0, type, (byte)(data.Length >> 8), (byte)data.Length]);
                bytes.AddRange(data);
            }

            byte[] window = [1, 0, 0, 4, 0, 4, 0, 8, 0, 2];
            Segment(startSeconds, 0x16, 0, 64, 0, 64, 0x10, 0, 0, 0x80, 0, 0, 1, 0, 0, 0, 0, 0, 4, 0, 4);
            Segment(startSeconds, 0x17, window);
            Segment(startSeconds, 0x14, 0, 0, 1, 235, 128, 128, 255);
            byte[] line = [0, 0x88, 1, 0, 0];
            Segment(startSeconds, 0x15, [0, 0, 0, 0xC0, 0, 0, (byte)(4 + 2 * line.Length), 0, 8, 0, 2, .. line, .. line]);
            Segment(startSeconds, 0x80);
            Segment(endSeconds, 0x16, 0, 64, 0, 64, 0x10, 0, 1, 0, 0, 0, 0);
            Segment(endSeconds, 0x17, window);
            Segment(endSeconds, 0x80);
            return [.. bytes];
        }

        private static async Task ChooseAsync(Host host, string asset, string? key, string? secondKey = null)
        {
            using var saved = await host.SendAsync(HttpMethod.Put, asset + "/subtitle-choice", new SubtitleChoiceDataV1(key, secondKey));
            Assert.AreEqual(HttpStatusCode.OK, saved.StatusCode, await saved.Content.ReadAsStringAsync());
        }

        private static (string?, string?) Selected(IEnumerable<PlaybackTrackV1> tracks) => (
            tracks.SingleOrDefault(track => track.IsSelected && track.MediaTrackTypeId == MediaTrackType.Subtitle)?.Key,
            tracks.SingleOrDefault(track => track.IsSecond)?.Key);

        private static (int, decimal) Timing(IEnumerable<PlaybackTrackV1> tracks, string key)
        {
            var track = tracks.Single(item => item.Key == key);
            return (track.OffsetMs, track.Tempo);
        }

        // An ffmpeg that exists as a file makes embedded tracks playable; nothing here runs it.
        private static async Task<Host> CreateHostAsync(string storagePath, string toolPath)
        {
            var ffmpeg = Path.Combine(toolPath, "ffmpeg");
            File.WriteAllText(ffmpeg, "");
            var host = await LibraryTests.CreateHostAsync(storagePath, razor: true, settings: new Dictionary<string, string>
            {
                ["Media:FfmpegPath"] = ffmpeg,
                ["Media:FfprobePath"] = "",
                ["Media:TranscodeCachePath"] = Path.Combine(toolPath, "cache")
            });
            // The second account of the host signs in with the same test password.
            await host.Fixture.RunSqlAsync("INSERT INTO \"AccountPasswords\" (\"AccountId\", \"PasswordHash\") SELECT 42, \"PasswordHash\" FROM \"AccountPasswords\" WHERE \"AccountId\" = 41");
            return host;
        }

        // A film with English audio, an embedded English text track (s3), German picture track (s4) and a German subtitle file beside it.
        private static async Task<long> CreateFilmAsync(Host host, string storagePath)
        {
            var mountId = await LibraryTests.CreateMountAsync(host);
            var folder = Path.Combine(storagePath, mountId.ToString(global::System.Globalization.CultureInfo.InvariantCulture), "Movies", "Film (2001)");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "Film.mp4"), "jklmnopq");
            File.WriteAllText(Path.Combine(folder, "Film.de.srt"), "1\r\n00:00:01,000 --> 00:00:02,000\r\nHallo\r\n");
            var rootId = await LibraryTests.CreateRootAsync(host, mountId, "Movies", MediaType.Movie);
            await LibraryTests.ScanAsync(host, rootId);
            var fileId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"StoredFiles\" WHERE \"RelativePath\" LIKE '%.mp4'"))!;
            using var assigned = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/library/files/" + fileId + "/assignment", new AssignLibraryFileDataV1(null, "Film", null, null, null));
            var assetId = (await assigned.Content.ReadFromJsonAsync<AssignLibraryFileResultV1>())!.MediaAssetId;
            await host.Fixture.RunSqlAsync($$"""
                UPDATE "StoredFiles" SET "ProbedAt" = now(), "DurationMs" = 13500 WHERE "Id" = {{fileId}};
                INSERT INTO "MediaTracks" ("StoredFileId", "StreamIndex", "MediaTrackTypeId", "Codec", "Language", "IsDefault", "IsForced") VALUES
                    ({{fileId}}, 1, 2, 'aac', 'eng', TRUE, FALSE),
                    ({{fileId}}, 3, 3, 'subrip', 'eng', FALSE, FALSE),
                    ({{fileId}}, 4, 3, 'hdmv_pgs_subtitle', 'ger', FALSE, FALSE);
                """);
            return assetId;
        }

        private static async Task<BaseDataList<PlaybackTrackV1>> TracksAsync(Host host, string asset)
        {
            using var listed = await host.SendAsync(HttpMethod.Get, asset + "/tracks");
            Assert.AreEqual(HttpStatusCode.OK, listed.StatusCode, await listed.Content.ReadAsStringAsync());
            return (await listed.Content.ReadFromJsonAsync<BaseDataList<PlaybackTrackV1>>())!;
        }

        private static async Task SignInAsync(Host host, string email)
        {
            host.Cookies.Clear();
            using var state = await host.SendAsync(HttpMethod.Get, "/api/v1/auth");
            using var login = await host.SendAsync(HttpMethod.Post, "/api/v1/auth/login", new LoginDataV1(email, "test-password-123"));
            Assert.AreEqual(HttpStatusCode.OK, login.StatusCode, await login.Content.ReadAsStringAsync());
        }

        private static Task RemoveAccessAsync(Host host, long accountId) => host.Fixture.RunSqlAsync(
            "INSERT INTO \"ProfileMediaRules\" (\"ProfileId\", \"MediaTypeId\", \"IsBlocked\") SELECT \"Id\", 1, TRUE FROM \"Profiles\" WHERE \"OwnerAccountId\" = "
            + accountId.ToString(global::System.Globalization.CultureInfo.InvariantCulture));
    }
}
