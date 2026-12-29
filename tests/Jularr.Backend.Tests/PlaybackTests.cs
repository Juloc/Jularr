using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Admin.Library.V1;
using Jularr.Backend.Data.Admin.Storage.V1;
using Jularr.Backend.Data.Enums.Account;
using Jularr.Backend.Data.Enums.Library;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Playback;
using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Data.Logic.Playback;
using Jularr.Backend.Data.Public.Authentication.V1;
using Jularr.Backend.Data.System.Media.V1;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Data.User.Playback.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Playback;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.System.Media.V1;
using Jularr.Backend.Service.User.Playback.V1;
using Jularr.Integrations.Logic.Storage;
using Jularr.Integrations.Data.Media;
using Jularr.Integrations.Logic.Media;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class PlaybackTests
    {
        private static readonly StartPlaybackDataV1 Browser = new(["mp4", "webm"], ["h264", "vp9"], ["aac", "opus"]);
        private static readonly StartPlaybackDataV1 Hls = new(["hls", "mp4", "webm"], ["h264", "vp9"], ["aac", "opus"]);

        [TestMethod]
        public async Task DirectPlay_StreamsRangesAndResumesPerProfile()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            var (assetId, workId) = await CreatePlayableAsync(host, storage.Path, wakeOnDemand: false);

            using var item = await host.SendAsync(HttpMethod.Get, "/api/v1/playback/assets/" + assetId);
            Assert.AreEqual(HttpStatusCode.OK, item.StatusCode, await item.Content.ReadAsStringAsync());
            Assert.AreEqual("Film", (await item.Content.ReadFromJsonAsync<PlaybackItemV1>())!.CanonicalTitle);

            // A plan creates the session; opening never completes.
            var plan = await StartAsync(host, assetId);
            Assert.AreEqual(PlaybackModeType.DirectPlay, plan.PlaybackModeTypeId);
            Assert.AreEqual(0L, plan.ResumePositionMs);
            // The plan carries the Owner's buffer and reconnect choices to the player.
            Assert.AreEqual((120, 3), (plan.BufferSeconds, plan.ReconnectSeconds));
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"MediaProgress\""));

            // Authorized range responses.
            using var range = new HttpRequestMessage(HttpMethod.Get, plan.StreamUrl);
            range.Headers.Range = new RangeHeaderValue(2, 5);
            using var partial = await SendAsync(host, range);
            Assert.AreEqual(HttpStatusCode.PartialContent, partial.StatusCode);
            Assert.AreEqual("lmno", await partial.Content.ReadAsStringAsync());
            Assert.AreEqual("video/mp4", partial.Content.Headers.ContentType!.MediaType);

            using var progress = await host.SendAsync(HttpMethod.Put, "/api/v1/playback/sessions/" + plan.PlaybackSessionId, new UpdatePlaybackDataV1(5_000, 60_000, false, false));
            Assert.AreEqual(HttpStatusCode.OK, progress.StatusCode, await progress.Content.ReadAsStringAsync());
            Assert.AreEqual(5_000L, (await StartAsync(host, assetId)).ResumePositionMs);
            using var availability = await host.SendAsync(HttpMethod.Get, "/api/v1/works/" + workId + "/availability");
            var asset = (await availability.Content.ReadFromJsonAsync<PageResult<WorkAvailabilityV1>>())!.Items.Single();
            Assert.AreEqual(5_000L, asset.ResumePositionMs);
            Assert.IsFalse(asset.IsCompleted);

            // Explicit end completes and restarts at zero.
            using var ended = await host.SendAsync(HttpMethod.Put, "/api/v1/playback/sessions/" + plan.PlaybackSessionId, new UpdatePlaybackDataV1(60_000, 60_000, true, true));
            Assert.AreEqual(HttpStatusCode.OK, ended.StatusCode, await ended.Content.ReadAsStringAsync());
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"IsCompleted\" FROM \"MediaProgress\""));
            Assert.AreEqual(0L, (await StartAsync(host, assetId)).ResumePositionMs);
            using var closed = await host.SendAsync(HttpMethod.Put, "/api/v1/playback/sessions/" + plan.PlaybackSessionId, new UpdatePlaybackDataV1(1, null, false, false));
            Assert.AreEqual(HttpStatusCode.NotFound, closed.StatusCode);
            using var stale = await SendAsync(host, new HttpRequestMessage(HttpMethod.Get, plan.StreamUrl));
            Assert.AreEqual(HttpStatusCode.NotFound, stale.StatusCode);

            // Foreign sessions do not stream.
            var other = await StartAsync(host, assetId);
            await host.Fixture.RunSqlAsync("BEGIN; INSERT INTO \"Profiles\" (\"Id\", \"OwnerAccountId\", \"DisplayName\", \"UiLocaleId\") SELECT 900, 41, 'Other', \"UiLocaleId\" FROM \"Profiles\" LIMIT 1; "
                + "INSERT INTO \"AccountProfiles\" (\"AccountId\", \"ProfileId\") VALUES (41, 900); COMMIT;");
            await host.Fixture.RunSqlAsync("UPDATE \"PlaybackSessions\" SET \"ProfileId\" = 900 WHERE \"PublicId\" = '" + other.PlaybackSessionId + "'");
            using var foreign = await SendAsync(host, new HttpRequestMessage(HttpMethod.Get, other.StreamUrl));
            Assert.AreEqual(HttpStatusCode.NotFound, foreign.StatusCode);

            // The Playback module gates every playback service.
            await host.Fixture.RunSqlAsync("UPDATE \"InstanceModules\" SET \"IsEnabled\" = FALSE WHERE \"Key\" = 'Playback'");
            using var disabled = await host.SendAsync(HttpMethod.Post, "/api/v1/playback/assets/" + assetId + "/sessions", Browser);
            Assert.AreEqual(HttpStatusCode.Forbidden, disabled.StatusCode);
        }

        [TestMethod]
        public async Task Start_UnplayableOrSleepingStorage_CreatesNoSession()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            var (assetId, _) = await CreatePlayableAsync(host, storage.Path, wakeOnDemand: true);

            using var conversion = await host.SendAsync(HttpMethod.Post, "/api/v1/playback/assets/" + assetId + "/sessions", new StartPlaybackDataV1(["webm"], ["vp9"], ["opus"]));
            Assert.AreEqual(HttpStatusCode.ServiceUnavailable, conversion.StatusCode);
            StringAssert.Contains(await conversion.Content.ReadAsStringAsync(), "playback_conversion_unavailable");

            // On-demand wake only where the Owner allowed it.
            Directory.Move(Path.Combine(storage.Path, "1", "Movies"), Path.Combine(storage.Path, "1", "Sleeping"));
            using var waking = await host.SendAsync(HttpMethod.Post, "/api/v1/playback/assets/" + assetId + "/sessions", Browser);
            Assert.AreEqual(HttpStatusCode.ServiceUnavailable, waking.StatusCode);
            StringAssert.Contains(await waking.Content.ReadAsStringAsync(), "storage_waking");
            await host.Fixture.RunSqlAsync("UPDATE \"StorageMounts\" SET \"WakeOnDemand\" = FALSE");
            using var offline = await host.SendAsync(HttpMethod.Post, "/api/v1/playback/assets/" + assetId + "/sessions", Browser);
            StringAssert.Contains(await offline.Content.ReadAsStringAsync(), "storage_unavailable");
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"PlaybackSessions\""));
        }

        [TestMethod]
        public async Task Start_DeletedFile_IsCalledMissingAndScannedOnce_AnUnreadableRootIsNot()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            var (assetId, _) = await CreatePlayableAsync(host, storage.Path, wakeOnDemand: true);
            var sessions = "/api/v1/playback/assets/" + assetId + "/sessions";
            const string Scans = "SELECT count(*) FROM \"Operations\" WHERE \"OperationTypeId\" = 1";
            await host.Fixture.RunSqlAsync("UPDATE \"Operations\" SET \"CreatedAt\" = now() - interval '11 minutes'");
            var before = (long)(await host.ScalarAsync(Scans))!;

            File.Delete(Path.Combine(storage.Path, "1", "Movies", "Film (2001)", "Film.mp4"));
            using var missing = await host.SendAsync(HttpMethod.Post, sessions, Browser);
            Assert.AreEqual(HttpStatusCode.NotFound, missing.StatusCode);
            StringAssert.Contains(await missing.Content.ReadAsStringAsync(), "playback_file_missing");
            using var again = await host.SendAsync(HttpMethod.Post, sessions, Browser);
            Assert.AreEqual(HttpStatusCode.NotFound, again.StatusCode);
            Assert.AreEqual(before + 1, await host.ScalarAsync(Scans), "One scan per root in ten minutes.");

            // Without the library folder nothing says the file is gone: the storage may sleep, or be away for good.
            Directory.Move(Path.Combine(storage.Path, "1", "Movies"), Path.Combine(storage.Path, "1", "Sleeping"));
            using var waking = await host.SendAsync(HttpMethod.Post, sessions, Browser);
            StringAssert.Contains(await waking.Content.ReadAsStringAsync(), "storage_waking");
            await host.Fixture.RunSqlAsync("UPDATE \"StorageMounts\" SET \"WakeOnDemand\" = FALSE");
            using var offline = await host.SendAsync(HttpMethod.Post, sessions, Browser);
            Assert.AreEqual(HttpStatusCode.ServiceUnavailable, offline.StatusCode);
            StringAssert.Contains(await offline.Content.ReadAsStringAsync(), "storage_unavailable");
            Assert.AreEqual(before + 1, await host.ScalarAsync(Scans));
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"PlaybackSessions\""));
        }

        [TestMethod]
        public async Task Stream_HangingStorage_HoldsNoDatabaseConnection()
        {
            if (!OperatingSystem.IsLinux())
            {
                Assert.Inconclusive("The storage that never answers is a Linux FIFO.");
                return;
            }

            // A pool of eight: requests that kept their transaction while the storage hangs would leave the others without a connection.
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path, services: collection => collection.AddSingleton(provider =>
                SqlDatabase.Create(new NpgsqlConnectionStringBuilder(provider.GetRequiredService<IConfiguration>()["JULARR_DB"]) { Pooling = true }.ConnectionString,
                    SqlLane.Web, 8, SqlLanes.WebIdleInTransaction, SqlLanes.WebStatementTimeout)));
            var (assetId, _) = await CreatePlayableAsync(host, storage.Path, wakeOnDemand: false);
            var plan = await StartAsync(host, assetId);

            // The file becomes one whose opening never returns, like a NAS that stopped answering.
            var file = Directory.EnumerateFiles(storage.Path, "Film.mp4", SearchOption.AllDirectories).Single();
            File.Delete(file);
            using (var fifo = System.Diagnostics.Process.Start("mkfifo", [file]))
            {
                await fifo.WaitForExitAsync();
                Assert.AreEqual(0, fifo.ExitCode);
            }

            // Sixteen requests at a time wait for the hanging storage, each on one of the connection's own threads; the others hear within seconds that it is busy.
            var requests = Enumerable.Range(0, 50).Select(_ => SendAsync(host, new HttpRequestMessage(HttpMethod.Get, plan.StreamUrl))).ToArray();
            try
            {
                await WaitUntilAsync(() => Task.FromResult(WaitingOnFifo() >= StorageGate.MaximumCalls), "sixteen requests wait for the storage");
                await WaitUntilAsync(() => Task.FromResult(requests.Count(request => request.IsCompleted) == requests.Length - StorageGate.MaximumCalls), "the others are answered");
                Assert.AreEqual(StorageGate.MaximumCalls, WaitingOnFifo());
                CollectionAssert.AreEqual(Enumerable.Repeat("Jularr storage", StorageGate.MaximumCalls).ToArray(), FifoWaiters(), "The connection's own threads wait, never the thread pool's.");
                foreach (var answered in requests.Where(request => request.IsCompleted))
                {
                    var response = await answered;
                    Assert.AreEqual(HttpStatusCode.ServiceUnavailable, response.StatusCode);
                    StringAssert.Contains(await response.Content.ReadAsStringAsync(), "storage_unavailable");
                    Assert.IsNotNull(response.Headers.RetryAfter);
                }

                // None of them holds a connection or an open transaction, and the server still answers.
                await WaitUntilAsync(async () => (long)(await host.ScalarAsync(
                    "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND pid <> pg_backend_pid() AND state <> 'idle'"))! == 0, "no busy connection");
                Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND state LIKE 'idle in transaction%'"));
                using var item = await host.SendAsync(HttpMethod.Get, "/api/v1/playback/assets/" + assetId);
                Assert.AreEqual(HttpStatusCode.OK, item.StatusCode, await item.Content.ReadAsStringAsync());
            }
            finally
            {
                await ReleaseFifoAsync(file, requests);
            }

            foreach (var request in requests)
            {
                (await request).Dispose();
            }
        }

        [TestMethod]
        public async Task Stream_HangingMount_FailsAtTheDeadlineThenAtOnce_WhileOtherMountsServe()
        {
            if (!OperatingSystem.IsLinux())
            {
                Assert.Inconclusive("The storage that never answers is a Linux FIFO.");
                return;
            }

            // A short deadline instead of 35 s; the hanging file is a FIFO nobody writes to.
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            host.Services.GetRequiredService<StorageAccess>().CallTime = TimeSpan.FromSeconds(1);
            var (assetId, _) = await CreatePlayableAsync(host, storage.Path, wakeOnDemand: false);
            var plan = await StartAsync(host, assetId);
            var otherMountId = await LibraryTests.CreateMountAsync(host);
            Directory.CreateDirectory(Path.Combine(storage.Path, otherMountId.ToString(), "Music"));
            var file = Directory.EnumerateFiles(storage.Path, "Film.mp4", SearchOption.AllDirectories).Single();
            File.Delete(file);
            using (var fifo = System.Diagnostics.Process.Start("mkfifo", [file]))
            {
                await fifo.WaitForExitAsync();
                Assert.AreEqual(0, fifo.ExitCode);
            }

            var requests = new List<Task<HttpResponseMessage>>();
            try
            {
                // The first request fails at the deadline and tells the player to try again in 30 s.
                var started = System.Diagnostics.Stopwatch.GetTimestamp();
                requests.Add(SendAsync(host, new HttpRequestMessage(HttpMethod.Get, plan.StreamUrl)));
                using var first = await requests[^1];
                Assert.AreEqual(HttpStatusCode.ServiceUnavailable, first.StatusCode, await first.Content.ReadAsStringAsync());
                StringAssert.Contains(await first.Content.ReadAsStringAsync(), "storage_unavailable");
                Assert.AreEqual(TimeSpan.FromSeconds(30), first.Headers.RetryAfter?.Delta);
                Assert.IsGreaterThanOrEqualTo(TimeSpan.FromSeconds(1), System.Diagnostics.Stopwatch.GetElapsedTime(started));

                // The next one does not wait for the storage at all.
                started = System.Diagnostics.Stopwatch.GetTimestamp();
                requests.Add(SendAsync(host, new HttpRequestMessage(HttpMethod.Get, plan.StreamUrl)));
                using var next = await requests[^1];
                Assert.IsLessThan(TimeSpan.FromMilliseconds(500), System.Diagnostics.Stopwatch.GetElapsedTime(started));
                Assert.AreEqual(HttpStatusCode.ServiceUnavailable, next.StatusCode);
                Assert.IsNotNull(next.Headers.RetryAfter?.Delta);
                Assert.AreEqual(1, WaitingOnFifo());

                // Another connection still answers.
                using var browse = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/storage/mounts/" + otherMountId + "/directories", new ReadStorageDirectoriesDataV1(""));
                Assert.AreEqual(HttpStatusCode.OK, browse.StatusCode, await browse.Content.ReadAsStringAsync());
                StringAssert.Contains(await browse.Content.ReadAsStringAsync(), "Music");
            }
            finally
            {
                await ReleaseFifoAsync(file, [.. requests]);
            }
        }

        // The storage answers again: a writer lets every waiting open through, and closing it ends the file.
        private static async Task ReleaseFifoAsync(string file, Task[] requests)
        {
            for (var attempt = 0; attempt < 100 && WaitingOnFifo() > 0; attempt++)
            {
                new FileStream(file, FileMode.Open, FileAccess.ReadWrite).Dispose();
                await Task.WhenAny(Task.WhenAll(requests), Task.Delay(100));
            }
        }

        // Threads of this process the kernel holds in a FIFO's open until a writer comes; the runtime's own debugger pipe waits there too and is not counted.
        private static int WaitingOnFifo() => FifoWaiters().Length;

        private static string[] FifoWaiters() => [.. Directory.EnumerateDirectories("/proc/self/task").Select(task =>
        {
            try
            {
                return File.ReadAllText(Path.Combine(task, "wchan")) == "wait_for_partner" ? File.ReadAllText(Path.Combine(task, "comm")).TrimEnd('\n') : null;
            }
            catch (IOException)
            {
                return null;
            }
        }).OfType<string>().Where(name => name != ".NET DebugPipe")];

        private static async Task WaitUntilAsync(Func<Task<bool>> condition, string what)
        {
            var deadline = DateTime.UtcNow.AddSeconds(30);
            while (!await condition())
            {
                Assert.IsTrue(DateTime.UtcNow < deadline, "Timed out waiting until " + what + ".");
                await Task.Delay(50);
            }
        }

        [TestMethod]
        public async Task Razor_DetailsAndPlayer_OfferCanonicalPlayback()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path, razor: true);
            var (assetId, workId) = await CreatePlayableAsync(host, storage.Path, wakeOnDemand: false);

            using var details = await host.SendAsync(HttpMethod.Get, "/Details/" + workId);
            var html = await details.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, details.StatusCode, html);
            StringAssert.Contains(html, "href=\"/Player/" + assetId + "\"");

            // The page carries identity, never a file path.
            using var player = await host.SendAsync(HttpMethod.Get, "/Player/" + assetId);
            html = await player.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, player.StatusCode, html);
            StringAssert.Contains(html, "data-start-url=\"/api/v1/playback/assets/" + assetId + "/sessions\"");
            StringAssert.Contains(html, ">Film</h1>");
            Assert.IsFalse(html.Contains("Film.mp4", StringComparison.Ordinal));
        }

        // A song has no picture: the album's cover and the song's title stand in the player, the way out is a Close button, and an album with many tracks lists them all.
        [TestMethod]
        public async Task Razor_PlayerForASong_ShowsTheAlbumCover_AndCloseInsteadOfBack()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path, razor: true);
            var rootId = await LibraryTests.CreateRootAsync(host, await LibraryTests.CreateMountAsync(host), "Music", MediaType.Music);
            await host.Fixture.RunSqlAsync($$"""
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle", "ReleaseYear") VALUES (9301, 6, 'Example Album', 2019);
                INSERT INTO "WorkMetadataFacts" ("WorkId", "FactKey", "Value", "IsManual") VALUES (9301, 'Poster', 'https://coverartarchive.org/release-group/cover.jpg', TRUE);
                INSERT INTO "WorkUnits" ("WorkId", "WorkUnitTypeId", "Number", "Title", "DiscNumber") SELECT 9301, 5, number, 'Song ' || number, 1 + number / 31 FROM generate_series(1, 60) AS number;
                INSERT INTO "WorkEditions" ("WorkId") VALUES (9301);
                INSERT INTO "WorkVersions" ("WorkId", "WorkEditionId") SELECT "WorkId", "Id" FROM "WorkEditions";
                INSERT INTO "MediaAssets" ("WorkId", "WorkVersionId", "WorkUnitId", "MediaAssetTypeId") SELECT unit."WorkId", version."Id", unit."Id", 2 FROM "WorkUnits" AS unit JOIN "WorkVersions" AS version ON version."WorkId" = unit."WorkId";
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MediaAssetId") SELECT {{rootId}}, asset."Id" || '.flac', 100, now(), now(), asset."Id" FROM "MediaAssets" AS asset;
                """);
            var second = (long)(await host.ScalarAsync("SELECT asset.\"Id\" FROM \"MediaAssets\" AS asset JOIN \"WorkUnits\" AS unit ON unit.\"Id\" = asset.\"WorkUnitId\" WHERE unit.\"Number\" = 2"))!;

            using var player = await host.SendAsync(HttpMethod.Get, "/Player/" + second);
            var html = await player.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, player.StatusCode, html);
            StringAssert.Contains(html, "class=\"player player--audio\"");
            StringAssert.Contains(html, "data-address=\"/Player/" + second + "\"");
            StringAssert.Contains(html, "class=\"player__cover\"");
            // The cover is the album's, through Jularr's own cover address, and a stand-in with a music note replaces it where it cannot be loaded.
            StringAssert.Contains(html, "src=\"/api/v1/covers/external?u=https%3A%2F%2Fcoverartarchive.org%2Frelease-group%2Fcover.jpg");
            StringAssert.Contains(html, "data-no-cover=\"music\"");
            StringAssert.Contains(html, ">Song 2</h1>");
            StringAssert.Contains(html, "data-action=\"close\" aria-label=\"Close\"");
            Assert.IsFalse(html.Contains("aria-label=\"Back\"", StringComparison.Ordinal), "Closing the player is an X, not a back arrow.");

            // Every one of the 60 tracks is listed, in one page, and each plays on from its own file.
            using var details = await host.SendAsync(HttpMethod.Get, "/Details/9301?tab=tracks");
            var list = await details.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, details.StatusCode, list);
            Assert.AreEqual(60, Regex.Matches(list, "<a [^>]*href=\"/Player/\\d+\"[^>]*aria-label=\"Play\"").Count, "The tracks of a long album are not cut after the first page.");
        }

        // A phone held upright shows title, the episode line, a short summary and the following episodes under the small picture; the page carries them for every layout and the style hides them elsewhere.
        [TestMethod]
        public async Task Razor_PlayerForAnEpisode_CarriesTitleSummaryAndUpNextForPhonePortrait()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path, razor: true);
            var rootId = await LibraryTests.CreateRootAsync(host, await LibraryTests.CreateMountAsync(host), "Series", MediaType.Series);
            await host.Fixture.RunSqlAsync($$"""
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (9401, 2, 'Example Show');
                INSERT INTO "WorkUnits" ("Id", "WorkId", "WorkUnitTypeId", "Number") VALUES (9410, 9401, 1, 1);
                INSERT INTO "WorkUnits" ("WorkId", "ParentWorkUnitId", "WorkUnitTypeId", "Number", "Title", "Overview")
                SELECT 9401, 9410, 2, number, 'Chapter ' || number, 'Summary of episode ' || number FROM generate_series(1, 4) AS number;
                INSERT INTO "WorkEditions" ("WorkId") VALUES (9401);
                INSERT INTO "WorkVersions" ("WorkId", "WorkEditionId") SELECT "WorkId", "Id" FROM "WorkEditions";
                INSERT INTO "MediaAssets" ("WorkId", "WorkVersionId", "WorkUnitId", "MediaAssetTypeId") SELECT unit."WorkId", version."Id", unit."Id", 1 FROM "WorkUnits" AS unit JOIN "WorkVersions" AS version ON version."WorkId" = unit."WorkId" WHERE unit."WorkUnitTypeId" = 2;
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MediaAssetId") SELECT {{rootId}}, asset."Id" || '.mp4', 100, now(), now(), asset."Id" FROM "MediaAssets" AS asset;
                """);
            var assets = (long[])(await host.ScalarAsync("SELECT array_agg(asset.\"Id\" ORDER BY unit.\"Number\") FROM \"MediaAssets\" AS asset JOIN \"WorkUnits\" AS unit ON unit.\"Id\" = asset.\"WorkUnitId\""))!;

            using var player = await host.SendAsync(HttpMethod.Get, "/Player/" + assets[1]);
            var html = await player.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, player.StatusCode, html);
            var about = html[html.IndexOf("class=\"player__about\"", StringComparison.Ordinal)..];
            StringAssert.Contains(about, ">Example Show</h2>");
            StringAssert.Contains(about, "player__about-context");
            StringAssert.Contains(about, "Summary of episode 2");

            // The episodes after this one follow, nearest first; earlier ones and this one do not.
            StringAssert.Contains(about, "Up next");
            Assert.AreEqual(1, Regex.Matches(about, "class=\"player__upnext\"").Count);
            Assert.IsTrue(about.IndexOf("/Player/" + assets[2], StringComparison.Ordinal) < about.IndexOf("/Player/" + assets[3], StringComparison.Ordinal));
            Assert.IsFalse(about.Contains("href=\"/Player/" + assets[0] + "\"", StringComparison.Ordinal), about);
            Assert.IsFalse(about.Contains("href=\"/Player/" + assets[1] + "\"", StringComparison.Ordinal));

            // The last episode has nothing after it, so no list.
            using var last = await host.SendAsync(HttpMethod.Get, "/Player/" + assets[3]);
            Assert.IsFalse((await last.Content.ReadAsStringAsync()).Contains("Up next", StringComparison.Ordinal));
        }

        [TestMethod]
        [DataRow("mp4", "h264", "aac", null)]
        [DataRow("mkv", "h264", "aac", PlaybackModeType.Remux)]
        [DataRow("mp4", "hevc", "aac", PlaybackModeType.Transcode)]
        [DataRow("mp4", "h264", "dts", PlaybackModeType.Transcode)]
        public void Plan_ClientCapabilities_ChooseLeastWork(string container, string video, string audio, PlaybackModeType? expected)
        {
            var tracks = new[] { new PlaybackTrackData(0, MediaTrackType.Video, video, true), new PlaybackTrackData(1, MediaTrackType.Audio, audio, true) };
            var direct = PlaybackLogic.CanPlayDirectly(container, tracks, Hls.Containers.ToHashSet(), Hls.VideoCodecs.ToHashSet(), Hls.AudioCodecs.ToHashSet());
            var conversion = PlaybackLogic.PlanConversion(tracks, Hls.Containers.ToHashSet(), Hls.VideoCodecs.ToHashSet(), Hls.AudioCodecs.ToHashSet());
            Assert.AreEqual(expected, direct ? null : conversion?.PlaybackModeTypeId);
            Assert.AreEqual(video == "h264", conversion?.CopyVideo ?? true);

            // Without HLS or H.264 there is nothing to convert to.
            Assert.IsNull(PlaybackLogic.PlanConversion(tracks, Browser.Containers.ToHashSet(), Browser.VideoCodecs.ToHashSet(), Browser.AudioCodecs.ToHashSet()));
            Assert.IsNull(PlaybackLogic.PlanConversion(tracks, Hls.Containers.ToHashSet(), new HashSet<string> { "vp9" }, Hls.AudioCodecs.ToHashSet()));
        }

        [TestMethod]
        // The chosen track, its channels, the device's codecs and channels, then what a conversion does with the sound.
        [DataRow("ac3", 6, "ac3", 6, false, true, "aac", 2)]
        [DataRow("eac3", 6, "ac3,eac3", 8, false, true, "aac", 2)]
        [DataRow("eac3", 8, "ac3,eac3", 6, false, false, "ac3", 6)]
        [DataRow("dts", 6, "ac3", 6, false, false, "ac3", 6)]
        [DataRow("truehd", 8, "ac3", 8, false, false, "ac3", 6)]
        [DataRow("dts", 8, "", 8, false, false, "aac", 6)]
        [DataRow("dts", 6, "ac3", 4, false, false, "ac3", 4)]
        [DataRow("aac", 6, "", 6, false, true, "aac", 2)]
        [DataRow("aac", 6, "ac3", 6, false, false, "ac3", 6)]
        [DataRow("aac", 8, "", 8, false, false, "aac", 6)]
        [DataRow("ac3", 2, "ac3", 6, false, false, "aac", 2)]
        [DataRow("dts", 2, "ac3", 6, false, false, "aac", 2)]
        [DataRow("ac3", 6, "ac3", 6, true, false, "ac3", 6)]
        [DataRow("aac", 6, "", 6, true, false, "aac", 6)]
        // Without the field, or with two, everything is as before.
        [DataRow("ac3", 6, "ac3", 2, false, false, "aac", 2)]
        [DataRow("dts", 6, "ac3", 2, false, false, "aac", 2)]
        [DataRow("aac", 6, "ac3", 2, false, true, "aac", 2)]
        public void Plan_SurroundSound_StaysForADeviceThatTakesIt(string codec, int channels, string deviceCodecs, int maxChannels, bool synced, bool copied, string encoder, int encodedChannels)
        {
            var tracks = new[] { new PlaybackTrackData(0, MediaTrackType.Video, "h264", true), new PlaybackTrackData(1, MediaTrackType.Audio, "aac", true, channels: 2),
                new PlaybackTrackData(2, MediaTrackType.Audio, codec, false, channels: channels) };
            var codecs = Hls.AudioCodecs.Concat(deviceCodecs.Split(',', StringSplitOptions.RemoveEmptyEntries)).ToHashSet();
            var conversion = PlaybackLogic.PlanConversion(tracks, Hls.Containers.ToHashSet(), Hls.VideoCodecs.ToHashSet(), codecs, 2, maxAudioChannels: maxChannels, synced: synced)!;
            Assert.AreEqual(copied, conversion.CopyAudio);
            Assert.AreEqual(encoder, conversion.AudioEncoder);
            Assert.AreEqual(encodedChannels, conversion.AudioChannels);
            Assert.AreEqual(copied ? PlaybackModeType.Remux : PlaybackModeType.Transcode, conversion.PlaybackModeTypeId);
            int? rate = copied ? null : encodedChannels <= 2 ? 192 : encoder == "ac3" ? 640 : 448;
            Assert.AreEqual(rate, conversion.AudioKilobits);
        }

        [TestMethod]
        public void Subtitle_DrawingsAreNotShownAsWords()
        {
            // What FFmpeg makes of an ASS file: a drawing alone, words, a drawing before words, a drawing in tags and one on its own line.
            const string vtt = "WEBVTT\n\n00:01.000 --> 00:05.000\nm -120 -100 l 2080 -100 2080 1260 -120 1260\n\n00:01.000 --> 00:05.000\nANINAR OF EREBUS\n\n"
                + "00:06.000 --> 00:08.000\nm 0 0 b 1.5 2 3 4 5 6Hallo\nWelt\n\n00:09.000 --> 00:10.000\n<i>m 0 0 l 5 5</i>\n\n00:11.000 --> 00:12.000\nm 0 0 l 5 5 c\nEnde\n";
            Assert.AreEqual(
                "WEBVTT\n\n00:01.000 --> 00:05.000\nANINAR OF EREBUS\n\n00:06.000 --> 00:08.000\nHallo\nWelt\n\n00:11.000 --> 00:12.000\nEnde\n",
                PlaybackTracks.WithoutDrawings(vtt));

            const string words = "WEBVTT\n\n00:01.000 --> 00:02.000\nIch bin 5 m 20 groß, 100 m 10 5 Sekunden\n";
            Assert.AreEqual(words, PlaybackTracks.WithoutDrawings(words));
        }

        [TestMethod]
        public void Tracks_SidecarNamesAndSubRip_BecomeLanguagesAndWebVtt()
        {
            Assert.AreEqual(("de", true), PlaybackTracks.Describe("Film (2001)/Film.de.forced.srt"));
            Assert.AreEqual(("pt-br", false), PlaybackTracks.Describe("Film.pt-br.sdh.srt"));
            Assert.IsTrue(PlaybackTracks.IsForTheHardOfHearing("Film.en.SDH.srt"));
            Assert.IsTrue(PlaybackTracks.IsForTheHardOfHearing("Film.cc.de.ass"));
            Assert.IsFalse(PlaybackTracks.IsForTheHardOfHearing("Film.hi.srt"));
            Assert.IsFalse(PlaybackTracks.IsForTheHardOfHearing("Sdh.de.srt"));
            Assert.AreEqual(((string?)null, false), PlaybackTracks.Describe("Film (2001)/Film.srt"));
            Assert.AreEqual(((string?)null, false), PlaybackTracks.Describe("Film.The.Cut.srt"));
            StringAssert.Contains(PlaybackTracks.SrtToVtt("1\n0:00:01,000 --> 0:00:02,000\nHi\n"), "00:00:01.000 --> 00:00:02.000");
            Assert.AreEqual("WEBVTT\n\n1\n00:00:01.000 --> 00:00:02.500\nHallo\n", PlaybackTracks.SrtToVtt("\uFEFF1\r\n00:00:01,000 --> 00:00:02,500\r\nHallo\r\n"));
            Assert.AreEqual(((int?)3, (long?)null), PlaybackTracks.ParseKey("s3"));
            Assert.AreEqual(((int?)null, (long?)12), PlaybackTracks.ParseKey("f12"));
            Assert.ThrowsExactly<KeyNotFoundException>(() => PlaybackTracks.ParseKey("x1"));
            Assert.AreEqual("Grüße", PlaybackTracks.Decode(System.Text.Encoding.Latin1.GetBytes("Grüße")));

            // Another audio track never plays directly; its conversion maps that track.
            var tracks = new[] { new PlaybackTrackData(0, MediaTrackType.Video, "h264", true), new PlaybackTrackData(1, MediaTrackType.Audio, "aac", true),
                new PlaybackTrackData(2, MediaTrackType.Audio, "aac", false) };
            Assert.IsTrue(PlaybackLogic.CanPlayDirectly("mp4", tracks, Hls.Containers.ToHashSet(), Hls.VideoCodecs.ToHashSet(), Hls.AudioCodecs.ToHashSet(), 1));
            Assert.IsFalse(PlaybackLogic.CanPlayDirectly("mp4", tracks, Hls.Containers.ToHashSet(), Hls.VideoCodecs.ToHashSet(), Hls.AudioCodecs.ToHashSet(), 2));
            var conversion = PlaybackLogic.PlanConversion(tracks, Hls.Containers.ToHashSet(), Hls.VideoCodecs.ToHashSet(), Hls.AudioCodecs.ToHashSet(), 2)!;
            Assert.AreEqual(2, conversion.AudioStreamIndex);
            Assert.AreEqual(PlaybackModeType.Remux, conversion.PlaybackModeTypeId);
        }

        [TestMethod]
        public async Task Tracks_ListAudioAndSubtitlesAndServeSubRipAsWebVtt()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            using var cache = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path, razor: true, settings: new Dictionary<string, string>
            {
                ["Media:FfmpegPath"] = Path.Combine(cache.Path, "missing-ffmpeg"),
                ["Media:TranscodeCachePath"] = cache.Path
            });
            var mountId = await LibraryTests.CreateMountAsync(host);
            var folder = Path.Combine(storage.Path, mountId.ToString(System.Globalization.CultureInfo.InvariantCulture), "Movies", "Film (2001)");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "Film.mp4"), "jklmnopq");
            File.WriteAllText(Path.Combine(folder, "Film.de.forced.srt"), "1\r\n00:00:01,000 --> 00:00:02,000\r\nGrüße\r\n");
            File.WriteAllText(Path.Combine(folder, "Film.en.ass"), "[Script Info]");
            var rootId = await LibraryTests.CreateRootAsync(host, mountId, "Movies", MediaType.Movie);
            await LibraryTests.ScanAsync(host, rootId);
            var fileId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"StoredFiles\" WHERE \"RelativePath\" LIKE '%.mp4'"))!;
            using var assigned = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/library/files/" + fileId + "/assignment", new AssignLibraryFileDataV1(null, "Film", null, null, null));
            var assetId = (await assigned.Content.ReadFromJsonAsync<AssignLibraryFileResultV1>())!.MediaAssetId;
            await host.Fixture.RunSqlAsync($$"""
                UPDATE "StoredFiles" SET "ProbedAt" = now(), "DurationMs" = 13500 WHERE "Id" = {{fileId}};
                INSERT INTO "MediaTracks" ("StoredFileId", "StreamIndex", "MediaTrackTypeId", "Codec", "Language", "Title", "Channels", "IsDefault", "IsForced") VALUES
                    ({{fileId}}, 0, 1, 'h264', NULL, NULL, NULL, TRUE, FALSE),
                    ({{fileId}}, 1, 2, 'aac', 'eng', NULL, 6, TRUE, FALSE),
                    ({{fileId}}, 2, 2, 'aac', 'ger', 'Kommentar', 2, FALSE, FALSE),
                    ({{fileId}}, 3, 3, 'subrip', 'eng', NULL, NULL, FALSE, FALSE),
                    ({{fileId}}, 4, 3, 'hdmv_pgs_subtitle', 'ger', NULL, NULL, FALSE, FALSE);
                """);

            // Streams first, then the subtitle files beside the film; image subtitles are listed but unsupported.
            using var listed = await host.SendAsync(HttpMethod.Get, "/api/v1/playback/assets/" + assetId + "/tracks");
            Assert.AreEqual(HttpStatusCode.OK, listed.StatusCode, await listed.Content.ReadAsStringAsync());
            var tracks = (await listed.Content.ReadFromJsonAsync<BaseDataList<PlaybackTrackV1>>())!;
            CollectionAssert.AreEqual(new[] { "s1", "s2", "s3", "s4" }, tracks.Take(4).Select(track => track.Key).ToArray());
            Assert.IsFalse(tracks.Single(track => track.Key == "s4").IsSupported);
            var sidecar = tracks.Single(track => track.Language == "de" && track.Key.StartsWith('f'));
            Assert.IsTrue(sidecar.IsForced);
            Assert.IsTrue(sidecar.IsSupported);

            // SubRip arrives as WebVTT; an image stream is no text subtitle.
            using var subtitle = await host.SendAsync(HttpMethod.Get, "/api/v1/playback/assets/" + assetId + "/subtitles/" + sidecar.Key);
            Assert.AreEqual(HttpStatusCode.OK, subtitle.StatusCode, await subtitle.Content.ReadAsStringAsync());
            Assert.AreEqual("text/vtt", subtitle.Content.Headers.ContentType!.MediaType);
            var vtt = await subtitle.Content.ReadAsStringAsync();
            StringAssert.StartsWith(vtt, "WEBVTT");
            StringAssert.Contains(vtt, "00:00:01.000 --> 00:00:02.000");
            StringAssert.Contains(vtt, "Grüße");
            // An ASS file is marked styled and arrives as it is; a SubRip file has no styles to ask for.
            var styledFile = tracks.Single(track => track.Language == "en" && track.Key.StartsWith('f'));
            Assert.IsTrue(styledFile.IsStyled);
            Assert.IsFalse(sidecar.IsStyled);
            using var styled = await host.SendAsync(HttpMethod.Get, "/api/v1/playback/assets/" + assetId + "/subtitles/" + styledFile.Key + "?styled=true");
            Assert.AreEqual(HttpStatusCode.OK, styled.StatusCode, await styled.Content.ReadAsStringAsync());
            Assert.AreEqual("text/x-ssa", styled.Content.Headers.ContentType!.MediaType);
            Assert.AreEqual("[Script Info]", await styled.Content.ReadAsStringAsync());
            using var notStyled = await host.SendAsync(HttpMethod.Get, "/api/v1/playback/assets/" + assetId + "/subtitles/" + sidecar.Key + "?styled=true");
            Assert.AreEqual(HttpStatusCode.NotFound, notStyled.StatusCode);
            using var image = await host.SendAsync(HttpMethod.Get, "/api/v1/playback/assets/" + assetId + "/subtitles/s4");
            Assert.AreEqual(HttpStatusCode.NotFound, image.StatusCode);

            // The commentary is remuxed; unknown tracks are refused.
            using var commentary = await host.SendAsync(HttpMethod.Post, "/api/v1/playback/assets/" + assetId + "/sessions", new StartPlaybackDataV1(Hls.Containers, Hls.VideoCodecs, Hls.AudioCodecs, 2));
            Assert.AreEqual(HttpStatusCode.OK, commentary.StatusCode, await commentary.Content.ReadAsStringAsync());
            Assert.AreEqual(PlaybackModeType.Remux, (await commentary.Content.ReadFromJsonAsync<PlaybackPlanV1>())!.PlaybackModeTypeId);
            using var unknown = await host.SendAsync(HttpMethod.Post, "/api/v1/playback/assets/" + assetId + "/sessions", new StartPlaybackDataV1(Hls.Containers, Hls.VideoCodecs, Hls.AudioCodecs, 0));
            Assert.AreEqual(HttpStatusCode.BadRequest, unknown.StatusCode);

            // The player offers both choices with readable languages.
            using var page = await host.SendAsync(HttpMethod.Get, "/Player/" + assetId);
            var html = await page.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, page.StatusCode, html);
            StringAssert.Contains(html, "data-action=\"settings\"");
            StringAssert.Contains(html, "data-panel=\"audio\"");
            StringAssert.Contains(html, "data-setting=\"audio\"");
            StringAssert.Contains(html, "<option value=\"1\"");
            StringAssert.Contains(html, "<option value=\"2\"");
            StringAssert.Contains(html, "data-action=\"minimize\" aria-label=\"Minimize\" hidden=\"hidden\"");
            StringAssert.Contains(html, "Deutsch &#xB7; Kommentar &#xB7; Stereo");
            StringAssert.Contains(html, "<option value=\"" + sidecar.Key + "\"");
        }

        [TestMethod]
        public void Transcoder_Arguments_SeekPaceSegmentAndKeepHardwareForEncodingOnly()
        {
            var encode = MediaTranscoder.BuildArguments(new TranscodeRequest("/media/film.mkv", "/cache/s", 5, 6, 0, 2, false, false, ["-c:v", "h264_vaapi"], ["-hwaccel", "vaapi"])).ToList();
            CollectionAssert.IsSubsetOf(new[] { "-hwaccel", "-readrate", "-readrate_initial_burst", "-force_key_frames", "h264_vaapi", "aac" }, encode);
            Assert.AreEqual("30", encode[encode.IndexOf("-ss") + 1]);
            Assert.AreEqual("5", encode[encode.IndexOf("-start_number") + 1]);
            Assert.AreEqual("0:2", encode[encode.IndexOf("-sn") - 1]);
            Assert.IsTrue(encode.IndexOf("-hwaccel") < encode.IndexOf("-i"));

            var copy = MediaTranscoder.BuildArguments(new TranscodeRequest("/media/film.mkv", "/cache/s", 0, 6, 0, 1, true, true, ["-c:v", "h264_vaapi"], ["-hwaccel", "vaapi"])).ToList();
            CollectionAssert.DoesNotContain(copy, "-hwaccel");
            CollectionAssert.DoesNotContain(copy, "-force_key_frames");
            Assert.AreEqual(2, copy.Count(argument => argument == "copy"));
        }

        [TestMethod]
        public void Music_FlacEmbeddedCover_IsNotPlayedAsVideo()
        {
            var probe = MediaProbeClient.Parse("""
                {"format":{"format_name":"flac","duration":"60.0","bit_rate":"1100000"},"streams":[
                    {"index":0,"codec_type":"audio","codec_name":"flac","channels":2,"disposition":{"default":1}},
                    {"index":1,"codec_type":"video","codec_name":"mjpeg","width":600,"height":600,"disposition":{"attached_pic":1}}]}
                """);
            Assert.AreEqual(1, probe.Streams.Count);
            Assert.AreEqual("audio", probe.Streams[0].CodecType);
            Assert.AreEqual("flac", probe.Streams[0].Codec);

            // Even for previously scanned files, an audio-only plan must explicitly disable video mapping.
            var conversion = PlaybackLogic.PlanConversion([new PlaybackTrackData(0, MediaTrackType.Audio, "flac", true)],
                Hls.Containers.ToHashSet(), Hls.VideoCodecs.ToHashSet(), Hls.AudioCodecs.ToHashSet());
            Assert.IsNotNull(conversion);
            Assert.IsNull(conversion.VideoStreamIndex);
            var args = MediaTranscoder.BuildArguments(new TranscodeRequest("/music/cover.flac", "/cache/music", 0, 6,
                conversion.VideoStreamIndex, conversion.AudioStreamIndex, conversion.CopyVideo, conversion.CopyAudio,
                ["-c:v", "h264_vaapi"], ["-hwaccel", "vaapi"])).ToList();
            CollectionAssert.Contains(args, "-vn");
            CollectionAssert.DoesNotContain(args, "0:v:0?");
            CollectionAssert.DoesNotContain(args, "h264_vaapi");
            CollectionAssert.DoesNotContain(args, "-hwaccel");
            CollectionAssert.Contains(args, "-c:a");
        }

        [TestMethod]
        public void Music_DeviceQuality_ConvertsOnlyClearlyLargerAudio()
        {
            // A lossless album track on a device asking for small music becomes 128 kbit/s AAC; a small MP3, the original setting and video stay as they are.
            var flac = new[] { new PlaybackTrackData(0, MediaTrackType.Audio, "flac", true) };
            Assert.AreEqual(128, PlaybackLogic.AudioKilobits(PlaybackLogic.QualityTarget(PlaybackQuality.Saver), flac, 900_000));
            Assert.IsNull(PlaybackLogic.AudioKilobits(PlaybackLogic.QualityTarget(PlaybackQuality.Saver), [new PlaybackTrackData(0, MediaTrackType.Audio, "mp3", true)], 128_000));
            Assert.IsNull(PlaybackLogic.AudioKilobits(PlaybackLogic.QualityTarget(PlaybackQuality.Original), flac, 900_000));
            Assert.IsNull(PlaybackLogic.AudioKilobits(PlaybackLogic.QualityTarget(PlaybackQuality.Automatic), flac, 900_000));
            Assert.IsNull(PlaybackLogic.AudioKilobits(PlaybackLogic.QualityTarget(PlaybackQuality.High), flac, null));
            Assert.IsNull(PlaybackLogic.AudioKilobits(PlaybackLogic.QualityTarget(PlaybackQuality.High), [new PlaybackTrackData(0, MediaTrackType.Video, "h264", true), .. flac], 9_000_000));
            var conversion = PlaybackLogic.PlanConversion([new PlaybackTrackData(0, MediaTrackType.Audio, "aac", true)], Hls.Containers.ToHashSet(), Hls.VideoCodecs.ToHashSet(),
                Hls.AudioCodecs.ToHashSet(), audioKilobits: 256)!;
            Assert.AreEqual((PlaybackModeType.Transcode, false, 256), (conversion.PlaybackModeTypeId, conversion.CopyAudio, conversion.AudioKilobits));
            var arguments = MediaTranscoder.BuildArguments(new TranscodeRequest("/music/a.flac", "/cache/s", 0, 6, null, 0, true, false, [], []) { AudioKilobits = 128 }).ToList();
            Assert.AreEqual("128k", arguments[arguments.IndexOf("-b:a") + 1]);
        }

        [TestMethod]
        public async Task AudioSync_IsRememberedPerViewerAndFile_UntilItIsReset()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            using var cache = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path, settings: new Dictionary<string, string>
            {
                ["Media:FfmpegPath"] = Path.Combine(cache.Path, "missing-ffmpeg"),
                ["Media:TranscodeCachePath"] = cache.Path
            });
            var (assetId, _) = await CreatePlayableAsync(host, storage.Path, wakeOnDemand: false, fileName: "Film.mkv");
            await host.Fixture.RunSqlAsync("UPDATE \"StoredFiles\" SET \"ProbedAt\" = now(), \"DurationMs\" = 13500; "
                + "INSERT INTO \"MediaTracks\" (\"StoredFileId\", \"StreamIndex\", \"MediaTrackTypeId\", \"Codec\", \"IsDefault\", \"IsForced\") "
                + "SELECT \"Id\", 0, 1, 'h264', TRUE, FALSE FROM \"StoredFiles\" UNION ALL SELECT \"Id\", 1, 2, 'aac', TRUE, FALSE FROM \"StoredFiles\"");
            // The second account of the host signs in with the same test password.
            await host.Fixture.RunSqlAsync("INSERT INTO \"AccountPasswords\" (\"AccountId\", \"PasswordHash\") SELECT 42, \"PasswordHash\" FROM \"AccountPasswords\" WHERE \"AccountId\" = 41");
            var address = "/api/v1/playback/assets/" + assetId;

            async Task<PlaybackPlanV1> PlayAsync(StartPlaybackDataV1 data)
            {
                using var response = await host.SendAsync(HttpMethod.Post, address + "/sessions", data);
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
                return (await response.Content.ReadFromJsonAsync<PlaybackPlanV1>())!;
            }

            async Task SignInAsync(string email)
            {
                host.Cookies.Clear();
                using var state = await host.SendAsync(HttpMethod.Get, "/api/v1/auth");
                using var login = await host.SendAsync(HttpMethod.Post, "/api/v1/auth/login", new LoginDataV1(email, "test-password-123"));
                Assert.AreEqual(HttpStatusCode.OK, login.StatusCode, await login.Content.ReadAsStringAsync());
            }

            async Task ResetAsync()
            {
                using var response = await host.SendAsync(HttpMethod.Delete, address + "/audio-sync");
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            }

            var nothingSent = Hls;
            var fixedSync = new StartPlaybackDataV1(["hls"], ["h264"], ["aac"], audioOffsetMs: 500, audioTempo: 1.04271m);
            var untouched = await PlayAsync(nothingSent);
            Assert.AreEqual((PlaybackModeType.Remux, 0, 1m), (untouched.PlaybackModeTypeId, untouched.AudioOffsetMs, untouched.AudioTempo));

            var chosen = await PlayAsync(fixedSync);
            Assert.AreEqual((PlaybackModeType.Transcode, 500, 1.04271m), (chosen.PlaybackModeTypeId, chosen.AudioOffsetMs, chosen.AudioTempo));
            var remembered = await PlayAsync(nothingSent);
            Assert.AreEqual((PlaybackModeType.Transcode, 500, 1.04271m), (remembered.PlaybackModeTypeId, remembered.AudioOffsetMs, remembered.AudioTempo));
            // A client that cannot take a conversion keeps playing the file as it is.
            var direct = await PlayAsync(new StartPlaybackDataV1(["mkv"], ["h264"], ["aac"]));
            Assert.AreEqual((PlaybackModeType.DirectPlay, 0, 1m), (direct.PlaybackModeTypeId, direct.AudioOffsetMs, direct.AudioTempo));
            // An explicit default plays unshifted and forgets nothing.
            Assert.AreEqual(PlaybackModeType.Remux, (await PlayAsync(new StartPlaybackDataV1(["hls"], ["h264"], ["aac"], audioOffsetMs: 0))).PlaybackModeTypeId);
            Assert.AreEqual(500, (await PlayAsync(nothingSent)).AudioOffsetMs);

            // Another viewer neither gets it nor can change or remove it.
            await SignInAsync("b@example.test");
            var other = await PlayAsync(nothingSent);
            Assert.AreEqual((0, 1m), (other.AudioOffsetMs, other.AudioTempo));
            await PlayAsync(new StartPlaybackDataV1(["hls"], ["h264"], ["aac"], audioTempo: 0.95904m));
            Assert.AreEqual((0, 0.95904m), ((await PlayAsync(nothingSent)).AudioOffsetMs, (await PlayAsync(nothingSent)).AudioTempo));
            await ResetAsync();
            Assert.AreEqual(1m, (await PlayAsync(nothingSent)).AudioTempo);

            await SignInAsync("a@example.test");
            var kept = await PlayAsync(nothingSent);
            Assert.AreEqual((500, 1.04271m), (kept.AudioOffsetMs, kept.AudioTempo));
            await ResetAsync();
            var reset = await PlayAsync(nothingSent);
            Assert.AreEqual((PlaybackModeType.Remux, 0, 1m), (reset.PlaybackModeTypeId, reset.AudioOffsetMs, reset.AudioTempo));
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"PlaybackAudioSync\""));
        }

        [TestMethod]
        public void Playlist_FixedGrid_CoversWholeDuration()
        {
            var playlist = PlaybackTranscodes.BuildPlaylist(new PlaybackTranscodeSource(Guid.NewGuid(), 1, new StorageInput("film.mkv", null), 0, 1, true, true, 13_500));
            StringAssert.Contains(playlist, "#EXT-X-PLAYLIST-TYPE:VOD");
            StringAssert.Contains(playlist, "#EXTINF:1.500000,\nsegments/2.ts\n#EXT-X-ENDLIST");
            Assert.AreEqual(3, playlist.Split("#EXTINF").Length - 1);
        }

        [TestMethod]
        public async Task Hls_ConversionSessions_ServeOwnSegmentsAndReleaseCache()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            using var cache = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path, settings: new Dictionary<string, string>
            {
                ["Media:FfmpegPath"] = Path.Combine(cache.Path, "missing-ffmpeg"),
                ["Media:TranscodeCachePath"] = cache.Path
            });
            var (assetId, _) = await CreatePlayableAsync(host, storage.Path, wakeOnDemand: false, fileName: "Film.mkv");
            await host.Fixture.RunSqlAsync("UPDATE \"StoredFiles\" SET \"ProbedAt\" = now(), \"DurationMs\" = 13500; "
                + "INSERT INTO \"MediaTracks\" (\"StoredFileId\", \"StreamIndex\", \"MediaTrackTypeId\", \"Codec\", \"IsDefault\", \"IsForced\") "
                + "SELECT \"Id\", 0, 1, 'h264', TRUE, FALSE FROM \"StoredFiles\" UNION ALL SELECT \"Id\", 1, 2, 'aac', TRUE, FALSE FROM \"StoredFiles\"");

            using var started = await host.SendAsync(HttpMethod.Post, "/api/v1/playback/assets/" + assetId + "/sessions", Hls);
            Assert.AreEqual(HttpStatusCode.OK, started.StatusCode, await started.Content.ReadAsStringAsync());
            var plan = (await started.Content.ReadFromJsonAsync<PlaybackPlanV1>())!;
            Assert.AreEqual(PlaybackModeType.Remux, plan.PlaybackModeTypeId);
            StringAssert.EndsWith(plan.StreamUrl, "/playlist.m3u8");
            using var playlist = await SendAsync(host, new HttpRequestMessage(HttpMethod.Get, plan.StreamUrl));
            Assert.AreEqual(HttpStatusCode.OK, playlist.StatusCode);
            StringAssert.Contains(await playlist.Content.ReadAsStringAsync(), "segments/2.ts");

            // The Info pane asks what the playback is made of: the probed streams and what the server does with them.
            using var factsResponse = await SendAsync(host, new HttpRequestMessage(HttpMethod.Get, plan.StreamUrl.Replace("playlist.m3u8", "facts", StringComparison.Ordinal)));
            Assert.AreEqual(HttpStatusCode.OK, factsResponse.StatusCode, await factsResponse.Content.ReadAsStringAsync());
            var facts = (await factsResponse.Content.ReadFromJsonAsync<PlaybackFactsV1>())!;
            Assert.AreEqual(PlaybackModeType.Remux, facts.PlaybackModeTypeId);
            Assert.AreEqual("h264", facts.VideoCodec);
            Assert.AreEqual("aac", facts.AudioCodec);
            Assert.AreEqual(true, facts.CopyVideo);
            Assert.AreEqual(true, facts.CopyAudio);

            // Moving the audio against the picture re-encodes it: the same file now needs a conversion of its own.
            using var movedStart = await host.SendAsync(HttpMethod.Post, "/api/v1/playback/assets/" + assetId + "/sessions", new StartPlaybackDataV1(["hls"], ["h264"], ["aac"], audioOffsetMs: 250));
            Assert.AreEqual(HttpStatusCode.OK, movedStart.StatusCode, await movedStart.Content.ReadAsStringAsync());
            var moved = (await movedStart.Content.ReadFromJsonAsync<PlaybackPlanV1>())!;
            Assert.AreEqual(PlaybackModeType.Transcode, moved.PlaybackModeTypeId);
            StringAssert.EndsWith(moved.StreamUrl, "/playlist.m3u8");
            using var movedFacts = await SendAsync(host, new HttpRequestMessage(HttpMethod.Get, moved.StreamUrl.Replace("playlist.m3u8", "facts", StringComparison.Ordinal)));
            var movedInfo = (await movedFacts.Content.ReadFromJsonAsync<PlaybackFactsV1>())!;
            Assert.AreEqual(true, movedInfo.CopyVideo);
            Assert.AreEqual(false, movedInfo.CopyAudio);
            Assert.AreEqual(192, movedInfo.AudioKilobits);
            foreach (var refused in new[] { new StartPlaybackDataV1(["hls"], ["h264"], ["aac"], audioOffsetMs: 20_000), new StartPlaybackDataV1(["hls"], ["h264"], ["aac"], audioTempo: 0.89m),
                new StartPlaybackDataV1(["hls"], ["h264"], ["aac"], audioTempo: 1.11m) })
            {
                using var outOfRange = await host.SendAsync(HttpMethod.Post, "/api/v1/playback/assets/" + assetId + "/sessions", refused);
                Assert.AreEqual(HttpStatusCode.BadRequest, outOfRange.StatusCode);
            }

            // Finished segments stream; missing ones need FFmpeg.
            var directory = Path.Combine(cache.Path, plan.PlaybackSessionId.ToString("N"));
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "segment0.ts"), "ts0");
            var segments = plan.StreamUrl.Replace("playlist.m3u8", "segments/", StringComparison.Ordinal);
            using var ready = await SendAsync(host, new HttpRequestMessage(HttpMethod.Get, segments + "0.ts"));
            Assert.AreEqual(HttpStatusCode.OK, ready.StatusCode);
            Assert.AreEqual("ts0", await ready.Content.ReadAsStringAsync());
            Assert.AreEqual("video/mp2t", ready.Content.Headers.ContentType!.MediaType);
            using var unavailable = await SendAsync(host, new HttpRequestMessage(HttpMethod.Get, segments + "1.ts"));
            Assert.AreEqual(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
            using var outside = await SendAsync(host, new HttpRequestMessage(HttpMethod.Get, segments + "9.ts"));
            Assert.AreEqual(HttpStatusCode.NotFound, outside.StatusCode);

            // A cast device cannot sign in: it plays from a signed address of this session, fetched from another origin, and from nowhere else.
            using var castAddress = await SendAsync(host, new HttpRequestMessage(HttpMethod.Get, plan.StreamUrl.Replace("playlist.m3u8", "cast", StringComparison.Ordinal)));
            Assert.AreEqual(HttpStatusCode.OK, castAddress.StatusCode, await castAddress.Content.ReadAsStringAsync());
            var cast = (await castAddress.Content.ReadFromJsonAsync<PlaybackCastV1>())!;
            StringAssert.StartsWith(cast.Url, "/api/v1/cast/");
            StringAssert.EndsWith(cast.Url, "/playlist.m3u8");
            using var anonymous = ((TestServer)host.Services.GetRequiredService<IServer>()).CreateClient();
            using var castPlaylist = await anonymous.GetAsync(cast.Url);
            Assert.AreEqual(HttpStatusCode.OK, castPlaylist.StatusCode);
            StringAssert.Contains(await castPlaylist.Content.ReadAsStringAsync(), "segments/2.ts");
            Assert.AreEqual("*", castPlaylist.Headers.GetValues("Access-Control-Allow-Origin").Single());
            using var castSegment = await anonymous.GetAsync(cast.Url.Replace("playlist.m3u8", "segments/0.ts", StringComparison.Ordinal));
            Assert.AreEqual(HttpStatusCode.OK, castSegment.StatusCode);
            Assert.AreEqual("ts0", await castSegment.Content.ReadAsStringAsync());
            Assert.AreEqual("*", castSegment.Headers.GetValues("Access-Control-Allow-Origin").Single());
            using var withoutAddress = await anonymous.GetAsync(plan.StreamUrl);
            Assert.AreEqual(HttpStatusCode.Unauthorized, withoutAddress.StatusCode);
            var token = cast.Url["/api/v1/cast/".Length..^"/playlist.m3u8".Length];
            using var forged = await anonymous.GetAsync("/api/v1/cast/" + token[..^3] + "AAA/playlist.m3u8");
            Assert.AreEqual(HttpStatusCode.NotFound, forged.StatusCode);
            using var original = await anonymous.GetAsync("/api/v1/cast/" + token + "/stream");
            Assert.AreEqual(HttpStatusCode.NotFound, original.StatusCode);

            // A deferred commit failure must leave the stream and its cache available.
            await host.Fixture.RunSqlAsync(
                """
                CREATE FUNCTION "FailSessionEnd"() RETURNS trigger LANGUAGE plpgsql AS '
                BEGIN
                    IF NEW."EndedAt" IS NOT NULL THEN
                        RAISE EXCEPTION ''forced playback commit failure'';
                    END IF;
                    RETURN NEW;
                END;';
                CREATE CONSTRAINT TRIGGER "FailSessionEndTrigger" AFTER UPDATE ON "PlaybackSessions"
                    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION "FailSessionEnd"();
                """);
            using var rejected = await host.SendAsync(HttpMethod.Put, "/api/v1/playback/sessions/" + plan.PlaybackSessionId,
                new UpdatePlaybackDataV1(13_000, 13_500, true, true));
            Assert.AreEqual(HttpStatusCode.InternalServerError, rejected.StatusCode);
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"EndedAt\" IS NULL FROM \"PlaybackSessions\" WHERE \"PublicId\" = '" + plan.PlaybackSessionId + "'"));
            Assert.IsTrue(Directory.Exists(directory));
            using var retained = await SendAsync(host, new HttpRequestMessage(HttpMethod.Get, plan.StreamUrl));
            Assert.AreEqual(HttpStatusCode.OK, retained.StatusCode);
            await host.Fixture.RunSqlAsync("DROP TRIGGER \"FailSessionEndTrigger\" ON \"PlaybackSessions\"; DROP FUNCTION \"FailSessionEnd\"()");

            // Ending playback releases the conversion cache only after the update commits.
            using var ended = await host.SendAsync(HttpMethod.Put, "/api/v1/playback/sessions/" + plan.PlaybackSessionId, new UpdatePlaybackDataV1(13_000, 13_500, true, true));
            Assert.AreEqual(HttpStatusCode.OK, ended.StatusCode, await ended.Content.ReadAsStringAsync());
            Assert.IsFalse(Directory.Exists(directory));
            using var gone = await SendAsync(host, new HttpRequestMessage(HttpMethod.Get, plan.StreamUrl));
            Assert.AreEqual(HttpStatusCode.NotFound, gone.StatusCode);
            using var castGone = await anonymous.GetAsync(cast.Url);
            Assert.AreEqual(HttpStatusCode.NotFound, castGone.StatusCode);
        }

        [TestMethod]
        public async Task CastStream_DirectSession_SignedAddressServesRangesUntilTheSessionEnds()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            var (assetId, _) = await CreatePlayableAsync(host, storage.Path, wakeOnDemand: false);
            var plan = await StartAsync(host, assetId);
            Assert.AreEqual(PlaybackModeType.DirectPlay, plan.PlaybackModeTypeId);
            var address = "/api/v1/playback/sessions/" + plan.PlaybackSessionId + "/cast";
            using var castAddress = await host.SendAsync(HttpMethod.Get, address);
            Assert.AreEqual(HttpStatusCode.OK, castAddress.StatusCode, await castAddress.Content.ReadAsStringAsync());
            var url = (await castAddress.Content.ReadFromJsonAsync<PlaybackCastV1>())!.Url;
            StringAssert.StartsWith(url, "/api/v1/cast/");
            StringAssert.EndsWith(url, "/stream");

            // The player sends neither cookie nor Authorization header.
            using var anonymous = ((TestServer)host.Services.GetRequiredService<IServer>()).CreateClient();
            using var range = new HttpRequestMessage(HttpMethod.Get, url);
            range.Headers.Range = new RangeHeaderValue(2, 5);
            using var partial = await anonymous.SendAsync(range);
            Assert.AreEqual(HttpStatusCode.PartialContent, partial.StatusCode);
            Assert.AreEqual("lmno", await partial.Content.ReadAsStringAsync());
            Assert.AreEqual("video/mp4", partial.Content.Headers.ContentType!.MediaType);
            Assert.AreEqual("*", partial.Headers.GetValues("Access-Control-Allow-Origin").Single());
            using var head = await anonymous.SendAsync(new HttpRequestMessage(HttpMethod.Head, url));
            Assert.AreEqual(HttpStatusCode.OK, head.StatusCode);
            var token = url["/api/v1/cast/".Length..^"/stream".Length];
            using var forged = await anonymous.GetAsync("/api/v1/cast/" + token[..^3] + "AAA/stream");
            Assert.AreEqual(HttpStatusCode.NotFound, forged.StatusCode);

            // Another profile's session hands out no address, and its token reads nothing of a session that is not that profile's.
            var other = await StartAsync(host, assetId);
            await host.Fixture.RunSqlAsync("BEGIN; INSERT INTO \"Profiles\" (\"Id\", \"OwnerAccountId\", \"DisplayName\", \"UiLocaleId\") SELECT 900, 41, 'Other', \"UiLocaleId\" FROM \"Profiles\" LIMIT 1; "
                + "INSERT INTO \"AccountProfiles\" (\"AccountId\", \"ProfileId\") VALUES (41, 900); COMMIT;");
            await host.Fixture.RunSqlAsync("UPDATE \"PlaybackSessions\" SET \"ProfileId\" = 900 WHERE \"PublicId\" = '" + other.PlaybackSessionId + "'");
            using var foreign = await host.SendAsync(HttpMethod.Get, "/api/v1/playback/sessions/" + other.PlaybackSessionId + "/cast");
            Assert.AreEqual(HttpStatusCode.NotFound, foreign.StatusCode);

            using var ended = await host.SendAsync(HttpMethod.Put, "/api/v1/playback/sessions/" + plan.PlaybackSessionId, new UpdatePlaybackDataV1(1_000, 60_000, true, false));
            Assert.AreEqual(HttpStatusCode.OK, ended.StatusCode, await ended.Content.ReadAsStringAsync());
            using var gone = await anonymous.GetAsync(url);
            Assert.AreEqual(HttpStatusCode.NotFound, gone.StatusCode);
            using var noAddress = await host.SendAsync(HttpMethod.Get, address);
            Assert.AreEqual(HttpStatusCode.NotFound, noAddress.StatusCode);
        }

        [TestMethod]
        public async Task CastSubtitle_SignedAddressOfActiveSession_ServesWebVttAndNothingElse()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            using var cache = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path, settings: new Dictionary<string, string>
            {
                ["Media:FfmpegPath"] = Path.Combine(cache.Path, "missing-ffmpeg"),
                ["Media:TranscodeCachePath"] = cache.Path
            });
            var mountId = await LibraryTests.CreateMountAsync(host);
            var folder = Path.Combine(storage.Path, mountId.ToString(System.Globalization.CultureInfo.InvariantCulture), "Movies", "Film (2001)");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "Film.mkv"), "jklmnopq");
            File.WriteAllText(Path.Combine(folder, "Film.de.srt"), "1\r\n00:00:01,000 --> 00:00:02,000\r\nGrüße\r\n");
            var rootId = await LibraryTests.CreateRootAsync(host, mountId, "Movies", MediaType.Movie);
            await LibraryTests.ScanAsync(host, rootId);
            var fileId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"StoredFiles\" WHERE \"RelativePath\" LIKE '%.mkv'"))!;
            using var assigned = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/library/files/" + fileId + "/assignment", new AssignLibraryFileDataV1(null, "Film", null, null, null));
            var assetId = (await assigned.Content.ReadFromJsonAsync<AssignLibraryFileResultV1>())!.MediaAssetId;
            await host.Fixture.RunSqlAsync($$"""
                UPDATE "StoredFiles" SET "ProbedAt" = now(), "DurationMs" = 13500 WHERE "Id" = {{fileId}};
                INSERT INTO "MediaTracks" ("StoredFileId", "StreamIndex", "MediaTrackTypeId", "Codec", "IsDefault", "IsForced") VALUES
                    ({{fileId}}, 0, 1, 'h264', TRUE, FALSE),
                    ({{fileId}}, 1, 2, 'aac', TRUE, FALSE);
                """);

            using var listed = await host.SendAsync(HttpMethod.Get, "/api/v1/playback/assets/" + assetId + "/tracks");
            var sidecar = (await listed.Content.ReadFromJsonAsync<BaseDataList<PlaybackTrackV1>>())!.Single(track => track.Key.StartsWith('f'));

            using var started = await host.SendAsync(HttpMethod.Post, "/api/v1/playback/assets/" + assetId + "/sessions", Hls);
            var plan = (await started.Content.ReadFromJsonAsync<PlaybackPlanV1>())!;
            using var castAddress = await host.SendAsync(HttpMethod.Get, "/api/v1/playback/sessions/" + plan.PlaybackSessionId + "/cast");
            var cast = (await castAddress.Content.ReadFromJsonAsync<PlaybackCastV1>())!;
            var subtitles = cast.Url.Replace("playlist.m3u8", "subtitles/", StringComparison.Ordinal);
            using var anonymous = ((TestServer)host.Services.GetRequiredService<IServer>()).CreateClient();

            // The device reads the subtitle from another origin, without signing in.
            using var subtitle = await anonymous.GetAsync(subtitles + sidecar.Key);
            Assert.AreEqual(HttpStatusCode.OK, subtitle.StatusCode, await subtitle.Content.ReadAsStringAsync());
            Assert.AreEqual("text/vtt", subtitle.Content.Headers.ContentType!.MediaType);
            Assert.AreEqual("*", subtitle.Headers.GetValues("Access-Control-Allow-Origin").Single());
            var vtt = await subtitle.Content.ReadAsStringAsync();
            StringAssert.StartsWith(vtt, "WEBVTT");
            StringAssert.Contains(vtt, "Grüße");

            // Another track of the asset, a forged address and an ended session name nothing.
            using var unknown = await anonymous.GetAsync(subtitles + "f999999");
            Assert.AreEqual(HttpStatusCode.NotFound, unknown.StatusCode);
            using var forged = await anonymous.GetAsync(subtitles.Replace("/api/v1/cast/", "/api/v1/cast/x", StringComparison.Ordinal) + sidecar.Key);
            Assert.AreEqual(HttpStatusCode.NotFound, forged.StatusCode);

            // A session made ahead of time counts its time from the moment its item starts to play, not from its making.
            var made = (DateTime)(await host.ScalarAsync("SELECT \"StartedAt\" FROM \"PlaybackSessions\" WHERE \"PublicId\" = '" + plan.PlaybackSessionId + "'"))!;
            await Task.Delay(50);
            using var progress = await host.SendAsync(HttpMethod.Put, "/api/v1/playback/sessions/" + plan.PlaybackSessionId, new UpdatePlaybackDataV1(500, 13_500, false, false));
            Assert.AreEqual(made, (DateTime)(await host.ScalarAsync("SELECT \"StartedAt\" FROM \"PlaybackSessions\" WHERE \"PublicId\" = '" + plan.PlaybackSessionId + "'"))!);
            using var started2 = await host.SendAsync(HttpMethod.Put, "/api/v1/playback/sessions/" + plan.PlaybackSessionId, new UpdatePlaybackDataV1(500, 13_500, false, false, isStarted: true));
            Assert.AreEqual(HttpStatusCode.OK, started2.StatusCode, await started2.Content.ReadAsStringAsync());
            Assert.IsTrue((DateTime)(await host.ScalarAsync("SELECT \"StartedAt\" FROM \"PlaybackSessions\" WHERE \"PublicId\" = '" + plan.PlaybackSessionId + "'"))! > made);

            using var ended = await host.SendAsync(HttpMethod.Put, "/api/v1/playback/sessions/" + plan.PlaybackSessionId, new UpdatePlaybackDataV1(1_000, 13_500, true, false));
            Assert.AreEqual(HttpStatusCode.OK, ended.StatusCode);
            using var gone = await anonymous.GetAsync(subtitles + sidecar.Key);
            Assert.AreEqual(HttpStatusCode.NotFound, gone.StatusCode);
        }

        [TestMethod]
        public async Task CacheSize_CountsEveryFileAndIgnoresFoldersRemovedWhileCounting()
        {
            using var cache = new LibraryTests.TemporaryDirectory();
            Directory.CreateDirectory(Path.Combine(cache.Path, "a"));
            File.WriteAllBytes(Path.Combine(cache.Path, "a", "segment0.ts"), new byte[100]);
            Directory.CreateDirectory(Path.Combine(cache.Path, "b"));
            var hidden = Path.Combine(cache.Path, "b", "segment1.tmp");
            File.WriteAllBytes(hidden, new byte[50]);
            File.SetAttributes(hidden, FileAttributes.Hidden);
            Assert.AreEqual(150, PlaybackTranscodes.CacheBytes(cache.Path));
            Assert.AreEqual(0, PlaybackTranscodes.CacheBytes(Path.Combine(cache.Path, "missing")));

            // Sessions end while the cache is counted for a new one: their folders vanish, and the count is no failure.
            using var stop = new CancellationTokenSource();
            var churn = Task.Run(() =>
            {
                while (!stop.IsCancellationRequested)
                {
                    var folder = Path.Combine(cache.Path, Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(folder);
                    File.WriteAllBytes(Path.Combine(folder, "segment0.ts"), new byte[10]);
                    Directory.Delete(folder, true);
                }
            });
            for (var index = 0; index < 300; index++)
            {
                Assert.IsTrue(PlaybackTranscodes.CacheBytes(cache.Path) >= 150);
            }

            await stop.CancelAsync();
            await churn;
        }

        [TestMethod]
        public async Task Hls_Fragmented_CopiesHevcOfAnMkvOnlyForAClientThatNamesIt()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            using var cache = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path, settings: new Dictionary<string, string>
            {
                ["Media:FfmpegPath"] = Path.Combine(cache.Path, "missing-ffmpeg"),
                ["Media:TranscodeCachePath"] = cache.Path
            });
            var (assetId, _) = await CreatePlayableAsync(host, storage.Path, wakeOnDemand: false, fileName: "Film.mkv");
            File.WriteAllBytes(Directory.GetFiles(storage.Path, "Film.mkv", SearchOption.AllDirectories).Single(),
                HlsFragmentTests.Mkv(HlsFragmentTests.Cues((0, 2), (10_400, 2), (20_800, 2))));
            await host.Fixture.RunSqlAsync("UPDATE \"StoredFiles\" SET \"ProbedAt\" = now(), \"DurationMs\" = 30000; "
                + "INSERT INTO \"MediaTracks\" (\"StoredFileId\", \"StreamIndex\", \"MediaTrackTypeId\", \"Codec\", \"IsDefault\", \"IsForced\") "
                + "SELECT \"Id\", 0, 1, 'hevc', TRUE, FALSE FROM \"StoredFiles\" UNION ALL SELECT \"Id\", 1, 2, 'aac', TRUE, FALSE FROM \"StoredFiles\"");
            var route = "/api/v1/playback/assets/" + assetId + "/sessions";

            async Task<PlaybackPlanV1> PlanAsync(params string[] containers)
            {
                using var started = await host.SendAsync(HttpMethod.Post, route, new StartPlaybackDataV1(containers, ["h264", "hevc"], ["aac"]));
                Assert.AreEqual(HttpStatusCode.OK, started.StatusCode, await started.Content.ReadAsStringAsync());
                return (await started.Content.ReadFromJsonAsync<PlaybackPlanV1>())!;
            }

            var copied = await PlanAsync("hls", "hls-fmp4");
            Assert.AreEqual(PlaybackModeType.Remux, copied.PlaybackModeTypeId);
            using var playlist = await SendAsync(host, new HttpRequestMessage(HttpMethod.Get, copied.StreamUrl));
            var text = await playlist.Content.ReadAsStringAsync();
            StringAssert.Contains(text, "#EXT-X-MAP:URI=\"init.mp4\"");
            StringAssert.Contains(text, "segments/2.m4s");

            // The same file for a client that does not name it: converted on the grid, as before.
            var converted = await PlanAsync("hls");
            Assert.AreEqual(PlaybackModeType.Transcode, converted.PlaybackModeTypeId);
            using var grid = await SendAsync(host, new HttpRequestMessage(HttpMethod.Get, converted.StreamUrl));
            var gridText = await grid.Content.ReadAsStringAsync();
            StringAssert.Contains(gridText, "#EXT-X-VERSION:3");
            StringAssert.Contains(gridText, "segments/4.ts");

            // Published files stream; each kind of session knows only its own addresses.
            var directory = Path.Combine(cache.Path, copied.PlaybackSessionId.ToString("N"));
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "init.mp4"), "init");
            File.WriteAllText(Path.Combine(directory, "segment0.m4s"), "m4s0");
            var address = copied.StreamUrl.Replace("playlist.m3u8", "", StringComparison.Ordinal);
            var other = converted.StreamUrl.Replace("playlist.m3u8", "", StringComparison.Ordinal);
            foreach (var (file, content) in new[] { ("init.mp4", "init"), ("segments/0.m4s", "m4s0") })
            {
                using var ready = await SendAsync(host, new HttpRequestMessage(HttpMethod.Get, address + file));
                Assert.AreEqual(HttpStatusCode.OK, ready.StatusCode, file);
                Assert.AreEqual(content, await ready.Content.ReadAsStringAsync());
                Assert.AreEqual("video/mp4", ready.Content.Headers.ContentType!.MediaType);
            }

            foreach (var missing in (string[])[address + "segments/0.ts", address + "segments/9.m4s", other + "init.mp4", other + "segments/0.m4s"])
            {
                using var response = await SendAsync(host, new HttpRequestMessage(HttpMethod.Get, missing));
                Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode, missing);
            }

            using var unavailable = await SendAsync(host, new HttpRequestMessage(HttpMethod.Get, address + "segments/1.m4s"));
            Assert.AreEqual(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);

            // A device without a sign-in gets the same files from the signed address.
            using var castAddress = await SendAsync(host, new HttpRequestMessage(HttpMethod.Get, address + "cast"));
            var cast = (await castAddress.Content.ReadFromJsonAsync<PlaybackCastV1>())!;
            using var anonymous = ((TestServer)host.Services.GetRequiredService<IServer>()).CreateClient();
            foreach (var file in (string[])["init.mp4", "segments/0.m4s"])
            {
                using var response = await anonymous.GetAsync(cast.Url.Replace("playlist.m3u8", file, StringComparison.Ordinal));
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, file);
                Assert.AreEqual("*", response.Headers.GetValues("Access-Control-Allow-Origin").Single());
            }
        }

        [TestMethod]
        public async Task Hls_RealFfmpeg_TranscodesSeeksAndStaysWithinBudget()
        {
            // Opt-in: JULARR_TEST_FFMPEG names an ffmpeg executable (7.0 or newer).
            if (Environment.GetEnvironmentVariable("JULARR_TEST_FFMPEG") is not { Length: > 0 } ffmpeg)
            {
                Assert.Inconclusive("JULARR_TEST_FFMPEG is not configured.");
                return;
            }

            using var cache = new LibraryTests.TemporaryDirectory();
            using var media = new LibraryTests.TemporaryDirectory();
            var input = Path.Combine(media.Path, "clip.mkv");
            using (var generate = System.Diagnostics.Process.Start(ffmpeg, ["-hide_banner", "-loglevel", "error", "-y", "-f", "lavfi", "-i", "testsrc=size=320x180:rate=25",
                "-f", "lavfi", "-i", "sine=frequency=440", "-t", "300", "-c:v", "mpeg4", "-c:a", "ac3", "-shortest", input]))
            {
                await generate.WaitForExitAsync();
                Assert.AreEqual(0, generate.ExitCode);
            }

            using var transcodes = new PlaybackTranscodes(new MediaTranscoder { ExecutablePath = ffmpeg },
                Microsoft.Extensions.Options.Options.Create(new Jularr.Backend.Service.Core.MediaOptions { TranscodeCachePath = cache.Path, MaxTranscodes = 1 }));
            var session = Guid.NewGuid();
            transcodes.Register(new PlaybackTranscodeSource(session, 7, new StorageInput(input, null), 0, 1, false, false, 300_000));

            // First segment, then a seek that restarts the job.
            var first = await transcodes.GetSegmentAsync(session, 7, 0, CancellationToken.None);
            Assert.IsTrue(new FileInfo(first).Length > 0);
            var seek = await transcodes.GetSegmentAsync(session, 7, 6, CancellationToken.None);
            Assert.IsTrue(new FileInfo(seek).Length > 0);

            // A second conversion exceeds the budget of one.
            var other = Guid.NewGuid();
            transcodes.Register(new PlaybackTranscodeSource(other, 7, new StorageInput(input, null), 0, 1, false, false, 300_000));
            var busy = await Assert.ThrowsExactlyAsync<Jularr.Backend.Data.Common.ServiceUnavailableException>(() => transcodes.GetSegmentAsync(other, 7, 0, CancellationToken.None));
            Assert.AreEqual("playback_capacity_exhausted", busy.Code);

            transcodes.Stop(session);
            Assert.IsFalse(Directory.Exists(Path.GetDirectoryName(first)));
        }

        [TestMethod]
        public async Task Waveform_OfAnAudioStream_HasTheLoudAndTheQuietPart_WithinItsLimitsAndOnlyForWhoMayPlay()
        {
            // Opt-in: JULARR_TEST_FFMPEG names an ffmpeg executable.
            if (Environment.GetEnvironmentVariable("JULARR_TEST_FFMPEG") is not { Length: > 0 } ffmpeg)
            {
                Assert.Inconclusive("JULARR_TEST_FFMPEG is not configured.");
                return;
            }

            using var storage = new LibraryTests.TemporaryDirectory();
            using var media = new LibraryTests.TemporaryDirectory();
            var mkv = Path.Combine(media.Path, "clip.mkv");
            // Two seconds of a loud tone, then two seconds of nothing.
            using (var generate = System.Diagnostics.Process.Start(ffmpeg, ["-hide_banner", "-loglevel", "error", "-y", "-f", "lavfi", "-i", "color=c=black:s=64x64:d=4", "-f", "lavfi", "-i",
                "aevalsrc=0.8*sin(2*PI*440*t)*lt(t\\,2):d=4", "-c:v", "mpeg4", "-c:a", "aac", mkv]))
            {
                await generate.WaitForExitAsync();
                Assert.AreEqual(0, generate.ExitCode);
            }

            await using var host = await LibraryTests.CreateHostAsync(storage.Path, razor: true, settings: new Dictionary<string, string> { ["Media:FfmpegPath"] = ffmpeg });
            var (assetId, _) = await CreatePlayableAsync(host, storage.Path, wakeOnDemand: false);
            File.Copy(mkv, Directory.GetFiles(storage.Path, "Film.mp4", SearchOption.AllDirectories).Single(), true);
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "MediaTracks" ("StoredFileId", "StreamIndex", "MediaTrackTypeId", "Codec", "IsDefault", "IsForced")
                SELECT "Id", track.index, track.type, track.codec, TRUE, FALSE FROM "StoredFiles", (VALUES (0, 1, 'mpeg4'), (1, 2, 'aac')) AS track(index, type, codec);
                """);
            string Route(long asset, int stream, long from, long length) =>
                "/api/v1/playback/assets/" + asset + "/audio/" + stream + "/waveform?from=" + from + "&length=" + length;

            using var read = await host.SendAsync(HttpMethod.Get, Route(assetId, 1, 0, 4000));
            Assert.AreEqual(HttpStatusCode.OK, read.StatusCode, await read.Content.ReadAsStringAsync());
            var peaks = await read.Content.ReadAsByteArrayAsync();
            Assert.IsTrue(peaks.Length is >= 79 and <= 80, peaks.Length.ToString());
            Assert.IsTrue(peaks[2..38].All(peak => peak > 150), string.Join(',', peaks));
            Assert.IsTrue(peaks[43..].All(peak => peak < 10), string.Join(',', peaks));

            // A window starts where it was asked.
            using var later = await host.SendAsync(HttpMethod.Get, Route(assetId, 1, 1500, 1000));
            var window = await later.Content.ReadAsByteArrayAsync();
            Assert.AreEqual(20, window.Length);
            Assert.IsTrue(window[..8].All(peak => peak > 150) && window[13..].All(peak => peak < 10), string.Join(',', window));

            // At most 120 s at once, only an audio stream of this file, only a file there is, only with a sign-in.
            using var tooLong = await host.SendAsync(HttpMethod.Get, Route(assetId, 1, 0, 120_001));
            Assert.AreEqual(HttpStatusCode.BadRequest, tooLong.StatusCode);
            using var picture = await host.SendAsync(HttpMethod.Get, Route(assetId, 0, 0, 1000));
            Assert.AreEqual(HttpStatusCode.NotFound, picture.StatusCode);
            using var missing = await host.SendAsync(HttpMethod.Get, Route(assetId + 99, 1, 0, 1000));
            Assert.AreEqual(HttpStatusCode.NotFound, missing.StatusCode);
            using var anonymous = ((TestServer)host.Services.GetRequiredService<IServer>()).CreateClient();
            using var refused = await anonymous.GetAsync(Route(assetId, 1, 0, 1000));
            Assert.AreEqual(HttpStatusCode.Unauthorized, refused.StatusCode);
        }

        [TestMethod]
        public async Task Fonts_OfAMatroskaFile_AreTakenOutOnceAndServedOneByOne()
        {
            // Opt-in: JULARR_TEST_FFMPEG names an ffmpeg executable; ffprobe stands beside it.
            if (Environment.GetEnvironmentVariable("JULARR_TEST_FFMPEG") is not { Length: > 0 } ffmpeg)
            {
                Assert.Inconclusive("JULARR_TEST_FFMPEG is not configured.");
                return;
            }

            var ffprobe = Path.Combine(Path.GetDirectoryName(ffmpeg)!, OperatingSystem.IsWindows() ? "ffprobe.exe" : "ffprobe");
            using var storage = new LibraryTests.TemporaryDirectory();
            using var cache = new LibraryTests.TemporaryDirectory();
            using var media = new LibraryTests.TemporaryDirectory();
            var font = Path.Combine(media.Path, "Lettering.ttf");
            byte[] fontBytes = [0, 1, 0, 0, 7, 7, 7, 7];
            File.WriteAllBytes(font, fontBytes);
            var second = Path.Combine(media.Path, "Signs.otf");
            byte[] secondBytes = [(byte)'O', (byte)'T', (byte)'T', (byte)'O', 9, 9];
            File.WriteAllBytes(second, secondBytes);
            var mkv = Path.Combine(media.Path, "clip.mkv");
            using (var generate = System.Diagnostics.Process.Start(ffmpeg, ["-hide_banner", "-loglevel", "error", "-y", "-f", "lavfi", "-i", "color=c=black:s=64x64:d=1", "-c:v", "mpeg4",
                "-attach", font, "-attach", second, "-metadata:s:t:0", "mimetype=application/x-truetype-font",
                "-metadata:s:t:1", "mimetype=application/vnd.ms-opentype", mkv]))
            {
                await generate.WaitForExitAsync();
                Assert.AreEqual(0, generate.ExitCode);
            }

            await using var host = await LibraryTests.CreateHostAsync(storage.Path, razor: true, settings: new Dictionary<string, string>
            {
                ["Media:FfmpegPath"] = ffmpeg,
                ["Media:FfprobePath"] = ffprobe,
                ["Media:TranscodeCachePath"] = cache.Path
            });
            var (assetId, _) = await CreatePlayableAsync(host, storage.Path, wakeOnDemand: false);
            File.Copy(mkv, Directory.GetFiles(storage.Path, "Film.mp4", SearchOption.AllDirectories).Single(), true);
            var route = "/api/v1/playback/assets/" + assetId + "/fonts";

            using var listed = await host.SendAsync(HttpMethod.Get, route);
            Assert.AreEqual(HttpStatusCode.OK, listed.StatusCode, await listed.Content.ReadAsStringAsync());
            var fonts = (await listed.Content.ReadFromJsonAsync<BaseDataList<PlaybackFontV1>>())!;
            Assert.AreEqual(2, fonts.Count);
            Assert.AreEqual("Lettering.ttf", fonts[0].Name);
            Assert.AreEqual("Signs.otf", fonts[1].Name);
            CollectionAssert.AreEqual(secondBytes, await (await host.SendAsync(HttpMethod.Get, route + "/" + fonts[1].Key)).Content.ReadAsByteArrayAsync());
            Assert.AreEqual((fonts[0].Key, (long)fontBytes.Length), (fonts[0].Index, fonts[0].SizeBytes));
            using var bytes = await host.SendAsync(HttpMethod.Get, route + "/" + fonts[0].Key);
            Assert.AreEqual(HttpStatusCode.OK, bytes.StatusCode);
            CollectionAssert.AreEqual(fontBytes, await bytes.Content.ReadAsByteArrayAsync());

            // The second ask reads the cache, and a number the file does not have is no font.
            using var again = await host.SendAsync(HttpMethod.Get, route);
            Assert.AreEqual(2, (await again.Content.ReadFromJsonAsync<BaseDataList<PlaybackFontV1>>())!.Count);
            using var other = await host.SendAsync(HttpMethod.Get, route + "/99");
            Assert.AreEqual(HttpStatusCode.NotFound, other.StatusCode);
        }

        [TestMethod]
        public void AttachmentList_NamesTheFontsOfTheContainer_AndNothingElse()
        {
            var attachments = MediaProbeClient.ParseAttachments("""
                {"streams":[{"index":0,"codec_type":"video"},{"index":8,"codec_type":"attachment","tags":{"filename":"Arial.ttf","mimetype":"application/x-truetype-font"}},
                {"index":9,"codec_type":"attachment","tags":{"filename":"cover.jpg","mimetype":"image/jpeg"}},{"index":10,"codec_type":"attachment"}]}
                """);
            CollectionAssert.AreEqual(new[] { 8, 9, 10 }, attachments.Select(item => item.Index).ToArray());
            Assert.AreEqual("Arial.ttf", attachments[0].FileName);
            CollectionAssert.AreEqual(new[] { true, false, false }, attachments.Select(PlaybackFonts.IsFont).ToArray());
        }

        [TestMethod]
        public async Task Trickplay_RenderedSheets_ShowThePlayedFilesThumbnails()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            using var thumbnails = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path, razor: true, settings: new Dictionary<string, string> { ["Media:TrickplayPath"] = thumbnails.Path });
            var (assetId, _) = await CreatePlayableAsync(host, storage.Path, wakeOnDemand: false);
            var fileId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"StoredFiles\""))!;
            await host.Fixture.RunSqlAsync($"""
                UPDATE "StoredFiles" SET "TrickplayFrames" = 50, "TrickplayCheckedAt" = now() WHERE "Id" = {fileId};
                INSERT INTO "MediaTracks" ("StoredFileId", "StreamIndex", "MediaTrackTypeId", "Width", "Height", "IsDefault", "IsForced") VALUES ({fileId}, 0, 1, 1920, 800, TRUE, FALSE);
                """);
            Directory.CreateDirectory(Path.Combine(thumbnails.Path, fileId.ToString()));
            File.WriteAllBytes(Path.Combine(thumbnails.Path, fileId.ToString(), "001.jpg"), [0xFF, 0xD8, 0xFF]);
            var route = "/api/v1/playback/assets/" + assetId + "/trickplay";

            // Off by default; switched on, the layout follows the video's shape.
            using var off = await host.SendAsync(HttpMethod.Get, route);
            Assert.AreEqual(HttpStatusCode.Forbidden, off.StatusCode);
            await host.Fixture.RunSqlAsync("UPDATE \"InstanceModules\" SET \"IsEnabled\" = TRUE WHERE \"Key\" = 'Trickplay'");
            using var layout = await host.SendAsync(HttpMethod.Get, route);
            var trickplay = (await layout.Content.ReadFromJsonAsync<TrickplayV1>())!;
            Assert.AreEqual(50, trickplay.Frames);
            Assert.AreEqual(66, trickplay.TileHeight);
            using var sheet = await host.SendAsync(HttpMethod.Get, route + "/1");
            Assert.AreEqual("image/jpeg", sheet.Content.Headers.ContentType!.MediaType);
            CollectionAssert.AreEqual(new byte[] { 0xFF, 0xD8, 0xFF }, await sheet.Content.ReadAsByteArrayAsync());
            using var missing = await host.SendAsync(HttpMethod.Get, route + "/2");
            Assert.AreEqual(HttpStatusCode.NotFound, missing.StatusCode);
            using var player = await host.SendAsync(HttpMethod.Get, "/Player/" + assetId);
            StringAssert.Contains(await player.Content.ReadAsStringAsync(), "data-trickplay-url=\"" + route + "\"");

            // Without FFmpeg nothing is rendered and the file waits.
            await host.Fixture.RunSqlAsync($"UPDATE \"StoredFiles\" SET \"TrickplayFrames\" = NULL, \"TrickplayCheckedAt\" = NULL, \"ProbedAt\" = now(), \"DurationMs\" = 60000 WHERE \"Id\" = {fileId}");
            await using var scope = host.Services.CreateAsyncScope();
            Assert.IsFalse((await scope.ServiceProvider.GetRequiredService<GenerateTrickplayV1>().ExecuteAsync<UpdateResult>(new TrickplayParametersV1(), default, CancellationToken.None)).Success);
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"TrickplayCheckedAt\" IS NULL FROM \"StoredFiles\""));
        }

        [TestMethod]
        public async Task Trickplay_OfAVideoNobodyPlayed_IsRemoved_AndAPlayedOneKeepsItsSheets()
        {
            using var storage = new LibraryTests.TemporaryDirectory();
            using var thumbnails = new LibraryTests.TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path, razor: true, settings: new Dictionary<string, string> { ["Media:TrickplayPath"] = thumbnails.Path });
            var (assetId, _) = await CreatePlayableAsync(host, storage.Path, wakeOnDemand: false);
            var fileId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"StoredFiles\""))!;
            await host.Fixture.RunSqlAsync("UPDATE \"InstanceModules\" SET \"IsEnabled\" = TRUE WHERE \"Key\" = 'Trickplay'");
            var folder = Path.Combine(thumbnails.Path, fileId.ToString());

            async Task<bool> RunAsync()
            {
                await using var scope = host.Services.CreateAsyncScope();
                return (await scope.ServiceProvider.GetRequiredService<GenerateTrickplayV1>().ExecuteAsync<UpdateResult>(new TrickplayParametersV1(), default, CancellationToken.None)).Success;
            }

            async Task GiveSheetsAsync()
            {
                await host.Fixture.RunSqlAsync($"UPDATE \"StoredFiles\" SET \"TrickplayFrames\" = 50, \"TrickplayCheckedAt\" = now() WHERE \"Id\" = {fileId}");
                Directory.CreateDirectory(folder);
                File.WriteAllBytes(Path.Combine(folder, "001.jpg"), [0xFF, 0xD8, 0xFF]);
            }

            // Never played: the sheets leave and the file forgets them; it is not made again until someone plays it.
            await GiveSheetsAsync();
            Assert.IsTrue(await RunAsync());
            Assert.IsFalse(Directory.Exists(folder));
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"TrickplayFrames\" IS NULL AND \"TrickplayCheckedAt\" IS NULL FROM \"StoredFiles\""));
            Assert.IsFalse(await RunAsync(), "Without FFmpeg, and with nobody playing it, there is nothing to do.");

            // Played lately: the sheets stay.
            using var started = await host.SendAsync(HttpMethod.Post, "/api/v1/playback/assets/" + assetId + "/sessions", Browser);
            Assert.AreEqual(HttpStatusCode.OK, started.StatusCode, await started.Content.ReadAsStringAsync());
            await GiveSheetsAsync();
            Assert.IsFalse(await RunAsync());
            Assert.IsTrue(Directory.Exists(folder));

            // Last played longer ago than the days: they leave.
            await host.Fixture.RunSqlAsync($"UPDATE \"PlaybackSessions\" SET \"StartedAt\" = now() - interval '{GenerateTrickplayV1.KeepDays + 1} days'");
            Assert.IsTrue(await RunAsync());
            Assert.IsFalse(Directory.Exists(folder));
        }

        internal static async Task<(long AssetId, long WorkId)> CreatePlayableAsync(Host host, string storagePath, bool wakeOnDemand, string fileName = "Film.mp4")
        {
            var mountId = await LibraryTests.CreateMountAsync(host);
            await host.Fixture.RunSqlAsync("UPDATE \"StorageMounts\" SET \"WakeOnDemand\" = " + (wakeOnDemand ? "TRUE" : "FALSE"));
            var folder = Path.Combine(storagePath, mountId.ToString(), "Movies", "Film (2001)");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, fileName), "jklmnopq");
            var rootId = await LibraryTests.CreateRootAsync(host, mountId, "Movies", MediaType.Movie);
            await LibraryTests.ScanAsync(host, rootId);

            var fileId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"StoredFiles\""))!;
            using var assigned = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/library/files/" + fileId + "/assignment", new AssignLibraryFileDataV1(null, "Film", null, null, null));
            Assert.AreEqual(HttpStatusCode.OK, assigned.StatusCode, await assigned.Content.ReadAsStringAsync());
            return ((await assigned.Content.ReadFromJsonAsync<AssignLibraryFileResultV1>())!.MediaAssetId, (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"Works\""))!);
        }

        internal static async Task<PlaybackPlanV1> StartAsync(Host host, long assetId)
        {
            using var started = await host.SendAsync(HttpMethod.Post, "/api/v1/playback/assets/" + assetId + "/sessions", Browser);
            Assert.AreEqual(HttpStatusCode.OK, started.StatusCode, await started.Content.ReadAsStringAsync());
            return (await started.Content.ReadFromJsonAsync<PlaybackPlanV1>())!;
        }

        private static async Task<HttpResponseMessage> SendAsync(Host host, HttpRequestMessage request)
        {
            // Media elements send cookies, not antiforgery headers.
            request.Headers.Add("Cookie", string.Join("; ", host.Cookies.Select(cookie => cookie.Key + "=" + cookie.Value)));
            using var client = ((TestServer)host.Services.GetRequiredService<IServer>()).CreateClient();
            return await client.SendAsync(request);
        }
    }
}
