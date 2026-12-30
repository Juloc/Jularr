using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Acquisition.V1;
using Jularr.Backend.Data.Admin.Activity.V1;
using Jularr.Backend.Data.Admin.Media.V1;
using Jularr.Backend.Data.Admin.Storage.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Storage;
using Jularr.Backend.Data.System.Acquisition.V1;
using Jularr.Backend.Service.Admin.Wanted.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.System.Acquisition.V1;
using Jularr.Integrations.Data.Usenet;
using Jularr.Integrations.Logic.Newznab;
using Jularr.Integrations.Logic.Usenet;
using Jularr.Integrations.Logic.Storage;
using Microsoft.Extensions.DependencyInjection;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;
using TemporaryDirectory = Jularr.Backend.Tests.LibraryTests.TemporaryDirectory;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class UsenetTests
    {
        private const string Connections = "/api/v1/admin/acquisition/connections";
        private const string Feature = "Example.Movie.2020.1080p.WEB-DL.H264-GRP";

        [TestMethod]
        [DataRow("redirect", "HTTP 302", "acquisition_unavailable")]
        [DataRow("authentication", "HTTP 403", "acquisition_grab_failed")]
        [DataRow("rate-limit", "HTTP 429", null)]
        [DataRow("timeout", "timeout True", "acquisition_unavailable")]
        [DataRow("network", "transport NameResolutionError", "acquisition_unavailable")]
        [DataRow("write", "stage transfer: IOException", "acquisition_unavailable")]
        public async Task Usenet_NzbGrabFailure_LogsSafeDiagnosticsAndPreservesTheFailureState(string scenario, string diagnostic, string? reason)
        {
            using var storage = new TemporaryDirectory();
            using var staging = new TemporaryDirectory();
            const string secretUrl = "https://private.example.test/signed-secret?apikey=private-key";
            var indexer = new FakeIndexer("<nzb />")
            {
                NzbResponse = () =>
                {
                    if (scenario == "timeout") throw new TaskCanceledException(secretUrl);
                    if (scenario == "network") throw new HttpRequestException(HttpRequestError.NameResolutionError, secretUrl);
                    if (scenario == "write")
                    {
                        // Simulate a competing file appearing after preparation, before CreateNew.
                        var job = Directory.EnumerateDirectories(staging.Path, "j-*", SearchOption.AllDirectories).Single();
                        File.WriteAllText(Path.Combine(job, UsenetJob.NzbName), secretUrl);
                    }

                    var status = scenario switch
                    {
                        "redirect" => HttpStatusCode.Found,
                        "authentication" => HttpStatusCode.Forbidden,
                        "rate-limit" => HttpStatusCode.TooManyRequests,
                        _ => HttpStatusCode.OK
                    };
                    var response = new HttpResponseMessage(status) { Content = new StringContent(secretUrl), ReasonPhrase = "private-key" };
                    response.Headers.Location = new Uri(secretUrl);
                    response.Headers.TryAddWithoutValidation("Set-Cookie", "session=private-cookie");
                    return response;
                }
            };
            await using var host = await CreateHostAsync(storage.Path, staging.Path, indexer, 1);
            await CreateWantedMovieAsync(host);

            await RunAsync<SearchDueWantedV1>(host);

            var operationId = await host.ScalarAsync("SELECT \"Id\" FROM \"Operations\" WHERE \"OperationTypeId\" = 2");
            var log = host.Services.GetRequiredService<RecentLogs>().Read(100)
                .Single(entry => entry.Category == typeof(WantedAcquisition).FullName);
            StringAssert.Contains(log.Message, $"operation {operationId}, indexer 1");
            StringAssert.Contains(log.Message, diagnostic);
            Assert.IsFalse(log.Message.Contains("private", StringComparison.OrdinalIgnoreCase));
            Assert.IsFalse(log.Message.Contains("https://", StringComparison.OrdinalIgnoreCase));
            Assert.IsFalse(log.Message.Contains(staging.Path, StringComparison.Ordinal));
            Assert.AreEqual(1, indexer.NzbRequests, "Diagnostics must not retry or follow a redirect.");
            // A limit of the indexer is no failure: the grab waits open for the pause.
            Assert.AreEqual((object?)reason ?? DBNull.Value, await host.ScalarAsync("SELECT \"ErrorKey\" FROM \"Operations\" WHERE \"OperationTypeId\" = 2"));
            Assert.AreEqual(reason is null ? (short)1 : (short)4, await host.ScalarAsync("SELECT \"OperationStatusTypeId\" FROM \"Operations\" WHERE \"OperationTypeId\" = 2"));
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"MediaAssets\""));
            Assert.IsFalse(Directory.EnumerateFiles(staging.Path, "*", SearchOption.AllDirectories).Any());
        }

        // An NZB refused with 429 is no failure (Sonarr's pending release): the grab waits in the queue for the indexer's pause, is neither blocked nor searched again,
        // no cycle asks the resting indexer, and once the pause is over the same release is fetched.
        [TestMethod]
        public async Task Usenet_NzbRateLimited_WaitsInTheQueueForThePause_AndTheSameReleaseIsFetchedThen()
        {
            using var storage = new TemporaryDirectory();
            using var staging = new TemporaryDirectory();
            var limited = true;
            var indexer = new FakeIndexer("<nzb />")
            {
                NzbResponse = () => limited
                    ? new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Headers = { RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(2)) } }
                    : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<nzb />", Encoding.UTF8, "application/x-nzb") }
            };
            await using var host = await CreateHostAsync(storage.Path, staging.Path, indexer, 1);
            await CreateWantedMovieAsync(host);

            await RunAsync<SearchDueWantedV1>(host);
            Assert.AreEqual(1, indexer.NzbRequests);
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"RetryAt\" > now() FROM \"AcquisitionConnections\" WHERE \"AcquisitionConnectionTypeId\" = 1"));

            // The download stays open and waits: not failed, no failure in the history, the release not blocked, its link kept protected.
            Assert.AreEqual(true, await host.ScalarAsync("""
                SELECT operation."OperationStatusTypeId" = 1 AND operation."DownloadWaitUntil" > now() + interval '25 minutes'
                    AND release."AcquisitionReleaseStatusTypeId" = 1 AND release."ProtectedDownloadUrl" IS NOT NULL
                FROM "Operations" AS operation JOIN "AcquisitionReleases" AS release ON release."Id" = operation."AcquisitionReleaseId"
                """));
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"ActivityEvents\" WHERE \"ActivityEventTypeId\" IN (2, 8)"));
            Assert.AreEqual(false, await host.ScalarAsync("SELECT position('https' IN encode(\"ProtectedDownloadUrl\", 'escape')) > 0 FROM \"AcquisitionReleases\""));

            // The queue shows it waiting until the pause ends.
            using var queue = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/activity?ActivityFilterTypeId=1&QueueOnly=true");
            Assert.AreEqual(HttpStatusCode.OK, queue.StatusCode, await queue.Content.ReadAsStringAsync());
            Assert.IsNotNull((await queue.Content.ReadFromJsonAsync<PageResult<ActivityItemV1>>())!.Items.Single().WaitUntil);

            // Even a target made due in every cycle searches nothing while it waits, and the downloader leaves the resting indexer alone.
            var searches = indexer.SearchRequests;
            for (var cycle = 0; cycle < 5; cycle++)
            {
                await host.Fixture.RunSqlAsync("UPDATE \"WantedItems\" SET \"NextSearchAt\" = NULL");
                await RunAsync<SearchDueWantedV1>(host);
                await RunAsync<DownloadUsenetV1>(host);
            }

            Assert.AreEqual((1, searches), (indexer.NzbRequests, indexer.SearchRequests));

            // The pause is over: the same release is fetched, with no new search, and the download starts.
            limited = false;
            await Task.Delay(TimeSpan.FromSeconds(2.5));
            await host.Fixture.RunSqlAsync("""
                UPDATE "Operations" SET "DownloadWaitUntil" = now() - interval '1 minute', "StartedAt" = now() - interval '3 hours';
                UPDATE "AcquisitionConnections" SET "RetryAt" = NULL WHERE "AcquisitionConnectionTypeId" = 1;
                """);
            await RunAsync<DownloadUsenetV1>(host);
            Assert.AreEqual((2, searches), (indexer.NzbRequests, indexer.SearchRequests));
            Assert.AreEqual(true, await host.ScalarAsync("""
                SELECT operation."OperationStatusTypeId" = 2 AND operation."DownloadWaitUntil" IS NULL AND release."ProtectedDownloadUrl" IS NULL
                FROM "Operations" AS operation JOIN "AcquisitionReleases" AS release ON release."Id" = operation."AcquisitionReleaseId"
                """));
        }

        [TestMethod]
        public async Task Newznab_CallerCancellation_PropagatesWithoutBecomingAnUnavailableDownload()
        {
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            using var handler = new FakeIndexer("<nzb />") { NzbResponse = () => throw new OperationCanceledException(cancellation.Token) };
            using var http = new HttpClient(handler);
            var client = new NewznabClient(http, new NewznabGate(TimeSpan.Zero));

            await Assert.ThrowsAsync<OperationCanceledException>(() => client.DownloadNzbAsync(new Uri("https://indexer.example.test/getnzb/feature"),
                "unused.nzb", cancellation.Token));
        }

        [TestMethod]
        public async Task Usenet_NzbAccessDenied_LogsSafeDiagnosticsAndPropagatesTheException()
        {
            using var storage = new TemporaryDirectory();
            using var staging = new TemporaryDirectory();
            // Filesystem collisions have different exception types across operating systems.
            var denied = new UnauthorizedAccessException($"{staging.Path}/private-key/job.nzb");
            var indexer = new FakeIndexer("<nzb />") { NzbResponse = () => throw denied };
            await using var host = await CreateHostAsync(storage.Path, staging.Path, indexer, 1);
            await CreateWantedMovieAsync(host);

            var exception = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => RunAsync<SearchDueWantedV1>(host));
            Assert.AreSame(denied, exception);
            // The reservation and the indexer's grab are given back; nothing keeps the target taken.
            Assert.AreEqual((short)4, await host.ScalarAsync("SELECT \"OperationStatusTypeId\" FROM \"Operations\" WHERE \"OperationTypeId\" = 2"));
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT coalesce(sum(\"GrabCount\"), 0)::bigint FROM \"AcquisitionConnections\""));

            var log = host.Services.GetRequiredService<RecentLogs>().Read(100)
                .Single(entry => entry.Category == typeof(WantedAcquisition).FullName);
            StringAssert.Contains(log.Message, "stage transfer: UnauthorizedAccessException");
            Assert.IsFalse(log.Message.Contains(staging.Path, StringComparison.Ordinal));
            Assert.IsFalse(log.Message.Contains(UsenetJob.NzbName, StringComparison.Ordinal));
            Assert.IsFalse(log.Message.Contains("private-key", StringComparison.Ordinal));
            Assert.AreEqual(1, indexer.NzbRequests);

            // The failed search still moves its target on, so the next cycle does not search it again.
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"LastOutcomeKey\" = 'search_failed' AND \"NextSearchAt\" > now() + interval '29 minutes' FROM \"WantedItems\""));
        }

        // A pause of Jularr's own downloader holds at once, even with many connections behind a speed limit: the limit paces the requests, so the running pass
        // ends at its next report instead of behind everything already asked for. The state stays paused, the finished articles are kept and the resume
        // continues from them.
        [TestMethod]
        public async Task Usenet_PauseDuringAPass_EndsThePassAndTheResumeContinuesFromTheKeptArticles()
        {
            using var storage = new TemporaryDirectory();
            using var staging = new TemporaryDirectory();
            await using var news = new FakeNewsServer("reader", "news-secret");
            var bytes = Enumerable.Range(0, 400_000).Select(index => (byte)(index * 7 % 256)).ToArray();
            news.Publish(Feature + ".mkv", bytes, 200);
            await using var host = await CreateHostAsync(storage.Path, staging.Path, new FakeIndexer(news.Nzb(Feature + ".mkv")), news.Port);
            await CreateWantedMovieAsync(host);
            await RunAsync<SearchDueWantedV1>(host);
            var operationId = await host.ScalarAsync("SELECT \"Id\" FROM \"Operations\" WHERE \"OperationTypeId\" = 2");
            await host.Fixture.RunSqlAsync("""
                UPDATE "AcquisitionConnections" SET "MaxConnections" = 50 WHERE "AcquisitionConnectionTypeId" = 6;
                UPDATE "DownloadStorageSettings" SET "MaxBytesPerSecond" = 20000 WHERE "DownloadStorageAreaId" = 1;
                """);

            // The paced download shows its progress as it goes, not only once the line is full.
            var pass = RunAsync<DownloadUsenetV1>(host);
            var showing = System.Diagnostics.Stopwatch.StartNew();
            while (!(bool)(await host.ScalarAsync("SELECT coalesce(\"ProgressPercent\" >= 2, FALSE) FROM \"Operations\" WHERE \"OperationTypeId\" = 2"))!)
            {
                Assert.IsTrue(showing.Elapsed < TimeSpan.FromSeconds(4), "The paced download showed no progress.");
                await Task.Delay(100);
            }

            using (var paused = await host.SendAsync(HttpMethod.Post, $"/api/v1/admin/activity/{operationId}/pause", new PauseActivityDownloadDataV1(true)))
            {
                Assert.AreEqual(HttpStatusCode.OK, paused.StatusCode, await paused.Content.ReadAsStringAsync());
            }

            var stopping = System.Diagnostics.Stopwatch.StartNew();
            await pass;
            Assert.IsTrue(stopping.Elapsed < TimeSpan.FromSeconds(5), $"The pass ran on {stopping.Elapsed} after the pause.");
            var asked = news.Bodies;
            Assert.IsTrue(asked < 100, $"{asked} of 200 articles were asked for despite the pause.");
            var held = await host.ScalarAsync("SELECT \"ProgressPercent\" FROM \"Operations\" WHERE \"OperationTypeId\" = 2");
            Assert.AreEqual((short)3, await host.ScalarAsync("SELECT \"DownloadStateTypeId\" FROM \"Operations\" WHERE \"OperationTypeId\" = 2"));

            // While paused no pass runs and the progress holds.
            Assert.IsFalse(await RunAsync<DownloadUsenetV1>(host));
            Assert.AreEqual((asked, held), (news.Bodies, await host.ScalarAsync("SELECT \"ProgressPercent\" FROM \"Operations\" WHERE \"OperationTypeId\" = 2")));

            // The resume asks only for the articles still open and imports the whole feature.
            using (var resumed = await host.SendAsync(HttpMethod.Post, $"/api/v1/admin/activity/{operationId}/pause", new PauseActivityDownloadDataV1(false)))
            {
                Assert.AreEqual(HttpStatusCode.OK, resumed.StatusCode, await resumed.Content.ReadAsStringAsync());
            }

            await host.Fixture.RunSqlAsync("UPDATE \"DownloadStorageSettings\" SET \"MaxBytesPerSecond\" = NULL WHERE \"DownloadStorageAreaId\" = 1");
            for (var round = 0; round < 5 && await RunAsync<DownloadUsenetV1>(host); round++)
            {
            }

            Assert.AreEqual((short)3, await host.ScalarAsync("SELECT \"OperationStatusTypeId\" FROM \"Operations\" WHERE \"OperationTypeId\" = 2"));
            Assert.IsTrue(news.Bodies <= 200 + 50, $"{news.Bodies} articles were asked for in all; the resume started over.");
            CollectionAssert.AreEqual(bytes, File.ReadAllBytes(Directory.EnumerateFiles(storage.Path, "*.mkv", SearchOption.AllDirectories).Single()));
        }

        // A download taken out during a pass ends that pass at once instead of filling deleted folders until its deadline.
        [TestMethod]
        public async Task Usenet_RemovedDuringAPass_EndsThePass()
        {
            using var storage = new TemporaryDirectory();
            using var staging = new TemporaryDirectory();
            await using var news = new FakeNewsServer("reader", "news-secret");
            news.Publish(Feature + ".mkv", new byte[400_000], 200);
            await using var host = await CreateHostAsync(storage.Path, staging.Path, new FakeIndexer(news.Nzb(Feature + ".mkv")), news.Port);
            await CreateWantedMovieAsync(host);
            await RunAsync<SearchDueWantedV1>(host);
            var operationId = await host.ScalarAsync("SELECT \"Id\" FROM \"Operations\" WHERE \"OperationTypeId\" = 2");
            await host.Fixture.RunSqlAsync("UPDATE \"DownloadStorageSettings\" SET \"MaxBytesPerSecond\" = 20000 WHERE \"DownloadStorageAreaId\" = 1");

            var pass = RunAsync<DownloadUsenetV1>(host);
            while (news.Bodies < 20) await Task.Delay(50);
            using (var removed = await host.SendAsync(HttpMethod.Post, $"/api/v1/admin/activity/{operationId}/remove", new RemoveActivityDownloadDataV1(false)))
            {
                Assert.AreEqual(HttpStatusCode.OK, removed.StatusCode, await removed.Content.ReadAsStringAsync());
            }

            var stopping = System.Diagnostics.Stopwatch.StartNew();
            await pass;
            Assert.IsTrue(stopping.Elapsed < TimeSpan.FromSeconds(5), $"The pass ran on {stopping.Elapsed} after the removal.");
            Assert.IsTrue(news.Bodies < 100, $"{news.Bodies} of 200 articles were asked for despite the removal.");
            Assert.AreEqual(("download_removed", (object)DBNull.Value), ((string)(await host.ScalarAsync("SELECT \"ErrorKey\" FROM \"Operations\" WHERE \"OperationTypeId\" = 2"))!,
                await host.ScalarAsync("SELECT \"AttentionKey\" FROM \"Operations\" WHERE \"OperationTypeId\" = 2")));
        }

        [TestMethod]
        public async Task Usenet_UnsetJobLimitAllowsReleasesAnnouncingMoreThanTwentyGiB()
        {
            using var storage = new TemporaryDirectory();
            using var staging = new TemporaryDirectory();
            await using var news = new FakeNewsServer("reader", "news-secret");
            var bytes = new byte[300_000];
            news.Publish(Feature + ".mkv", bytes, 3);
            var nzb = System.Text.RegularExpressions.Regex.Replace(news.Nzb(Feature + ".mkv"), "bytes=\"[0-9]+\"", "bytes=\"32212254720\"");
            await using var host = await CreateHostAsync(storage.Path, staging.Path, new FakeIndexer(nzb), news.Port);

            await CreateWantedMovieAsync(host);
            await RunAsync<SearchDueWantedV1>(host);
            await RunAsync<DownloadUsenetV1>(host);

            Assert.AreEqual((short)3, await host.ScalarAsync("SELECT \"OperationStatusTypeId\" FROM \"Operations\" WHERE \"OperationTypeId\" = 2"));
            var imported = Directory.EnumerateFiles(storage.Path, "*.mkv", SearchOption.AllDirectories).Single();
            CollectionAssert.AreEqual(bytes, File.ReadAllBytes(imported));
        }

        [TestMethod]
        public async Task Usenet_JobLimitStopsDownloadBeforeCreatingArticleFiles()
        {
            using var storage = new TemporaryDirectory();
            using var staging = new TemporaryDirectory();
            await using var news = new FakeNewsServer("reader", "news-secret");
            news.Publish(Feature + ".mkv", new byte[300_000], 3);
            await using var host = await CreateHostAsync(storage.Path, staging.Path, new FakeIndexer(news.Nzb(Feature + ".mkv")), news.Port, maxJobBytes: 1_024);

            await CreateWantedMovieAsync(host);
            await RunAsync<SearchDueWantedV1>(host);
            await RunAsync<DownloadUsenetV1>(host);

            Assert.AreEqual("usenet_disk_budget", await host.ScalarAsync("SELECT \"AttentionKey\" FROM \"Operations\" WHERE \"OperationTypeId\" = 2"));
            Assert.IsFalse(Directory.EnumerateFiles(staging.Path, "*.mkv", SearchOption.AllDirectories).Any(),
                "An over-budget NZB must not start writing article files.");
        }

        [TestMethod]
        public async Task Usenet_ConcurrentArticleExtentCannotExceedConfiguredJobBudget()
        {
            using var staging = new TemporaryDirectory();
            await using var news = new FakeNewsServer("reader", "news-secret");
            var bytes = Enumerable.Range(0, 6_000).Select(index => (byte)index).ToArray();
            news.Publish("quota.mkv", bytes, 3);
            var files = NzbReader.Read(new MemoryStream(Encoding.UTF8.GetBytes(news.Nzb("quota.mkv")))).Files;
            var server = new UsenetServer("127.0.0.1", news.Port, false, "reader", "news-secret", 3);
            await using var downloader = new UsenetDownloader();

            await Assert.ThrowsAsync<UsenetStorageBudgetException>(async () =>
                await downloader.DownloadAsync(server, files, staging.Path, new HashSet<string>(), DateTimeOffset.UtcNow.AddSeconds(15), 2_500, CancellationToken.None));
            Assert.IsTrue(new FileInfo(Path.Combine(staging.Path, "quota.mkv")).Length <= 2_500,
                "Even valid, overlapping yEnc writes must never grow the article file beyond the quota.");
        }

        [TestMethod]
        public async Task Usenet_FinishedArticlesStillCountTowardTheJobBudget()
        {
            using var staging = new TemporaryDirectory();
            File.WriteAllBytes(Path.Combine(staging.Path, "finished.mkv"), new byte[3_000]);
            var file = new NzbFile("finished.mkv", [new NzbSegment(1, 2_000, "finished@example.test")]);
            var server = new UsenetServer("127.0.0.1", 1, false, null, null, 1);
            await Assert.ThrowsAsync<UsenetStorageBudgetException>(async () => await new UsenetDownloader().DownloadAsync(server, [file], staging.Path,
                new HashSet<string> { "finished@example.test" }, DateTimeOffset.UtcNow.AddSeconds(1), 2_500, CancellationToken.None));
            Assert.AreEqual(3_000, new FileInfo(Path.Combine(staging.Path, "finished.mkv")).Length);
        }

        [TestMethod]
        public async Task Usenet_OverflowingNzbSizeWaitsWithoutCreatingArticleFiles()
        {
            using var storage = new TemporaryDirectory();
            using var staging = new TemporaryDirectory();
            await using var news = new FakeNewsServer("reader", "news-secret");
            news.Publish(Feature + ".mkv", new byte[300_000], 3);
            var nzb = System.Text.RegularExpressions.Regex.Replace(news.Nzb(Feature + ".mkv"), "bytes=\"[0-9]+\"", "bytes=\"9223372036854775807\"");
            await using var host = await CreateHostAsync(storage.Path, staging.Path, new FakeIndexer(nzb), news.Port);
            await CreateWantedMovieAsync(host);
            await RunAsync<SearchDueWantedV1>(host);
            await RunAsync<DownloadUsenetV1>(host);
            Assert.AreEqual("usenet_disk_budget", await host.ScalarAsync("SELECT \"AttentionKey\" FROM \"Operations\" WHERE \"OperationTypeId\" = 2"));
            Assert.IsFalse(Directory.EnumerateFiles(staging.Path, "*.mkv", SearchOption.AllDirectories).Any());
        }

        // An NZB that names nothing to fetch, or a part without its size, is a fault of the release: it is excluded once, not fetched again and again or left waiting for ever.
        [TestMethod]
        [DataRow("empty")]
        [DataRow("not-xml")]
        [DataRow("no-size")]
        public async Task Usenet_AnNzbThatCannotBeUsed_FailsTheRelease(string fault)
        {
            using var storage = new TemporaryDirectory();
            using var staging = new TemporaryDirectory();
            await using var news = new FakeNewsServer("reader", "news-secret");
            news.Publish(Feature + ".mkv", new byte[100_000], 2);
            var nzb = fault switch
            {
                "empty" => "<nzb />",
                "not-xml" => "<nzb",
                _ => System.Text.RegularExpressions.Regex.Replace(news.Nzb(Feature + ".mkv"), " bytes=\"[0-9]+\"", "")
            };
            await using var host = await CreateHostAsync(storage.Path, staging.Path, new FakeIndexer(nzb), news.Port);
            await CreateWantedMovieAsync(host);
            await RunAsync<SearchDueWantedV1>(host);
            await RunAsync<DownloadUsenetV1>(host);

            Assert.AreEqual("usenet_nzb_unreadable", await host.ScalarAsync("SELECT \"ReasonKey\" FROM \"AcquisitionReleases\""));
            Assert.AreEqual((short)3, await host.ScalarAsync("SELECT \"AcquisitionReleaseStatusTypeId\" FROM \"AcquisitionReleases\""));
            Assert.AreEqual((short)4, await host.ScalarAsync("SELECT \"OperationStatusTypeId\" FROM \"Operations\" WHERE \"OperationTypeId\" = 2"));
        }

        [TestMethod]
        public void NativeDownload_RejectsSymbolicWorkspaceAncestors()
        {
            if (!OperatingSystem.IsLinux())
            {
                Assert.Inconclusive("Linux CI verifies symbolic mount aliases without Windows developer-mode permissions.");
            }

            using var directory = new TemporaryDirectory();
            using var target = new TemporaryDirectory();
            var alias = Path.Combine(directory.Path, "alias");
            Directory.CreateSymbolicLink(alias, target.Path);
            Assert.IsNull(StorageFileSystem.DownloadFilesystemIdentity(alias));
            Directory.CreateDirectory(Path.Combine(target.Path, "nested"));
            Assert.IsNull(StorageFileSystem.DownloadFilesystemIdentity(Path.Combine(alias, "nested")));
            Assert.IsNull(StorageFileSystem.DownloadFilesystemIdentity("/dev/shm"), "RAM-backed filesystems are not persistent download targets.");
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public async Task Usenet_OwnDownloaderFetchesTheNzbAndArticlesAndImports(bool directSmbTarget)
        {
            using var storage = new TemporaryDirectory();
            using var staging = new TemporaryDirectory();
            var movie = Enumerable.Range(0, 300_000).Select(index => (byte)(index * 7 % 256)).ToArray();
            await using var news = new FakeNewsServer("reader", "news-secret");
            news.Publish(Feature + ".mkv", movie, 3);
            var indexer = new FakeIndexer(news.Nzb(Feature + ".mkv"));
            await using var host = await CreateHostAsync(storage.Path, staging.Path, indexer, news.Port);
            if (directSmbTarget)
            {
                using var updatedMount = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/storage/mounts/1",
                    new SaveStorageMountDataV1("Library NAS", StorageProtocolType.Smb, "nas.test", "/media", "3.1.1", "jularr", null, false, "secret"));
                Assert.AreEqual(HttpStatusCode.OK, updatedMount.StatusCode, await updatedMount.Content.ReadAsStringAsync());
                host.Services.GetRequiredService<SmbShares>().Get(1, 2, () => new SmbSession(new FakeSmbStore(Path.Combine(storage.Path, "1")), () => { }));
            }

            // A login and one command prove the news server; the password is never shown again.
            using var tested = await host.SendAsync(HttpMethod.Post, Connections + "/2/test");
            Assert.IsTrue((await tested.Content.ReadFromJsonAsync<AcquisitionConnectionTestV1>())!.IsAvailable);
            using var listed = await host.SendAsync(HttpMethod.Get, Connections);
            Assert.IsFalse((await listed.Content.ReadAsStringAsync()).Contains("news-secret", StringComparison.Ordinal));

            // The automatic search hands the release to Jularr itself; the NZB waits in staging.
            await CreateWantedMovieAsync(host);
            await RunAsync<SearchDueWantedV1>(host);
            Assert.AreEqual("usenet", await host.ScalarAsync("SELECT \"ExternalId\" FROM \"Operations\" WHERE \"OperationTypeId\" = 2"));
            Assert.AreEqual(1, indexer.NzbRequests);

            // Passes download the articles, the import places the feature like any client's.
            for (var pass = 0; pass < 5 && await RunAsync<DownloadUsenetV1>(host); pass++)
            {
            }

            var feature = Path.Combine(storage.Path, "1", "Movies", "Example Movie (2020)", "Example Movie (2020) [WEBDL-1080p].mkv");
            Assert.IsTrue(File.Exists(feature));
            CollectionAssert.AreEqual(movie, File.ReadAllBytes(feature));
            Assert.AreEqual((short)3, await host.ScalarAsync("SELECT \"OperationStatusTypeId\" FROM \"Operations\" WHERE \"OperationTypeId\" = 2"));
            Assert.AreEqual(0, Directory.EnumerateFiles(staging.Path, "*", SearchOption.AllDirectories).Count());
            Assert.IsTrue(news.Logins.All(login => login == "reader:news-secret"));
        }

        // A provider's 502 means the account holds all its connections, not that the login is wrong; each says what it is.
        [TestMethod]
        public async Task Usenet_ConnectionLimitAndWrongLogin_AreToldApart()
        {
            using var storage = new TemporaryDirectory();
            using var staging = new TemporaryDirectory();
            await using var news = new FakeNewsServer("reader", "news-secret");
            news.Publish(Feature + ".mkv", new byte[1000], 1);
            await using var host = await CreateHostAsync(storage.Path, staging.Path, new FakeIndexer(news.Nzb(Feature + ".mkv")), news.Port);
            news.ConnectionLimit = true;
            using var limited = await host.SendAsync(HttpMethod.Post, Connections + "/2/test");
            var limit = (await limited.Content.ReadFromJsonAsync<AcquisitionConnectionTestV1>())!;
            Assert.IsFalse(limit.IsAvailable);
            Assert.AreEqual("usenet_connection_limit", limit.ErrorKey);

            news.ConnectionLimit = false;
            await host.Fixture.RunSqlAsync("UPDATE \"AcquisitionConnections\" SET \"Username\" = 'someone-else' WHERE \"Id\" = 2");
            using var wrong = await host.SendAsync(HttpMethod.Post, Connections + "/2/test");
            var login = (await wrong.Content.ReadFromJsonAsync<AcquisitionConnectionTestV1>())!;
            Assert.IsFalse(login.IsAvailable);
            Assert.AreEqual("usenet_credentials_rejected", login.ErrorKey);
        }

        [TestMethod]
        public async Task Usenet_MissingArticlesWithoutRepairFiles_FailTheRelease()
        {
            using var storage = new TemporaryDirectory();
            using var staging = new TemporaryDirectory();
            await using var news = new FakeNewsServer("reader", "news-secret");
            news.Publish(Feature + ".mkv", new byte[100_000], 2);
            news.Remove(Feature + ".mkv", 2);
            await using var host = await CreateHostAsync(storage.Path, staging.Path, new FakeIndexer(news.Nzb(Feature + ".mkv")), news.Port);
            await CreateWantedMovieAsync(host);
            await RunAsync<SearchDueWantedV1>(host);
            await RunAsync<DownloadUsenetV1>(host);
            Assert.AreEqual("usenet_incomplete", await host.ScalarAsync("SELECT \"ReasonKey\" FROM \"AcquisitionReleases\""), "The release says why it failed.");
            Assert.IsTrue(Directory.EnumerateFiles(staging.Path, UsenetJob.NzbName, SearchOption.AllDirectories).Any(),
                "A failed release retains its own job files until explicit cancellation or a successful import.");
        }

        [TestMethod]
        public async Task Usenet_PackedReleaseWithoutExtractor_WaitsWithoutRetryingAtOnce()
        {
            using var storage = new TemporaryDirectory();
            using var staging = new TemporaryDirectory();
            await using var news = new FakeNewsServer("reader", "news-secret");
            news.Publish(Feature + ".rar", new byte[50_000], 2);
            await using var host = await CreateHostAsync(storage.Path, staging.Path, new FakeIndexer(news.Nzb(Feature + ".rar")), news.Port);
            await CreateWantedMovieAsync(host);
            await RunAsync<SearchDueWantedV1>(host);

            // The download finishes, the unpacking waits for the configured program and the worker rests.
            await RunAsync<DownloadUsenetV1>(host);
            Assert.AreEqual("usenet_extractor_missing", await host.ScalarAsync("SELECT \"AttentionKey\" FROM \"Operations\" WHERE \"OperationTypeId\" = 2"));
            var logins = news.Logins.Count;
            Assert.IsFalse(await RunAsync<DownloadUsenetV1>(host));
            Assert.AreEqual(logins, news.Logins.Count);
        }

        [TestMethod]
        public void Usenet_YencAndNzb_DecodeCheckAndRejectInjection()
        {
            // yEnc parts land at their offset and carry a checksum.
            var data = Enumerable.Range(0, 1000).Select(index => (byte)index).ToArray();
            var part = YencDecoder.Decode(Encoding.Latin1.GetBytes(FakeNewsServer.Encode("a.bin", data, 501, 1000, 2000)));
            Assert.AreEqual(500L, part.Offset);
            Assert.IsTrue(part.IsIntact);
            CollectionAssert.AreEqual(data[500..], part.Data);
            var broken = System.Text.RegularExpressions.Regex.Replace(FakeNewsServer.Encode("a.bin", data, 501, 1000, 2000), "pcrc32=[0-9a-f]+", "pcrc32=00000000");
            Assert.IsFalse(YencDecoder.Decode(Encoding.Latin1.GetBytes(broken)).IsIntact);

            // Message ids with line breaks or brackets never reach the server; names never leave the folder.
            var nzb = """
                <nzb xmlns="http://www.newzbin.com/DTD/2003/nzb">
                  <file subject="&quot;../../evil.mkv&quot; yEnc (1/2)"><segments>
                    <segment bytes="10" number="1">good@example.test</segment>
                    <segment bytes="10" number="2">bad@example.test&#13;&#10;QUIT</segment>
                    <segment bytes="10" number="3">&lt;x&gt;y@example.test</segment>
                  </segments></file>
                </nzb>
                """;
            var file = NzbReader.Read(new MemoryStream(Encoding.UTF8.GetBytes(nzb))).Files.Single();
            Assert.AreEqual("evil.mkv", file.FileName);
            CollectionAssert.AreEqual(new[] { "good@example.test" }, file.Segments.Select(segment => segment.MessageId).ToArray());
        }

        [TestMethod]
        public void Usenet_IndexerNzb_ReadsPlainSubjectNamesAndThePassword()
        {
            // Subjects as indexers post them: plain names with a part counter, quoted obfuscated volumes.
            var nzb = """
                <nzb xmlns="http://www.newzbin.com/DTD/2003/nzb">
                  <head><meta type="category">TV - DE &gt; HD</meta><meta type="password">Pa ss-word!</meta></head>
                  <file subject="House.of.the.Dragon.S02E05.German.AC3.DL.1080p.BluRay.x265-FuN.mkv (1/0)"><segments><segment bytes="10" number="1">a@example.test</segment></segments></file>
                  <file subject="[DKB] Bungo Stray Dogs WAN! - S02E01 [1080p][HEVC x265 10bit][Multi-Subs][F64913DD].mkv (1/0)"><segments><segment bytes="10" number="1">b@example.test</segment></segments></file>
                  <file subject="[02/19] - &quot;FNxeAX81zGnyb3jkqEK6Mh.part01.rar&quot; yEnc  104857600 (1/100)"><segments><segment bytes="10" number="1">c@example.test</segment></segments></file>
                  <file subject="[03/19] - Show.S01E01.mkv yEnc 104857600 (1/100)"><segments><segment bytes="10" number="1">d@example.test</segment></segments></file>
                  <file subject=""><segments><segment bytes="10" number="1">e@example.test</segment></segments></file>
                </nzb>
                """;
            var content = NzbReader.Read(new MemoryStream(Encoding.UTF8.GetBytes(nzb)));
            CollectionAssert.AreEqual(new[]
            {
                "House.of.the.Dragon.S02E05.German.AC3.DL.1080p.BluRay.x265-FuN.mkv", "[DKB] Bungo Stray Dogs WAN! - S02E01 [1080p][HEVC x265 10bit][Multi-Subs][F64913DD].mkv",
                "FNxeAX81zGnyb3jkqEK6Mh.part01.rar", "Show.S01E01.mkv", "file5"
            }, content.Files.Select(file => file.FileName).ToArray());
            Assert.AreEqual("Pa ss-word!", content.Password);

            // A password with a line break is not usable; the placeholder stays.
            var broken = nzb.Replace("Pa ss-word!", "Pa ss&#10;word", StringComparison.Ordinal);
            Assert.IsNull(NzbReader.Read(new MemoryStream(Encoding.UTF8.GetBytes(broken))).Password);
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public async Task Usenet_PlainSubjectOrProtectedArchive_ImportsTheFeature(bool passworded)
        {
            if (passworded && OperatingSystem.IsWindows()) Assert.Inconclusive("The stand-in 7-Zip is a shell script.");
            using var storage = new TemporaryDirectory();
            using var staging = new TemporaryDirectory();
            using var tools = new TemporaryDirectory();
            var movie = Enumerable.Range(0, 200_000).Select(index => (byte)(index * 11 % 256)).ToArray();
            await using var news = new FakeNewsServer("reader", "news-secret");

            // One release has a plain subject, the other a protected archive whose password is in the NZB head.
            var name = passworded ? "FNxeAX81zGnyb3jkqEK6Mh.part01.rar" : Feature + ".mkv";
            news.Publish(name, movie, 2);
            var nzb = passworded
                ? news.Nzb(name).Replace("<file ", "<head><meta type=\"password\">Pa ss-word!</meta></head><file ", StringComparison.Ordinal)
                : System.Text.RegularExpressions.Regex.Replace(news.Nzb(name), "subject=\"[^\"]*\"", $"subject=\"{name} (1/0)\"");
            var sevenZip = Path.Combine(tools.Path, "7z");
            File.WriteAllText(sevenZip, SevenZip.Replace("$FEATURE", Feature, StringComparison.Ordinal).Replace("\r\n", "\n", StringComparison.Ordinal));
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(sevenZip, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            await using var host = await CreateHostAsync(storage.Path, staging.Path, new FakeIndexer(nzb), news.Port, sevenZip: passworded ? sevenZip : null);
            await CreateWantedMovieAsync(host);
            await RunAsync<SearchDueWantedV1>(host);
            for (var pass = 0; pass < 5 && await RunAsync<DownloadUsenetV1>(host); pass++)
            {
            }

            // The feature arrives under its real name, so the import recognizes it.
            var feature = Path.Combine(storage.Path, "1", "Movies", "Example Movie (2020)", "Example Movie (2020) [WEBDL-1080p].mkv");
            Assert.IsTrue(File.Exists(feature), $"{await host.ScalarAsync("SELECT concat(\"ErrorKey\", ' ', \"AttentionKey\") FROM \"Operations\" WHERE \"OperationTypeId\" = 2")}");
            CollectionAssert.AreEqual(movie, File.ReadAllBytes(feature));
            Assert.AreEqual((short)3, await host.ScalarAsync("SELECT \"OperationStatusTypeId\" FROM \"Operations\" WHERE \"OperationTypeId\" = 2"));
        }

        // Stand-in 7-Zip: lists and unpacks only with the release's password, as a protected archive does.
        private const string SevenZip = """
            #!/bin/sh
            command=$1
            for argument
            do
              case "$argument" in
                -p*) password=${argument#-p} ;;
                -o*) output=${argument#-o} ;;
              esac
              archive=$argument
            done
            [ "$password" = "Pa ss-word!" ] || exit 2
            case "$command" in
              l) printf 'Path = $FEATURE.mkv\nSize = %s\n' "$(wc -c < "$archive" | tr -d ' ')" ;;
              x) cat "$archive" > "$output/$FEATURE.mkv" ;;
              *) exit 7 ;;
            esac
            """;

        private static async Task<Host> CreateHostAsync(string storage, string staging, FakeIndexer indexer, int newsPort, long? maxJobBytes = null, string? sevenZip = null)
        {
            var settings = new Dictionary<string, string> { ["Storage:LocalPaths:2"] = staging };
            if (sevenZip is not null) settings["Usenet:SevenZipPath"] = sevenZip;
            var host = await LibraryTests.CreateHostAsync(storage, settings: settings,
                services: services => services.AddHttpClient<NewznabClient>().ConfigurePrimaryHttpMessageHandler(() => indexer));
            var mountId = await LibraryTests.CreateMountAsync(host);
            await host.Fixture.RunSqlAsync("UPDATE \"StorageMounts\" SET \"IsReadOnly\" = FALSE");
            Directory.CreateDirectory(Path.Combine(storage, mountId.ToString(CultureInfo.InvariantCulture), "Movies"));
            await LibraryTests.CreateRootAsync(host, mountId, "Movies", MediaType.Movie);

            // A news server is a host with SSL; a web address belongs to the other connections.
            using var web = await host.SendAsync(HttpMethod.Post, Connections,
                new SaveAcquisitionConnectionDataV1("News", AcquisitionConnectionType.Usenet, "https://news.example.test", null, true, 10, [], null, null, null, "reader", 2, host: "news.example.test",
                    useSsl: true));
            Assert.AreEqual(HttpStatusCode.BadRequest, web.StatusCode, await web.Content.ReadAsStringAsync());
            using var hostless = await host.SendAsync(HttpMethod.Post, Connections,
                new SaveAcquisitionConnectionDataV1("Indexer", AcquisitionConnectionType.Newznab, "https://indexer.example.test/", null, true, 10, [], null, null, null, host: "news.example.test"));
            Assert.AreEqual(HttpStatusCode.BadRequest, hostless.StatusCode, await hostless.Content.ReadAsStringAsync());
            foreach (var data in new[]
            {
                new SaveAcquisitionConnectionDataV1("Indexer", AcquisitionConnectionType.Newznab, "https://indexer.example.test/", "indexer-key", true, 10, [], null, null, null),
                new SaveAcquisitionConnectionDataV1("News", AcquisitionConnectionType.Usenet, null, "news-secret", true, 10, [], null, null, null, "reader", 2, host: "127.0.0.1",
                    port: newsPort, useSsl: false)
            })
            {
                using var created = await host.SendAsync(HttpMethod.Post, Connections, data);
                Assert.AreEqual(HttpStatusCode.OK, created.StatusCode, await created.Content.ReadAsStringAsync());
            }

            await DownloadStorageTests.ConfigureAsync(host, staging, DownloadStorageArea.Usenet, maxJobBytes);
            return host;
        }

        private static async Task CreateWantedMovieAsync(Host host)
        {
            using var created = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works", new CreateWorkDataV1(MediaType.Movie, "Example Movie", 2020));
            var work = (await created.Content.ReadFromJsonAsync<WorkDetailsV1>())!;
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "AcquisitionRequests" ("Id", "WorkId", "RequestedByProfileId", "RequestedByAccountId", "UiLocaleId", "AcquisitionRequestStatusTypeId", "DecidedByAccountId", "DecidedAt")
                VALUES (500, {work.Id}, 202, 42, 1, 2, 41, now());
                INSERT INTO "WantedItems" ("Id", "WorkId") VALUES (600, {work.Id});
                INSERT INTO "RequestTargets" ("AcquisitionRequestId", "WantedItemId") VALUES (500, 600);
                """);
        }

        private static async Task<bool> RunAsync<TService>(Host host) where TService : Service.Core.SystemService<AcquisitionCycleParametersV1, NoData>
        {
            await using var scope = host.Services.CreateAsyncScope();
            return (await scope.ServiceProvider.GetRequiredService<TService>().ExecuteAsync<UpdateResult>(new AcquisitionCycleParametersV1(), default)).Success;
        }

        private sealed class FakeIndexer(string nzb) : HttpMessageHandler
        {
            public int NzbRequests { get; private set; }
            public int SearchRequests { get; private set; }
            public Func<HttpResponseMessage>? NzbResponse { get; init; }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var uri = request.RequestUri!;
                if (uri.AbsolutePath == "/getnzb/feature")
                {
                    NzbRequests++;
                    return Task.FromResult(NzbResponse?.Invoke() ?? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(nzb, Encoding.UTF8, "application/x-nzb") });
                }

                if (!uri.Query.Contains("t=caps", StringComparison.Ordinal)) SearchRequests++;
                var body = uri.Query.Contains("t=caps", StringComparison.Ordinal)
                    ? """<caps><limits max="100" default="100" /><searching><search available="yes" supportedParams="q" /><movie-search available="yes" supportedParams="q" /></searching></caps>"""
                    : $"""<rss><channel><item><title>{Feature}</title><guid>feature</guid><link>https://indexer.example.test/getnzb/feature</link><size>2000000000</size></item></channel></rss>""";
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/rss+xml") });
            }
        }

        // A loopback news server speaking just enough NNTP: login, DATE, BODY with dot-stuffing, QUIT.
        internal sealed class FakeNewsServer : IAsyncDisposable
        {
            private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
            private readonly CancellationTokenSource _stop = new();
            private readonly Dictionary<string, string> _articles = new(StringComparer.Ordinal);
            private readonly Dictionary<string, List<(string Id, int Bytes)>> _files = new(StringComparer.Ordinal);
            private readonly string _user;
            private readonly string _password;
            private readonly Task _accepting;

            public FakeNewsServer(string user, string password)
            {
                _user = user;
                _password = password;
                _listener.Start();
                _accepting = AcceptAsync();
            }

            public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
            public List<string> Logins { get; } = [];
            public bool ConnectionLimit { get; set; }
            public int Bodies;

            public void Publish(string name, byte[] data, int parts)
            {
                var size = (data.Length + parts - 1) / parts;
                var segments = new List<(string, int)>();
                for (var part = 0; part < parts; part++)
                {
                    var begin = part * size;
                    var end = Math.Min(data.Length, begin + size);
                    var id = $"{name}.{part + 1}@news.example.test";
                    _articles[id] = Encode(name, data, begin + 1, end, data.Length);
                    segments.Add((id, end - begin));
                }

                _files[name] = segments;
            }

            public void Remove(string name, int part) => _articles.Remove(_files[name][part - 1].Id);

            public string Nzb(string name) => $"""
                <?xml version="1.0" encoding="utf-8"?>
                <nzb xmlns="http://www.newzbin.com/DTD/2003/nzb">
                  <file poster="tester" date="1700000000" subject="Example [1/1] - &quot;{name}&quot; yEnc (1/{_files[name].Count})">
                    <groups><group>alt.binaries.test</group></groups>
                    <segments>{string.Concat(_files[name].Select((segment, index) => $"""<segment bytes="{segment.Bytes}" number="{index + 1}">{segment.Id}</segment>"""))}</segments>
                  </file>
                </nzb>
                """;

            public static string Encode(string name, byte[] data, int begin, int end, int size)
            {
                var slice = data[(begin - 1)..end];
                var text = new StringBuilder();
                text.Append($"=ybegin part=1 line=128 size={size} name={name}\r\n=ypart begin={begin} end={end}\r\n");
                var column = 0;
                foreach (var value in slice)
                {
                    var encoded = (byte)(value + 42);
                    if (encoded is 0 or 10 or 13 or 61)
                    {
                        text.Append('=');
                        encoded = (byte)(encoded + 64);
                        column++;
                    }

                    text.Append((char)encoded);
                    if (++column >= 128)
                    {
                        text.Append("\r\n");
                        column = 0;
                    }
                }

                var crc = YencDecoder.Checksum(slice).ToString("x8", CultureInfo.InvariantCulture);
                return text.Append($"\r\n=yend size={slice.Length} part=1 pcrc32={crc}\r\n").ToString();
            }

            private async Task AcceptAsync()
            {
                while (!_stop.IsCancellationRequested)
                {
                    TcpClient client;
                    try
                    {
                        client = await _listener.AcceptTcpClientAsync(_stop.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }

                    _ = ServeAsync(client);
                }
            }

            private async Task ServeAsync(TcpClient client)
            {
                using (client)
                {
                    var stream = client.GetStream();
                    using var reader = new StreamReader(stream, Encoding.Latin1);
                    if (ConnectionLimit)
                    {
                        await Write(stream, "502 too many connections\r\n");
                        return;
                    }

                    await Write(stream, "200 fake news ready\r\n");
                    string? user = null;
                    while (await reader.ReadLineAsync() is { } line)
                    {
                        var parts = line.Split(' ', 3);
                        switch (parts[0].ToUpperInvariant())
                        {
                            case "AUTHINFO" when parts[1] == "USER":
                                user = parts[2];
                                await Write(stream, "381 password\r\n");
                                break;
                            case "AUTHINFO":
                                lock (Logins) Logins.Add(user + ":" + parts[2]);
                                await Write(stream, user == _user && parts[2] == _password ? "281 welcome\r\n" : "481 no\r\n");
                                break;
                            case "DATE":
                                await Write(stream, "111 20261013120000\r\n");
                                break;
                            case "BODY" when _articles.TryGetValue(parts[1].Trim('<', '>'), out var article):
                                Interlocked.Increment(ref Bodies);
                                var stuffed = string.Join("\r\n", article.Split("\r\n").Select(text => text.StartsWith('.') ? "." + text : text));
                                await Write(stream, "222 0 body\r\n" + stuffed + (stuffed.EndsWith("\r\n", StringComparison.Ordinal) ? "" : "\r\n") + ".\r\n");
                                break;
                            case "BODY":
                                await Write(stream, "430 no such article\r\n");
                                break;
                            case "QUIT":
                                await Write(stream, "205 bye\r\n");
                                return;
                            default:
                                await Write(stream, "500 what\r\n");
                                break;
                        }
                    }
                }
            }

            private static Task Write(NetworkStream stream, string text) => stream.WriteAsync(Encoding.Latin1.GetBytes(text)).AsTask();

            public async ValueTask DisposeAsync()
            {
                await _stop.CancelAsync();
                _listener.Stop();
                await _accepting;
                _stop.Dispose();
            }
        }
    }
}
