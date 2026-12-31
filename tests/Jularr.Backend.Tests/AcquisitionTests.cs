using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Xml.Linq;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Acquisition.V1;
using Jularr.Backend.Data.Admin.Activity.V1;
using Jularr.Backend.Data.Admin.Library.V1;
using Jularr.Backend.Data.Admin.Media.V1;
using Jularr.Backend.Data.Admin.Provider.V1;
using Jularr.Backend.Data.Admin.Storage.V1;
using Jularr.Backend.Data.Admin.Wanted.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Enums.Library;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Operation;
using Jularr.Workers;
using Microsoft.Extensions.Logging.Abstractions;
using Jularr.Backend.Data.Enums.Provider;
using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Data.Enums.Storage;
using Jularr.Backend.Data.Logic.Acquisition;
using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Data.System.Acquisition.V1;
using Jularr.Backend.Data.System.Provider.V1;
using Jularr.Backend.Data.User.Library.V1;
using Jularr.Backend.Data.User.Request.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Acquisition;
using Jularr.Backend.Logic.Library;
using Jularr.Backend.Service.System.Acquisition.V1;
using Jularr.Backend.Service.System.Provider.V1;
using Jularr.Frontend.Framework;
using Jularr.Integrations.Data.Newznab;
using Jularr.Integrations.Data.Sabnzbd;
using Jularr.Integrations.Data.Storage;
using Jularr.Integrations.Logic.Newznab;
using Jularr.Integrations.Logic.Sabnzbd;
using Jularr.Integrations.Logic.Storage;
using Jularr.Integrations.Logic.Tmdb;
using Microsoft.Extensions.DependencyInjection;
using TemporaryDirectory = Jularr.Backend.Tests.LibraryTests.TemporaryDirectory;
using WorkEpisodeV1 = Jularr.Backend.Data.User.Media.V1.WorkEpisodeV1;
using WorkSeasonV1 = Jularr.Backend.Data.User.Media.V1.WorkSeasonV1;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class AcquisitionTests
    {
        private const string Connections = "/api/v1/admin/acquisition/connections";
        private const string Feature = "Example.Movie.2020.1080p.WEB-DL.H264-GRP";
        private const string Lower = "Example.Movie.2020.720p.WEB-DL.H264-GRP";
        [TestMethod]
        public void ReleaseMerge_PreservesTransportAndSourceEvidence()
        {
            var original = new ReleaseOffer("Volume 1", 10, "Novel source", 25, "guid", new Uri("https://source.example.test/file"),
                null, 1_024, DateTimeOffset.UtcNow, ["title"]) { Transport = DownloadTransport.Torrent, IndexerFlags = ["validated"], IsPart = true };
            var repeated = new ReleaseOffer("Volume 1", 10, "Novel source", 25, "guid", new Uri("https://source.example.test/file"),
                null, 1_024, DateTimeOffset.UtcNow, ["alias"]) { IndexerFlags = ["translated"] };

            var result = AcquisitionSelectionLogic.Merge(original, repeated);

            Assert.AreEqual(DownloadTransport.Torrent, result.Transport);
            CollectionAssert.AreEquivalent(new[] { "validated", "translated" }, result.IndexerFlags.ToArray());
            Assert.IsTrue(result.IsPart);
            CollectionAssert.AreEquivalent(new[] { "title", "alias" }, result.Stages.ToArray());
        }


        [TestMethod]
        [DataRow(AcquisitionConnectionType.OpenSubtitles, AcquisitionConnectionType.Qbittorrent)]
        [DataRow(AcquisitionConnectionType.Qbittorrent, AcquisitionConnectionType.OpenSubtitles)]
        public async Task ConnectionEdit_KeepsTheStoredPasswordUntilItIsReplacedOrTheTypeChanges(AcquisitionConnectionType type, AcquisitionConnectionType other)
        {
            const string Route = "/api/v1/admin/acquisition/connections";
            using var storage = new TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);
            await host.Fixture.RunSqlAsync("UPDATE \"InstanceModules\" SET \"IsEnabled\" = TRUE WHERE \"Key\" = 'Acquisition'");

            SaveAcquisitionConnectionDataV1 Connection(string name, AcquisitionConnectionType connectionType, string? password) =>
                new(name, connectionType, "https://client.example.test", connectionType == AcquisitionConnectionType.OpenSubtitles ? "test-key" : null, true, 50, [], null, null, null,
                    username: "test-user", password: password);

            async Task<byte[]?> StoredAsync() => await host.ScalarAsync("SELECT \"ProtectedPassword\" FROM \"AcquisitionConnections\"") as byte[];

            using var created = await host.SendAsync(HttpMethod.Post, Route, Connection("Client", type, "first-password"));
            Assert.AreEqual(HttpStatusCode.OK, created.StatusCode, await created.Content.ReadAsStringAsync());
            var route = Route + "/" + (await created.Content.ReadFromJsonAsync<CreateAcquisitionConnectionResultV1>())!.Id;
            var first = await StoredAsync();
            Assert.IsNotNull(first);

            using var renamed = await host.SendAsync(HttpMethod.Put, route, Connection("Renamed", type, null));
            Assert.AreEqual(HttpStatusCode.OK, renamed.StatusCode, await renamed.Content.ReadAsStringAsync());
            CollectionAssert.AreEqual(first, await StoredAsync());

            using var replaced = await host.SendAsync(HttpMethod.Put, route, Connection("Renamed", type, "second-password"));
            Assert.AreEqual(HttpStatusCode.OK, replaced.StatusCode, await replaced.Content.ReadAsStringAsync());
            var second = await StoredAsync();
            Assert.IsNotNull(second);
            CollectionAssert.AreNotEqual(first, second);

            using var moved = await host.SendAsync(HttpMethod.Put, route, Connection("Renamed", other, null));
            Assert.AreEqual(HttpStatusCode.OK, moved.StatusCode, await moved.Content.ReadAsStringAsync());
            Assert.IsNull(await StoredAsync());
        }

        [TestMethod]
        [DataRow(false, false)]
        [DataRow(true, false)]
        [DataRow(false, true)]
        [DataRow(true, true)]
        public async Task SabDownload_DirectSmbSourceImportsIntoTheSelectedLibrary(bool directSmbTarget, bool connectionRoot)
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet);
            var wantedId = await CreateWantedMovieAsync(host);
            var share = Path.Combine(storage.Path, "share");
            var completed = Path.Combine(share, "downloads", "complete", "movies", Feature);
            Directory.CreateDirectory(Path.GetDirectoryName(completed)!);
            using var sourceMount = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/storage/mounts",
                new SaveStorageMountDataV1("Download NAS", StorageProtocolType.Smb, "nas.test", connectionRoot ? "/media/downloads/complete" : "/media", "3.1.1", "jularr", null, true, "secret"));
            Assert.AreEqual(HttpStatusCode.OK, sourceMount.StatusCode, await sourceMount.Content.ReadAsStringAsync());
            var sourceMountId = (await sourceMount.Content.ReadFromJsonAsync<CreateStorageMountResultV1>())!.Id;
            var sourceStore = new FakeSmbStore(share);
            host.Services.GetRequiredService<SmbShares>().Get(sourceMountId, 1, () => new SmbSession(sourceStore, () => { }));
            if (directSmbTarget)
            {
                Directory.CreateDirectory(Path.Combine(share, "library", "Movies"));
                using var targetMount = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/storage/mounts/1",
                    new SaveStorageMountDataV1("Library NAS", StorageProtocolType.Smb, "nas.test", "/media/library", "3.1.1", "jularr", null, false, "secret"));
                Assert.AreEqual(HttpStatusCode.OK, targetMount.StatusCode, await targetMount.Content.ReadAsStringAsync());
                host.Services.GetRequiredService<SmbShares>().Get(1, 2, () => new SmbSession(new FakeSmbStore(share), () => { }));
            }

            using var mapped = await host.SendAsync(HttpMethod.Put, Connections + "/2", new
            {
                Name = "SAB", AcquisitionConnectionTypeId = AcquisitionConnectionType.Sabnzbd, BaseUrl = "https://sab.example.test",
                ApiKey = (string?)null, IsEnabled = true, Priority = 10, Categories = Array.Empty<int>(), DownloadCategory = "movies",
                RemotePath = "/downloads", LocalPath = connectionRoot ? null : "downloads/complete", DownloadStorageMountId = sourceMountId
            });
            Assert.AreEqual(HttpStatusCode.OK, mapped.StatusCode, await mapped.Content.ReadAsStringAsync());
            using var removed = await host.SendAsync(HttpMethod.Post, $"/api/v1/admin/storage/mounts/{sourceMountId}/removal", new RemoveStorageMountDataV1(1));
            Assert.AreEqual(HttpStatusCode.BadRequest, removed.StatusCode, await removed.Content.ReadAsStringAsync());
            StringAssert.Contains(await removed.Content.ReadAsStringAsync(), "in_use");
            await RunAsync<SearchDueWantedV1>(host);
            Assert.AreEqual(1, usenet.Grabbed.Count);
            usenet.Queue = FakeUsenet.EmptyQueue;
            usenet.History = $$$"""{"history":{"slots":[{"nzo_id":"SABnzbd_nzo_1","name":"Example","status":"Completed","storage":"/downloads/movies/{{{Feature}}}"}]}}""";
            await RunAsync<MonitorDownloadsV1>(host);

            // A completed SAB job is not a completed import: keep it waiting until its source is readable.
            Assert.AreEqual((short)2, await host.ScalarAsync("SELECT \"OperationStatusTypeId\" FROM \"Operations\" WHERE \"OperationTypeId\" = 2"));
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"StoredFiles\" WHERE \"MediaAssetId\" IS NOT NULL"));
            Directory.CreateDirectory(completed);
            File.WriteAllBytes(Path.Combine(completed, Feature + ".mkv"), new byte[4096]);
            var restricted = Directory.CreateDirectory(Path.Combine(completed, "Restricted")).FullName;
            File.WriteAllBytes(Path.Combine(restricted, "extra.mkv"), new byte[1024]);
            sourceStore.DeniedDirectory = restricted;
            await RunAsync<MonitorDownloadsV1>(host);
            Assert.AreEqual((short)2, await host.ScalarAsync("SELECT \"OperationStatusTypeId\" FROM \"Operations\" WHERE \"OperationTypeId\" = 2"));
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"StoredFiles\" WHERE \"MediaAssetId\" IS NOT NULL"));
            sourceStore.DeniedDirectory = null;
            File.Delete(Path.Combine(restricted, "extra.mkv"));
            await RunAsync<MonitorDownloadsV1>(host);

            Assert.AreEqual((short)3, await host.ScalarAsync("SELECT \"OperationStatusTypeId\" FROM \"Operations\" WHERE \"OperationTypeId\" = 2"));
            var library = directSmbTarget ? Path.Combine(share, "library", "Movies") : Path.Combine(storage.Path, "1", "Movies");
            var file = Directory.EnumerateFiles(library, "*.mkv", SearchOption.AllDirectories).Single();
            Assert.AreEqual(4096, new FileInfo(file).Length);
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"StoredFiles\" WHERE \"MediaAssetId\" IS NOT NULL"));
            using var wanted = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/wanted/" + wantedId);
            Assert.IsFalse((await wanted.Content.ReadFromJsonAsync<WantedDetailsV1>())!.IsDownloading);
        }

        [TestMethod]
        [DataRow("../outside")]
        [DataRow("C:\\outside")]
        [DataRow("folder/../../outside")]
        public async Task SabDownload_StorageMappingRejectsPathsOutsideTheConnection(string localPath)
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, new FakeUsenet());
            using var response = await host.SendAsync(HttpMethod.Put, Connections + "/2",
                new SaveAcquisitionConnectionDataV1("SAB", AcquisitionConnectionType.Sabnzbd, "https://sab.example.test", null, true, 10, [],
                    "movies", "/downloads", localPath, downloadStorageMountId: 1));
            Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode, await response.Content.ReadAsStringAsync());
            using var unchanged = await host.SendAsync(HttpMethod.Get, Connections + "/2");
            Assert.IsNull((await unchanged.Content.ReadFromJsonAsync<AcquisitionConnectionDetailsV1>())!.DownloadStorageMountId);
        }

        [TestMethod]
        public async Task SabConnection_DiscoversItsCategoryFolderWithoutAManualRemotePath_AndNoTransactionWaitsMeanwhile()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet);

            // While SABnzbd answers, no request of Jularr holds a transaction open in the database.
            var waiting = new List<long>();
            usenet.WhileAskedForCategories = async () => waiting.Add((long)(await host.ScalarAsync(
                "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND application_name = 'jularr-web' AND state LIKE 'idle in transaction%'"))!);
            using var saved = await host.SendAsync(HttpMethod.Put, Connections + "/2",
                new SaveAcquisitionConnectionDataV1("SAB", AcquisitionConnectionType.Sabnzbd, "https://sab.example.test",
                    null, true, 10, [], "movies", null, downloads.Path));
            Assert.AreEqual(HttpStatusCode.OK, saved.StatusCode, await saved.Content.ReadAsStringAsync());
            CollectionAssert.AreEqual(new[] { 0L }, waiting);
            using var result = await host.SendAsync(HttpMethod.Get, Connections + "/2");
            Assert.AreEqual("/downloads/complete/movies", (await result.Content.ReadFromJsonAsync<AcquisitionConnectionDetailsV1>())!.RemotePath);
        }

        [TestMethod]
        public void SabConnection_RejectsAmbiguousAndUnsafeCategoryPaths()
        {
            const string status = """{"status":{"completedir":"/downloads/complete"}}""";
            Assert.AreEqual("/downloads/complete", SabnzbdClient.ParseCompletedFolder(status));
            Assert.ThrowsExactly<SabnzbdException>(() => SabnzbdClient.ParseCompletedFolder("""[]"""));
            Assert.ThrowsExactly<SabnzbdException>(() => SabnzbdClient.ParseCompletedFolder(status, """{"config":null}""", "tv"));
            Assert.AreEqual("/downloads/complete/default", SabnzbdClient.ParseCompletedFolder(status,
                """{"config":{"categories":[{"name":"*","dir":"default"}]}}""", "*"));
            Assert.AreEqual("/downloads/complete/tv", SabnzbdClient.ParseCompletedFolder(status,
                """{"config":{"categories":[{"name":"tv","dir":"tv"}]}}""", "tv"));
            Assert.AreEqual("/other/completed", SabnzbdClient.ParseCompletedFolder(status,
                """{"config":{"categories":[{"name":"movies","dir":"/other/completed"}]}}""", "movies"));
            Assert.ThrowsExactly<SabnzbdException>(() => SabnzbdClient.ParseCompletedFolder(status,
                """{"config":{"categories":[{"name":"tv","dir":"../outside"}]}}""", "tv"));
            Assert.ThrowsExactly<SabnzbdException>(() => SabnzbdClient.ParseCompletedFolder(status,
                """{"config":{"categories":[{"name":"tv","dir":"tv*"}]}}""", "tv"));
            Assert.ThrowsExactly<SabnzbdException>(() => SabnzbdClient.ParseCompletedFolder(status,
                """{"config":{"categories":[]}}""", "missing"));
            Assert.ThrowsExactly<SabnzbdException>(() => SabnzbdClient.ParseCompletedFolder(status,
                """{"config":{"categories":[{"name":"tv"}]}}""", "tv"));
        }

        [TestMethod]
        public async Task CompletedSabImport_DoesNotFinishWhenDatabaseSkipsTheMediaAssignment()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet);
            await CreateWantedMovieAsync(host);
            await RunAsync<SearchDueWantedV1>(host);
            Assert.AreEqual(1, usenet.Grabbed.Count);

            var completed = Path.Combine(downloads.Path, "movies", Feature);
            Directory.CreateDirectory(completed);
            var sourceFile = Path.Combine(completed, Feature + ".mkv");
            File.WriteAllBytes(sourceFile, new byte[4096]);
            await host.Fixture.RunSqlAsync("""
                CREATE FUNCTION test_skip_imported_media() RETURNS trigger LANGUAGE plpgsql AS 'BEGIN RETURN NULL; END;';
                CREATE TRIGGER test_skip_imported_media BEFORE INSERT ON "StoredFiles"
                    FOR EACH ROW EXECUTE FUNCTION test_skip_imported_media();
                """);

            usenet.Queue = FakeUsenet.EmptyQueue;
            usenet.History = """{"history":{"slots":[{"nzo_id":"SABnzbd_nzo_1","name":"Example","status":"Completed","storage":"/downloads/movies/FEATURE"}]}}"""
                .Replace("FEATURE", Feature, StringComparison.Ordinal);
            await RunAsync<MonitorDownloadsV1>(host);

            Assert.AreEqual((short)2, await host.ScalarAsync("SELECT \"OperationStatusTypeId\" FROM \"Operations\" WHERE \"OperationTypeId\" = 2"));
            Assert.AreEqual("import_assignment_failed", await host.ScalarAsync("SELECT \"AttentionKey\" FROM \"Operations\" WHERE \"OperationTypeId\" = 2"));
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"StoredFiles\" WHERE \"MediaAssetId\" IS NOT NULL"));
            Assert.IsTrue(File.Exists(sourceFile), "A DB assignment failure must never delete a completed SAB download.");
            Assert.AreEqual(0, Directory.EnumerateFiles(storage.Path, "*.mkv", SearchOption.AllDirectories).Count(), "The files placed for the failed import must not stay in the library.");
        }

        // As Sonarr's "Redownload failed": files of a quality the profile does not allow fail the download, exclude its release and search again at once;
        // switched off, the download waits for a person with its reason.
        [TestMethod]
        public async Task CompletedSabImport_QualityNotAllowed_FailsAndSearchesAgainUnlessSwitchedOff()
        {
            foreach (var redownload in new[] { true, false })
            {
                using var storage = new TemporaryDirectory();
                using var downloads = new TemporaryDirectory();
                var usenet = new FakeUsenet();
                await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet, razor: true);
                using (var read = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/activity/failed-handling"))
                {
                    Assert.IsTrue((await read.Content.ReadFromJsonAsync<FailedDownloadHandlingV1>())!.RedownloadFailed, "On by default.");
                    // The Downloads page's card for every downloader saves it.
                    using var page = await host.SendAsync(HttpMethod.Get, "/Admin/Downloads");
                    StringAssert.Contains(await page.Content.ReadAsStringAsync(), "id=\"downloads-redownload-failed\"");
                    using var saved = await host.SendAsync(HttpMethod.Post, "/Admin/Downloads?handler=FailedHandling",
                        new Dictionary<string, string> { ["redownloadFailed"] = redownload ? "true" : "false" });
                    Assert.AreEqual(HttpStatusCode.Redirect, saved.StatusCode, await saved.Content.ReadAsStringAsync());
                    using var again = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/activity/failed-handling");
                    Assert.AreEqual(redownload, (await again.Content.ReadFromJsonAsync<FailedDownloadHandlingV1>())!.RedownloadFailed);
                }

                var movies = (await ReadProfilesAsync(host)).Single(profile => profile.DefaultFor.Contains(AcquisitionMediaKind.Movie));
                using var narrowed = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/acquisition/profiles/" + movies.Id,
                    new SaveAcquisitionProfileDataV1(movies.Name, movies.MediaKinds, movies.DefaultFor, ["WEBDL-1080p"], false, null, null, null, movies.Version));
                Assert.AreEqual(HttpStatusCode.OK, narrowed.StatusCode, await narrowed.Content.ReadAsStringAsync());
                await CreateWantedMovieAsync(host);
                await RunAsync<SearchDueWantedV1>(host);
                Assert.AreEqual(1, usenet.Grabbed.Count);

                var completed = Path.Combine(downloads.Path, "movies", Feature);
                Directory.CreateDirectory(completed);
                File.WriteAllBytes(Path.Combine(completed, "Example.Movie.2020.720p.WEB-DL.H264-GRP.mkv"), new byte[4096]);
                usenet.Queue = FakeUsenet.EmptyQueue;
                usenet.History = """{"history":{"slots":[{"nzo_id":"SABnzbd_nzo_1","name":"Example","status":"Completed","storage":"/downloads/movies/FEATURE"}]}}""".Replace("FEATURE", Feature, StringComparison.Ordinal);
                await RunAsync<MonitorDownloadsV1>(host);

                if (redownload)
                {
                    Assert.AreEqual(((short)4, "import_quality_not_allowed"), ((short)(await host.ScalarAsync("SELECT \"OperationStatusTypeId\" FROM \"Operations\" WHERE \"OperationTypeId\" = 2"))!,
                        (string)(await host.ScalarAsync("SELECT \"ErrorKey\" FROM \"Operations\" WHERE \"OperationTypeId\" = 2"))!));
                    Assert.AreEqual((short)3, await host.ScalarAsync("SELECT \"AcquisitionReleaseStatusTypeId\" FROM \"AcquisitionReleases\""), "The release is not taken again.");
                    Assert.AreEqual(true, await host.ScalarAsync("SELECT \"NextSearchAt\" IS NOT NULL AND \"NextSearchAt\" <= now() FROM \"WantedItems\" WHERE \"Id\" = 600"));
                }
                else
                {
                    Assert.AreEqual((short)2, await host.ScalarAsync("SELECT \"OperationStatusTypeId\" FROM \"Operations\" WHERE \"OperationTypeId\" = 2"));
                    Assert.AreEqual("import_quality_not_allowed", await host.ScalarAsync("SELECT \"AttentionKey\" FROM \"Operations\" WHERE \"OperationTypeId\" = 2"));
                }

                Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"StoredFiles\" WHERE \"MediaAssetId\" IS NOT NULL"));
            }
        }

        // A finished download of another film is excluded and the target is searched again at once.
        [TestMethod]
        public async Task CompletedSabImport_AnotherFilm_IsExcludedAndSearchedAgainAtOnce()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet);
            await CreateWantedMovieAsync(host);
            await RunAsync<SearchDueWantedV1>(host);
            Assert.AreEqual(1, usenet.Grabbed.Count);

            var completed = Path.Combine(downloads.Path, "movies", Feature);
            Directory.CreateDirectory(completed);
            var other = Path.Combine(completed, "Another.Film.2020.1080p.WEB-DL.H264-GRP.mkv");
            File.WriteAllBytes(other, new byte[4096]);
            usenet.Queue = FakeUsenet.EmptyQueue;
            usenet.History = """{"history":{"slots":[{"nzo_id":"SABnzbd_nzo_1","name":"Example","status":"Completed","storage":"/downloads/movies/FEATURE"}]}}""".Replace("FEATURE", Feature, StringComparison.Ordinal);
            await RunAsync<MonitorDownloadsV1>(host);

            Assert.AreEqual((short)4, await host.ScalarAsync("SELECT \"OperationStatusTypeId\" FROM \"Operations\" WHERE \"OperationTypeId\" = 2"));
            Assert.AreEqual("import_wrong_title", await host.ScalarAsync("SELECT \"ErrorKey\" FROM \"Operations\" WHERE \"OperationTypeId\" = 2"));
            Assert.AreEqual(((short)3, "import_wrong_title"), ((short)(await host.ScalarAsync("SELECT \"AcquisitionReleaseStatusTypeId\" FROM \"AcquisitionReleases\""))!, (string)(await host.ScalarAsync("SELECT \"ReasonKey\" FROM \"AcquisitionReleases\""))!));
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"NextSearchAt\" IS NOT NULL AND \"NextSearchAt\" <= now() FROM \"WantedItems\" WHERE \"Id\" = 600"));
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"StoredFiles\" WHERE \"MediaAssetId\" IS NOT NULL"));
            Assert.IsTrue(File.Exists(other), "A download of no use stays for the client to remove.");

            // The search that follows finds the same release again and does not take it: an import that threw a release out blocks it like a failed download.
            await RunAsync<SearchDueWantedV1>(host);
            Assert.AreEqual(1, usenet.Grabbed.Count(url => url.EndsWith("/feature", StringComparison.Ordinal)), "A release the import threw out is not grabbed again; the next best one is.");
            Assert.AreEqual(2, usenet.Grabbed.Count);
        }

        // A release of the search across the indexers downloads without a work (Prowlarr's download): it is never imported and waits in the queue for a person.
        [TestMethod]
        public async Task DownloadWithoutWork_DownloadsLikeAnyOther_AndWaitsNotImported()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet, razor: true);
            usenet.Results = """
                <rss><channel><item><title>Some.Concert.2020.1080p.BluRay.x264-GRP</title><guid>loose</guid><enclosure url="https://indexer.example.test/getnzb/loose" length="4096" /></item></channel></rss>
                """;
            using var searched = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/indexer-search", new IndexerSearchDataV1("Some Concert"));
            var release = (await searched.Content.ReadFromJsonAsync<IndexerSearchResultV1>())!.Releases.Single();
            using (var sent = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/indexer-search/releases/" + release.ReleaseId + "/download"))
            {
                Assert.AreEqual(HttpStatusCode.OK, sent.StatusCode, await sent.Content.ReadAsStringAsync());
            }

            // SABnzbd has it; its release names no wanted item, and the same release can be sent again.
            Assert.AreEqual("https://indexer.example.test/getnzb/loose", usenet.Grabbed.Single());
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"WantedItemId\" IS NULL FROM \"AcquisitionReleases\""));
            using (var queue = await host.SendAsync(HttpMethod.Get, "/Admin/Queue"))
            {
                var html = await queue.Content.ReadAsStringAsync();
                Assert.AreEqual(HttpStatusCode.OK, queue.StatusCode, html);
                StringAssert.Contains(html, "Some.Concert.2020.1080p.BluRay.x264-GRP");
            }

            // Finished, it is not imported: it waits with its folder, and nothing reaches the library.
            var completed = Path.Combine(downloads.Path, "movies", "Some.Concert");
            Directory.CreateDirectory(completed);
            File.WriteAllBytes(Path.Combine(completed, "concert.mkv"), new byte[4096]);
            usenet.Queue = FakeUsenet.EmptyQueue;
            usenet.History = """{"history":{"slots":[{"nzo_id":"SABnzbd_nzo_1","name":"Some.Concert","status":"Completed","storage":"/downloads/movies/Some.Concert"}]}}""";
            await RunAsync<MonitorDownloadsV1>(host);
            Assert.AreEqual(((short)2, "download_not_imported"), ((short)(await host.ScalarAsync("SELECT \"OperationStatusTypeId\" FROM \"Operations\" WHERE \"OperationTypeId\" = 2"))!,
                (string)(await host.ScalarAsync("SELECT \"AttentionKey\" FROM \"Operations\" WHERE \"OperationTypeId\" = 2"))!));
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"StoredFiles\" WHERE \"MediaAssetId\" IS NOT NULL"));
            Assert.IsTrue(File.Exists(Path.Combine(completed, "concert.mkv")));
            foreach (var page in new[] { "/Admin/Queue", "/Admin/Queue/History", "/Admin/Dashboard", "/Admin/Downloads" })
            {
                using var shown = await host.SendAsync(HttpMethod.Get, page);
                var html = await shown.Content.ReadAsStringAsync();
                Assert.AreEqual(HttpStatusCode.OK, shown.StatusCode, page + ": " + html);
            }

            using var live = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/live");
            Assert.AreNotEqual(HttpStatusCode.InternalServerError, live.StatusCode, await live.Content.ReadAsStringAsync());
        }

        // The admin page "Suche": the bar answers at once, the releases follow as their own part, "Herunterladen" answers the script with JSON; without script the page searches itself.
        [TestMethod]
        public async Task SearchPage_ShowsTheBarAtOnce_LoadsTheReleases_AndDownloads()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet, razor: true);
            using var page = await host.SendAsync(HttpMethod.Get, "/Admin/Search?q=Example&type=Movie");
            var html = await page.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, page.StatusCode, html);
            StringAssert.Contains(html, "data-search-results=\"/Admin/Search?handler=Results&amp;q=Example&amp;type=Movie\"");
            Assert.AreEqual(0, usenet.IndexerHosts.Count, "The page itself asks no indexer.");
            // Sprache/Qualität filters in the browser by the profiles' qualities and languages; its fields are kept out of the search form.
            StringAssert.Contains(html, "data-filter-resolution=\"1080\"");
            StringAssert.Contains(html, "data-filter-profile=\"\"");
            StringAssert.Contains(html, "data-qualities=\"");

            using var part = await host.SendAsync(HttpMethod.Get, "/Admin/Search?handler=Results&q=Example&type=Movie");
            var rows = await part.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, part.StatusCode, rows);
            StringAssert.Contains(rows, "Example.Movie.1999.1080p.WEB-DL.H264-GRP");
            StringAssert.Contains(rows, "data-quality=\"WEBDL-1080p\"");
            Assert.IsFalse(rows.Contains(FakeUsenet.IndexerKey, StringComparison.Ordinal) || rows.Contains("getnzb", StringComparison.Ordinal), "No release link reaches the page.");
            var releaseId = System.Text.RegularExpressions.Regex.Match(rows, "data-key=\"([0-9a-f]{32})\"").Groups[1].Value;

            using var sent = await host.SendAsync(HttpMethod.Post, "/Admin/Search?handler=Download", new Dictionary<string, string>
                { ["__RequestVerificationToken"] = LibraryTests.Token(html), ["releaseId"] = releaseId }, accept: "application/json");
            var answer = await sent.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, sent.StatusCode, answer);
            StringAssert.Contains(answer, "\"ok\":true");
            Assert.AreEqual(1, usenet.Grabbed.Count);

            using var inline = await host.SendAsync(HttpMethod.Get, "/Admin/Search?q=Example&type=Movie&inline=true");
            StringAssert.Contains(await inline.Content.ReadAsStringAsync(), "Example.Movie.1999.1080p.WEB-DL.H264-GRP");
        }

        // Holen + importieren: the release is recognised as the wanted film its name fits and grabbed for it, so it downloads and is imported like any grab; a name no title fits is left to a person.
        [TestMethod]
        public async Task SearchGrab_RecognisesTheWantedTitle_AndGrabsForIt()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet);
            var wantedId = await CreateWantedMovieAsync(host);
            using var searched = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/indexer-search", new IndexerSearchDataV1("Example"));
            var releases = (await searched.Content.ReadFromJsonAsync<IndexerSearchResultV1>())!.Releases;
            var feature = releases.Single(release => release.Title == Feature);
            var other = releases.Single(release => release.Title == "Other.Movie.2020.1080p.WEB-DL.H264-GRP");

            using var recognised = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/indexer-search/releases/" + feature.ReleaseId + "/work");
            var work = (await recognised.Content.ReadFromJsonAsync<IndexerReleaseWorkV1>())!;
            Assert.AreEqual(wantedId, work.WantedItemId, await recognised.Content.ReadAsStringAsync());
            using var unknown = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/indexer-search/releases/" + other.ReleaseId + "/work");
            var none = (await unknown.Content.ReadFromJsonAsync<IndexerReleaseWorkV1>())!;
            Assert.AreEqual((null, "work_unknown"), (none.WantedItemId, none.ProblemKey));

            using (var grabbed = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/indexer-search/releases/" + feature.ReleaseId + "/grab", new GrabIndexerReleaseDataV1(wantedId)))
            {
                Assert.AreEqual(HttpStatusCode.OK, grabbed.StatusCode, await grabbed.Content.ReadAsStringAsync());
            }

            Assert.AreEqual(1, usenet.Grabbed.Count);
            Assert.AreEqual(wantedId, await host.ScalarAsync("SELECT \"WantedItemId\" FROM \"AcquisitionReleases\""));

            // A second grab while the film downloads is refused, as on the wanted page.
            using var again = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/indexer-search/releases/" + feature.ReleaseId + "/grab", new GrabIndexerReleaseDataV1(wantedId));
            Assert.AreEqual(HttpStatusCode.BadRequest, again.StatusCode);
        }

        // A doubt waits for a person with what the files say and is not read again until the person decides.
        [TestMethod]
        public async Task CompletedSabImport_AnUnclearTitle_WaitsWithItsProposalAndIsNotReadAgain()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet);
            await CreateWantedMovieAsync(host);
            await RunAsync<SearchDueWantedV1>(host);

            var completed = Path.Combine(downloads.Path, "movies", Feature);
            Directory.CreateDirectory(completed);
            File.WriteAllBytes(Path.Combine(completed, "Example.Movie.2005.1080p.WEB-DL.H264-GRP.mkv"), new byte[4096]);
            usenet.Queue = FakeUsenet.EmptyQueue;
            usenet.History = """{"history":{"slots":[{"nzo_id":"SABnzbd_nzo_1","name":"Example","status":"Completed","storage":"/downloads/movies/FEATURE"}]}}""".Replace("FEATURE", Feature, StringComparison.Ordinal);
            await RunAsync<MonitorDownloadsV1>(host);

            Assert.AreEqual((short)2, await host.ScalarAsync("SELECT \"OperationStatusTypeId\" FROM \"Operations\" WHERE \"OperationTypeId\" = 2"));
            Assert.AreEqual("import_ambiguous_title", await host.ScalarAsync("SELECT \"AttentionKey\" FROM \"Operations\" WHERE \"OperationTypeId\" = 2"));
            StringAssert.Contains((string)(await host.ScalarAsync("SELECT \"AttentionProposal\"::text FROM \"Operations\" WHERE \"OperationTypeId\" = 2"))!, "Example.Movie.2005.1080p.WEB-DL.H264-GRP.mkv");
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"StoredFiles\" WHERE \"MediaAssetId\" IS NOT NULL"));

            // Not read again: with the folder gone a download that was polled would turn into an unreachable source.
            Directory.Delete(completed, true);
            await RunAsync<MonitorDownloadsV1>(host);
            Assert.AreEqual("import_ambiguous_title", await host.ScalarAsync("SELECT \"AttentionKey\" FROM \"Operations\" WHERE \"OperationTypeId\" = 2"));
        }

        // A person imports the files of a waiting download by hand: it finishes as after an import by itself, and its job leaves the client.
        [TestMethod]
        public async Task WaitingDownload_ImportedByHand_FinishesAndLeavesTheClient()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet);
            await CreateWantedMovieAsync(host);
            await RunAsync<SearchDueWantedV1>(host);
            var completed = Path.Combine(downloads.Path, "movies", Feature);
            Directory.CreateDirectory(completed);
            File.WriteAllBytes(Path.Combine(completed, "Example.Movie.2005.1080p.WEB-DL.H264-GRP.mkv"), new byte[4096]);
            usenet.Queue = FakeUsenet.EmptyQueue;
            usenet.History = """{"history":{"slots":[{"nzo_id":"SABnzbd_nzo_1","name":"Example","status":"Completed","storage":"/downloads/movies/FEATURE"}]}}""".Replace("FEATURE", Feature, StringComparison.Ordinal);
            await RunAsync<MonitorDownloadsV1>(host);
            var operationId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"Operations\" WHERE \"OperationTypeId\" = 2"))!;

            // The queue offers it; the files are read from where the download kept them.
            using var queue = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/activity?activityFilterTypeId=1");
            Assert.IsTrue((await queue.Content.ReadFromJsonAsync<PageResult<ActivityItemV1>>())!.Items.Single().CanImportManually);
            using var read = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/activity/" + operationId + "/manual-import/files");
            Assert.AreEqual(HttpStatusCode.OK, read.StatusCode, await read.Content.ReadAsStringAsync());
            var download = (await read.Content.ReadFromJsonAsync<ManualImportDownloadV1>())!;
            var file = download.Files.Single();
            Assert.AreEqual("Example.Movie.2005.1080p.WEB-DL.H264-GRP.mkv", file.Path);
            StringAssert.EndsWith(download.Folder!, "movies/" + Feature, "The download's own folder is the import's.");
            Assert.AreEqual((download.WantedItemId, "Example Movie (2020)"), (file.WantedItemId!.Value, file.WorkTitle));

            using var imported = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/activity/" + operationId + "/manual-import",
                new RunManualImportDownloadDataV1(new BaseDataList<ManualImportChoiceV1>([new ManualImportChoiceV1(file.Path, true, null, null)])));
            Assert.AreEqual(HttpStatusCode.OK, imported.StatusCode, await imported.Content.ReadAsStringAsync());
            Assert.AreEqual((short)3, await host.ScalarAsync("SELECT \"OperationStatusTypeId\" FROM \"Operations\" WHERE \"Id\" = " + operationId));
            Assert.AreEqual(DBNull.Value, await host.ScalarAsync("SELECT \"AttentionKey\" FROM \"Operations\" WHERE \"Id\" = " + operationId));
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"MediaAssets\""));
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"ActivityEvents\" WHERE \"ActivityEventTypeId\" = 7"));
            // The file keeps the name of the release the download was grabbed for, not the name of the file inside it, and the release counts as imported.
            Assert.AreEqual(await host.ScalarAsync("SELECT \"Title\" FROM \"AcquisitionReleases\""), await host.ScalarAsync("SELECT \"ReleaseName\" FROM \"StoredFiles\" WHERE \"MediaAssetId\" IS NOT NULL"));
            Assert.AreEqual((short)2, await host.ScalarAsync("SELECT \"AcquisitionReleaseStatusTypeId\" FROM \"AcquisitionReleases\""));
            // A terminal import schedules durable cleanup for the next monitoring cycle.
            await RunAsync<MonitorDownloadsV1>(host);
            CollectionAssert.AreEqual(new[] { "history:delete:SABnzbd_nzo_1:0" }, usenet.Commands);
            Assert.IsFalse(Directory.Exists(completed), "The verified imported source must be removed before client history cleanup.");

            // Once finished it is no longer in the queue to be imported again.
            using var again = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/activity/" + operationId + "/manual-import/files");
            Assert.AreEqual(HttpStatusCode.NotFound, again.StatusCode);
        }

        // A download that waits for a person, its folder holding the given files; the first of them is the largest and names another year.
        private static async Task<long> WaitingDownloadAsync(Host host, string downloads, FakeUsenet usenet, params (string Name, int Size)[] files)
        {
            await CreateWantedMovieAsync(host);
            await RunAsync<SearchDueWantedV1>(host);
            var completed = Path.Combine(downloads, "movies", Feature);
            Directory.CreateDirectory(completed);
            foreach (var (name, size) in files)
            {
                File.WriteAllBytes(Path.Combine(completed, name), new byte[size]);
            }

            usenet.Queue = FakeUsenet.EmptyQueue;
            usenet.History = """{"history":{"slots":[{"nzo_id":"SABnzbd_nzo_1","name":"Example","status":"Completed","storage":"/downloads/movies/FEATURE"}]}}""".Replace("FEATURE", Feature, StringComparison.Ordinal);
            await RunAsync<MonitorDownloadsV1>(host);
            var operationId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"Operations\" WHERE \"OperationTypeId\" = 2"))!;
            Assert.AreEqual("import_ambiguous_title", await host.ScalarAsync("SELECT \"AttentionKey\" FROM \"Operations\" WHERE \"Id\" = " + operationId));
            return operationId;
        }

        private static async Task<ManualImportResultV1> RunDownloadAsync(Host host, long operationId, bool finishes, params ManualImportChoiceV1[] choices)
        {
            using var response = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/activity/" + operationId + "/manual-import",
                new RunManualImportDownloadDataV1(new BaseDataList<ManualImportChoiceV1>(choices), finishes));
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<ManualImportResultV1>())!;
        }

        // The files of one waiting download go to two titles, each with the languages a person chose: the download finishes once, its job leaves the client once, and the history assigns each file by hand.
        [TestMethod]
        public async Task WaitingDownload_ImportedByHandToSeveralTitles_FinishesOnceWhenEveryVideoIsHandled()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet);
            const string first = "Example.Movie.2005.1080p.WEB-DL.H264-GRP.mkv";
            var operationId = await WaitingDownloadAsync(host, downloads.Path, usenet, (first, 4096), ("unknown-rip.mkv", 2048));
            var otherId = await CreateWantedMovieAsync(host, "Other Movie", 2019, 501, 601);

            using var read = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/activity/" + operationId + "/manual-import/files");
            var files = (await read.Content.ReadFromJsonAsync<ManualImportDownloadV1>())!.Files;
            Assert.AreEqual(2, files.Count);
            Assert.IsTrue(files.All(file => !file.IsHandled));

            // The second file is another title, as a 720p Bluray with its own audio and subtitle language; an unknown language is refused before anything is placed.
            using var refused = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/activity/" + operationId + "/manual-import", new RunManualImportDownloadDataV1(
                new BaseDataList<ManualImportChoiceV1>([new ManualImportChoiceV1(first, true, null, null, null, null, ["xxx"])])));
            Assert.AreEqual(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"StoredFiles\" WHERE \"MediaAssetId\" IS NOT NULL"));

            var result = await RunDownloadAsync(host, operationId, false, new ManualImportChoiceV1(first, true, null, null, null, null, ["ger", "eng"]),
                new ManualImportChoiceV1("unknown-rip.mkv", true, null, null, otherId, "Bluray-720p", ["fre"], ["ger"]));
            Assert.AreEqual(2, result.Imported);
            Assert.IsTrue(result.FinishedDownload);
            CollectionAssert.AreEquivalent(new[] { "Example Movie", "Other Movie" }, result.Files.Select(file => file.WorkTitle).ToArray());
            CollectionAssert.AreEqual(new[] { "fre" }, result.Files.Single(file => file.Path == "unknown-rip.mkv").AudioLanguages);
            CollectionAssert.AreEqual(new[] { "ger" }, result.Files.Single(file => file.Path == "unknown-rip.mkv").SubtitleLanguages);
            Assert.AreEqual((short)3, await host.ScalarAsync("SELECT \"OperationStatusTypeId\" FROM \"Operations\" WHERE \"Id\" = " + operationId));
            Assert.AreEqual(2L, await host.ScalarAsync("SELECT count(DISTINCT \"WorkId\") FROM \"MediaAssets\""));
            Assert.AreEqual(2L, await host.ScalarAsync("SELECT count(*) FROM \"ActivityEvents\" WHERE \"ActivityEventTypeId\" = 7 AND \"ReleaseTitle\" IS NOT NULL"));
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"ActivityEvents\" WHERE \"ActivityEventTypeId\" = 3"));
            Assert.AreEqual("eng,ger", await host.ScalarAsync("SELECT array_to_string(\"ChosenAudioLanguages\", ',') FROM \"StoredFiles\" WHERE \"RelativePath\" LIKE 'Example Movie%'"));
            Assert.AreEqual("fre", await host.ScalarAsync("SELECT array_to_string(\"ChosenAudioLanguages\", ',') FROM \"StoredFiles\" WHERE \"RelativePath\" LIKE 'Other Movie%'"));
            Assert.AreEqual("ger", await host.ScalarAsync("SELECT array_to_string(\"ChosenSubtitleLanguages\", ',') FROM \"StoredFiles\" WHERE \"RelativePath\" LIKE 'Other Movie%'"));
            Assert.AreEqual(DBNull.Value, await host.ScalarAsync("SELECT \"ChosenSubtitleLanguages\" FROM \"StoredFiles\" WHERE \"RelativePath\" LIKE 'Example Movie%'"));
            // A terminal import schedules durable cleanup for the next monitoring cycle.
            await RunAsync<MonitorDownloadsV1>(host);
            CollectionAssert.AreEqual(new[] { "history:delete:SABnzbd_nzo_1:0" }, usenet.Commands);
            Assert.IsFalse(Directory.Exists(Path.Combine(downloads.Path, "movies", Feature)));
        }

        // A download imported in parts keeps waiting with what was imported; it finishes when the person says so, and not before there is something imported.
        [TestMethod]
        public async Task WaitingDownload_ImportedInParts_WaitsUntilThePersonFinishesIt()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet);
            const string first = "Example.Movie.2005.1080p.WEB-DL.H264-GRP.mkv";
            var operationId = await WaitingDownloadAsync(host, downloads.Path, usenet, (first, 4096), ("second.mkv", 2048), ("third.mkv", 1024));
            var otherId = await CreateWantedMovieAsync(host, "Other Movie", 2019, 501, 601);

            // Nothing imported yet: finishing would end a download that gave the library nothing.
            using var empty = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/activity/" + operationId + "/manual-import",
                new RunManualImportDownloadDataV1(new BaseDataList<ManualImportChoiceV1>([new ManualImportChoiceV1(first, false, null, null)]), true));
            Assert.AreEqual(HttpStatusCode.BadRequest, empty.StatusCode);
            Assert.AreEqual((short)2, await host.ScalarAsync("SELECT \"OperationStatusTypeId\" FROM \"Operations\" WHERE \"Id\" = " + operationId));

            // One file imported: the download waits, remembers it and stays with its client.
            var one = await RunDownloadAsync(host, operationId, false, new ManualImportChoiceV1(first, true, null, null));
            Assert.AreEqual(1, one.Imported);
            Assert.IsFalse(one.FinishedDownload);
            Assert.AreEqual((short)2, await host.ScalarAsync("SELECT \"OperationStatusTypeId\" FROM \"Operations\" WHERE \"Id\" = " + operationId));
            Assert.AreEqual(0, usenet.Commands.Count);
            // A file of the release is in the library, so the release is imported although its download still waits.
            Assert.AreEqual((short)2, await host.ScalarAsync("SELECT \"AcquisitionReleaseStatusTypeId\" FROM \"AcquisitionReleases\""));
            // The import moved it: the download's folder lists only the files still to decide.
            using var read = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/activity/" + operationId + "/manual-import/files");
            var files = (await read.Content.ReadFromJsonAsync<ManualImportDownloadV1>())!.Files;
            CollectionAssert.AreEquivalent(new[] { "second.mkv", "third.mkv" }, files.Select(file => file.Path).ToArray());
            Assert.IsFalse(File.Exists(Path.Combine(downloads.Path, "movies", Feature, first)));

            // A second part, to another title; the third file is left out, and the person finishes the download without importing it.
            var two = await RunDownloadAsync(host, operationId, false, new ManualImportChoiceV1("second.mkv", true, null, null, otherId));
            Assert.IsFalse(two.FinishedDownload);
            var finished = await RunDownloadAsync(host, operationId, true);
            Assert.IsTrue(finished.FinishedDownload);
            Assert.AreEqual(0, finished.Imported);
            Assert.AreEqual((short)3, await host.ScalarAsync("SELECT \"OperationStatusTypeId\" FROM \"Operations\" WHERE \"Id\" = " + operationId));
            Assert.AreEqual(2L, await host.ScalarAsync("SELECT count(*) FROM \"MediaAssets\""));
            // Explicitly finishing a partial import must not silently delete unselected payloads.
            await RunAsync<MonitorDownloadsV1>(host);
            Assert.AreEqual(0, usenet.Commands.Count);
            Assert.IsTrue(File.Exists(Path.Combine(downloads.Path, "movies", Feature, "third.mkv")),
                "The unselected third video stays available for a later manual decision.");
        }

        // A language a person chose stays through the scan that analyses the file; the streams only decide for files nobody chose for.
        [TestMethod]
        public async Task ManualImport_LanguagesAPersonChose_SurviveTheScanOfTheStreams()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, new FakeUsenet());
            var wantedId = await CreateWantedMovieAsync(host);
            var otherId = await CreateWantedMovieAsync(host, "Other Movie", 2019, 501, 601);
            var folder = Path.Combine(storage.Path, "1", "Incoming");
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, Feature + ".mkv"), new byte[4096]);
            File.WriteAllBytes(Path.Combine(folder, "unknown-rip.mkv"), new byte[2048]);
            using var imported = await host.SendAsync(HttpMethod.Post, ManualImport + "/import", new RunManualImportDataV1(1, "Incoming",
                new BaseDataList<ManualImportChoiceV1>([new ManualImportChoiceV1(Feature + ".mkv", true, null, null, wantedId, null, ["ger"], ["fre"]), new ManualImportChoiceV1("unknown-rip.mkv", true, null, null, otherId)])));
            Assert.AreEqual(HttpStatusCode.OK, imported.StatusCode, await imported.Content.ReadAsStringAsync());

            // The scan reads English audio and subtitles in both files.
            const string tracks = """
                [{"StreamIndex":0,"MediaTrackTypeId":1,"Codec":"h264","IsDefault":true,"IsForced":false},
                 {"StreamIndex":1,"MediaTrackTypeId":2,"Codec":"aac","Language":"eng","IsDefault":true,"IsForced":false},
                 {"StreamIndex":2,"MediaTrackTypeId":2,"Codec":"aac","Language":"eng","IsDefault":false,"IsForced":false},
                 {"StreamIndex":3,"MediaTrackTypeId":3,"Codec":"subrip","Language":"eng","IsDefault":false,"IsForced":false}]
                """;
            foreach (var like in new[] { "Example Movie%", "Other Movie%" })
            {
                var id = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"StoredFiles\" WHERE \"RelativePath\" LIKE '" + like + "'"))!;
                var size = (long)(await host.ScalarAsync("SELECT \"SizeBytes\" FROM \"StoredFiles\" WHERE \"Id\" = " + id))!;
                var modified = (DateTime)(await host.ScalarAsync("SELECT \"ModifiedAt\" FROM \"StoredFiles\" WHERE \"Id\" = " + id))!;
                await using var sql = new SqlContext(host.Fixture.Database);
                await sql.BeginAsync(SqlAccessMode.ReadWrite);
                await new LogicContext(sql).SaveStoredFileProbeAsync(new StoredFileProbeData(id, size, modified, DateTime.UtcNow, "matroska", 1000, null, tracks, "[]", "[]"), default);
                await sql.CommitAsync();
            }

            async Task<object?> LanguagesAsync(string like, int type) => await host.ScalarAsync("SELECT string_agg(track.\"Language\", ',' ORDER BY track.\"StreamIndex\") FROM \"MediaTracks\" AS track "
                + "JOIN \"StoredFiles\" AS file ON file.\"Id\" = track.\"StoredFileId\" WHERE file.\"RelativePath\" LIKE '" + like + "' AND track.\"MediaTrackTypeId\" = " + type);
            Assert.AreEqual("ger,ger", await LanguagesAsync("Example Movie%", 2));
            Assert.AreEqual("fre", await LanguagesAsync("Example Movie%", 3));
            Assert.AreEqual("eng,eng", await LanguagesAsync("Other Movie%", 2));
            Assert.AreEqual("eng", await LanguagesAsync("Other Movie%", 3));
        }

        // The same bytes for the same film or episode are never stored twice: the import ends successfully with the file the library has.
        [TestMethod]
        public async Task Import_OfAFilmTheLibraryHoldsByteForByte_StoresNoSecondFile()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet);
            var wantedId = await CreateWantedMovieAsync(host);
            await RunAsync<SearchDueWantedV1>(host);
            var content = new byte[3 * 1024 * 1024];
            content[^1] = 1;
            async Task ImportByHandAsync(byte[] bytes, bool subtitle = false)
            {
                var folder = Path.Combine(storage.Path, "1", "Incoming");
                Directory.CreateDirectory(folder);
                File.WriteAllBytes(Path.Combine(folder, Feature + ".mkv"), bytes);
                if (subtitle) File.WriteAllBytes(Path.Combine(folder, Feature + ".en.srt"), new byte[10]);
                using var imported = await host.SendAsync(HttpMethod.Post, ManualImport + "/import",
                    new RunManualImportDataV1(1, "Incoming", new BaseDataList<ManualImportChoiceV1>([new ManualImportChoiceV1(Feature + ".mkv", true, null, null, wantedId)])));
                Assert.AreEqual(HttpStatusCode.OK, imported.StatusCode, await imported.Content.ReadAsStringAsync());
                var result = (await imported.Content.ReadFromJsonAsync<ManualImportResultV1>())!;
                Assert.AreEqual((1, (string?)null), (result.Imported, result.Files.Single().FailureKey));
                Assert.IsFalse(File.Exists(Path.Combine(folder, Feature + ".mkv")), "The source is taken as after any import.");
            }

            string[] Videos() => Directory.GetFiles(Path.Combine(storage.Path, "1", "Movies"), "*.mkv", SearchOption.AllDirectories);

            await ImportByHandAsync(content);

            // The finished download brings the very file the library now holds.
            var completed = Path.Combine(downloads.Path, "movies", Feature);
            Directory.CreateDirectory(completed);
            File.WriteAllBytes(Path.Combine(completed, Feature + ".mkv"), content);
            usenet.Queue = FakeUsenet.EmptyQueue;
            usenet.History = """{"history":{"slots":[{"nzo_id":"SABnzbd_nzo_1","name":"Example","status":"Completed","storage":"/downloads/movies/FEATURE"}]}}""".Replace("FEATURE", Feature, StringComparison.Ordinal);
            await RunAsync<MonitorDownloadsV1>(host);
            Assert.AreEqual((short)3, await host.ScalarAsync("SELECT \"OperationStatusTypeId\" FROM \"Operations\" WHERE \"OperationTypeId\" = 2"));
            Assert.AreEqual((short)2, await host.ScalarAsync("SELECT \"AcquisitionReleaseStatusTypeId\" FROM \"AcquisitionReleases\""));
            Assert.IsFalse(File.Exists(Path.Combine(completed, Feature + ".mkv")));

            // And again by hand, with a subtitle the library lacks.
            await ImportByHandAsync(content, subtitle: true);
            var file = Videos().Single();
            Assert.IsTrue(File.Exists(file[..^".mkv".Length] + ".en.srt"));
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"MediaAssets\""));
            Assert.AreEqual(2L, await host.ScalarAsync("SELECT count(*) FROM \"StoredFiles\" WHERE \"MediaAssetId\" IS NOT NULL"));

            // The same size with other bytes is another file.
            content[0] = 1;
            await ImportByHandAsync(content);
            Assert.AreEqual(2, Videos().Length);
        }

        [TestMethod]
        public async Task Import_OfTheSameBytesForAnotherEpisode_StoresThem()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, new FakeUsenet());
            await host.Fixture.RunSqlAsync("UPDATE \"LibraryRoots\" SET \"MediaTypeId\" = 2");
            using var created = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works", new CreateWorkDataV1(MediaType.Series, "Example Show", 2019));
            var showId = (await created.Content.ReadFromJsonAsync<WorkDetailsV1>())!.Id;
            await host.Fixture.RunSqlAsync($"INSERT INTO \"WantedItems\" (\"Id\", \"WorkId\") VALUES (700, {showId});");
            var folder = Path.Combine(storage.Path, "1", "Incoming");
            async Task ImportAsync(int episode)
            {
                Directory.CreateDirectory(folder);
                var name = $"Example.Show.S01E0{episode}.1080p.WEB-DL.H264-GRP.mkv";
                File.WriteAllBytes(Path.Combine(folder, name), new byte[4096]);
                using var imported = await host.SendAsync(HttpMethod.Post, ManualImport + "/import",
                    new RunManualImportDataV1(1, "Incoming", new BaseDataList<ManualImportChoiceV1>([new ManualImportChoiceV1(name, true, 1, episode, 700)])));
                Assert.AreEqual(HttpStatusCode.OK, imported.StatusCode, await imported.Content.ReadAsStringAsync());
                Assert.AreEqual(1, (await imported.Content.ReadFromJsonAsync<ManualImportResultV1>())!.Imported);
            }

            int Videos() => Directory.GetFiles(Path.Combine(storage.Path, "1", "Movies"), "*.mkv", SearchOption.AllDirectories).Length;

            await ImportAsync(1);
            await ImportAsync(2);
            Assert.AreEqual(2, Videos());
            await ImportAsync(1);
            await ImportAsync(2);
            Assert.AreEqual(2, Videos());
            Assert.AreEqual(2L, await host.ScalarAsync("SELECT count(*) FROM \"MediaAssets\""));
        }

        private static async Task<long> GrabbedOperationAsync(Host host, FakeUsenet usenet)
        {
            await CreateWantedMovieAsync(host);
            await RunAsync<SearchDueWantedV1>(host);
            Assert.AreEqual(1, usenet.Grabbed.Count);
            return (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"Operations\" WHERE \"OperationTypeId\" = 2"))!;
        }

        // A download taken out of the queue goes from SABnzbd first; blocked, its release is never taken again and another is searched at once.
        [TestMethod]
        public async Task QueueAction_RemoveAndBlock_TellsSabnzbdFirstExcludesTheReleaseAndSearchesAtOnce()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet);
            var operation = await GrabbedOperationAsync(host, usenet);

            // SABnzbd that cannot be reached keeps the download in the queue.
            usenet.FailCommands = true;
            using var down = await host.SendAsync(HttpMethod.Post, $"/api/v1/admin/activity/{operation}/remove", new RemoveActivityDownloadDataV1(true));
            Assert.AreEqual(HttpStatusCode.ServiceUnavailable, down.StatusCode, await down.Content.ReadAsStringAsync());
            Assert.AreEqual((short)2, await host.ScalarAsync($"SELECT \"OperationStatusTypeId\" FROM \"Operations\" WHERE \"Id\" = {operation}"));

            usenet.FailCommands = false;
            using var removed = await host.SendAsync(HttpMethod.Post, $"/api/v1/admin/activity/{operation}/remove", new RemoveActivityDownloadDataV1(true));
            Assert.AreEqual(HttpStatusCode.OK, removed.StatusCode, await removed.Content.ReadAsStringAsync());
            CollectionAssert.AreEqual(new[] { "queue:delete:SABnzbd_nzo_1:1", "history:delete:SABnzbd_nzo_1:1" }, usenet.Commands);
            Assert.AreEqual(((short)4, "download_removed"), ((short)(await host.ScalarAsync($"SELECT \"OperationStatusTypeId\" FROM \"Operations\" WHERE \"Id\" = {operation}"))!,
                (string)(await host.ScalarAsync($"SELECT \"ErrorKey\" FROM \"Operations\" WHERE \"Id\" = {operation}"))!));
            Assert.AreEqual(true, await host.ScalarAsync($"SELECT \"DismissedAt\" IS NOT NULL FROM \"Operations\" WHERE \"Id\" = {operation}"));
            Assert.AreEqual((short)4, await host.ScalarAsync("SELECT \"AcquisitionReleaseStatusTypeId\" FROM \"AcquisitionReleases\""));
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"NextSearchAt\" <= now() FROM \"WantedItems\" WHERE \"Id\" = 600"));
            // The history names the removal.
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"ActivityEvents\" WHERE \"ActivityEventTypeId\" = 8 AND \"ReasonKey\" = 'download_removed' AND \"ReleaseTitle\" IS NOT NULL"));

            // Nothing is left to remove twice.
            using var again = await host.SendAsync(HttpMethod.Post, $"/api/v1/admin/activity/{operation}/remove", new RemoveActivityDownloadDataV1(false));
            Assert.AreEqual(HttpStatusCode.NotFound, again.StatusCode);
        }

        [TestMethod]
        public async Task QueueAction_RemoveWithoutBlocking_LeavesTheReleaseAllowedAndSearchesLater()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet);
            var operation = await GrabbedOperationAsync(host, usenet);

            using var removed = await host.SendAsync(HttpMethod.Post, $"/api/v1/admin/activity/{operation}/remove", new RemoveActivityDownloadDataV1(false));
            Assert.AreEqual(HttpStatusCode.OK, removed.StatusCode, await removed.Content.ReadAsStringAsync());
            Assert.AreEqual((short)5, await host.ScalarAsync("SELECT \"AcquisitionReleaseStatusTypeId\" FROM \"AcquisitionReleases\""));
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"NextSearchAt\" > now() + interval '20 minutes' FROM \"WantedItems\" WHERE \"Id\" = 600"));
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"ActivityEvents\" WHERE \"ActivityEventTypeId\" = 2 AND \"ReasonKey\" = 'download_removed' AND \"ReleaseTitle\" IS NOT NULL"));
        }

        // A download sent without a work (Prowlarr's download) is taken out like any other, and its failure is told like any other.
        [TestMethod]
        public async Task QueueAction_ADownloadWithoutAWork_CanBeRemoved_AndItsFailureIsTold()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet);
            var operation = await GrabbedOperationAsync(host, usenet);
            await host.Fixture.RunSqlAsync("UPDATE \"AcquisitionReleases\" SET \"WantedItemId\" = NULL");

            using var removed = await host.SendAsync(HttpMethod.Post, $"/api/v1/admin/activity/{operation}/remove", new RemoveActivityDownloadDataV1(false));
            Assert.AreEqual(HttpStatusCode.OK, removed.StatusCode, await removed.Content.ReadAsStringAsync());
            Assert.AreEqual((short)4, await host.ScalarAsync($"SELECT \"OperationStatusTypeId\" FROM \"Operations\" WHERE \"Id\" = {operation}"));
            Assert.AreEqual((short)5, await host.ScalarAsync("SELECT \"AcquisitionReleaseStatusTypeId\" FROM \"AcquisitionReleases\""));
            using var again = await host.SendAsync(HttpMethod.Post, $"/api/v1/admin/activity/{operation}/remove", new RemoveActivityDownloadDataV1(false));
            Assert.AreEqual(HttpStatusCode.NotFound, again.StatusCode);

            await host.Fixture.RunSqlAsync($"UPDATE \"Operations\" SET \"OperationStatusTypeId\" = 2, \"ErrorKey\" = NULL, \"DismissedAt\" = NULL, \"FinishedAt\" = NULL WHERE \"Id\" = {operation}; DELETE FROM \"ActivityEvents\"");
            var import = host.Services.GetRequiredService<Service.System.Acquisition.V1.DownloadImport>();
            await using var sql = new Jularr.Backend.Infrastructure.Sql.SqlContext(host.Fixture.Database);
            var context = new Jularr.Backend.Infrastructure.Sql.LogicContext(sql);
            context.SetTransactionalAccessCheck((_, _, _) => Task.CompletedTask);
            await import.FailAsync(context, operation, "download_failed", DateTime.UtcNow, CancellationToken.None);
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"ActivityEvents\" WHERE \"ActivityEventTypeId\" = 2 AND \"ReasonKey\" = 'download_failed'"));
        }

        [TestMethod]
        public async Task QueueAction_PauseAndResume_AreForSabnzbdAndShowAtOnce()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet);
            var operation = await GrabbedOperationAsync(host, usenet);

            using var paused = await host.SendAsync(HttpMethod.Post, $"/api/v1/admin/activity/{operation}/pause", new PauseActivityDownloadDataV1(true));
            Assert.AreEqual(HttpStatusCode.OK, paused.StatusCode, await paused.Content.ReadAsStringAsync());
            Assert.AreEqual((short)3, await host.ScalarAsync($"SELECT \"DownloadStateTypeId\" FROM \"Operations\" WHERE \"Id\" = {operation}"));
            using var resumed = await host.SendAsync(HttpMethod.Post, $"/api/v1/admin/activity/{operation}/pause", new PauseActivityDownloadDataV1(false));
            Assert.AreEqual(HttpStatusCode.OK, resumed.StatusCode, await resumed.Content.ReadAsStringAsync());
            Assert.AreEqual((short)2, await host.ScalarAsync($"SELECT \"DownloadStateTypeId\" FROM \"Operations\" WHERE \"Id\" = {operation}"));
            CollectionAssert.AreEqual(new[] { "queue:pause:SABnzbd_nzo_1:", "queue:resume:SABnzbd_nzo_1:" }, usenet.Commands);

            // A download that waits for a person has nothing to pause.
            await host.Fixture.RunSqlAsync($"UPDATE \"Operations\" SET \"AttentionKey\" = 'import_storage_full' WHERE \"Id\" = {operation}");
            using var refused = await host.SendAsync(HttpMethod.Post, $"/api/v1/admin/activity/{operation}/pause", new PauseActivityDownloadDataV1(true));
            Assert.AreEqual(HttpStatusCode.BadRequest, refused.StatusCode);
        }

        // The whole queue waits and goes on together; a download that waits for a person is left alone.
        [TestMethod]
        public async Task QueueAction_PauseAndResumeTheWholeQueue_TouchesEveryRunningDownload()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet);
            var operation = await GrabbedOperationAsync(host, usenet);

            using var paused = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/activity/queue/pause", new PauseActivityDownloadDataV1(true));
            Assert.AreEqual(HttpStatusCode.OK, paused.StatusCode, await paused.Content.ReadAsStringAsync());
            Assert.AreEqual((short)3, await host.ScalarAsync($"SELECT \"DownloadStateTypeId\" FROM \"Operations\" WHERE \"Id\" = {operation}"));
            using var resumed = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/activity/queue/pause", new PauseActivityDownloadDataV1(false));
            Assert.AreEqual(HttpStatusCode.OK, resumed.StatusCode, await resumed.Content.ReadAsStringAsync());
            Assert.AreEqual((short)2, await host.ScalarAsync($"SELECT \"DownloadStateTypeId\" FROM \"Operations\" WHERE \"Id\" = {operation}"));
            CollectionAssert.AreEqual(new[] { "queue:pause:SABnzbd_nzo_1:", "queue:resume:SABnzbd_nzo_1:" }, usenet.Commands);

            await host.Fixture.RunSqlAsync($"UPDATE \"Operations\" SET \"AttentionKey\" = 'import_storage_full' WHERE \"Id\" = {operation}");
            using var left = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/activity/queue/pause", new PauseActivityDownloadDataV1(true));
            Assert.AreEqual(HttpStatusCode.OK, left.StatusCode);
            Assert.AreEqual(2, usenet.Commands.Count, "A download waiting for a person is not told to pause.");
        }

        // The dock's chosen rows: each is told as on its own; one client's pause leaves the others' downloads alone.
        [TestMethod]
        public async Task QueueAction_ChosenDownloadsAndOneClient_PauseResumeAndRemove()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet);
            var operation = await GrabbedOperationAsync(host, usenet);
            async Task<object?> StateAsync() => await host.ScalarAsync($"SELECT \"DownloadStateTypeId\" FROM \"Operations\" WHERE \"Id\" = {operation}");

            using var other = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/activity/queue/pause?downloadClientKindId=Usenet", new PauseActivityDownloadDataV1(true));
            Assert.AreEqual(HttpStatusCode.OK, other.StatusCode, await other.Content.ReadAsStringAsync());
            Assert.AreNotEqual((short)3, await StateAsync(), "Another client's pause leaves SABnzbd's download running.");
            Assert.AreEqual(0, usenet.Commands.Count);
            using var own = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/activity/queue/pause?downloadClientKindId=Sabnzbd", new PauseActivityDownloadDataV1(true));
            Assert.AreEqual(HttpStatusCode.OK, own.StatusCode, await own.Content.ReadAsStringAsync());
            Assert.AreEqual((short)3, await StateAsync());

            using var resumed = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/activity/downloads", new ApplyActivityDownloadsDataV1([operation, 999_999], DownloadBulkActionType.Resume));
            Assert.AreEqual(HttpStatusCode.OK, resumed.StatusCode, await resumed.Content.ReadAsStringAsync());
            Assert.AreEqual((short)2, await StateAsync(), "A download that is not in the queue is skipped.");
            CollectionAssert.AreEqual(new[] { "queue:pause:SABnzbd_nzo_1:", "queue:resume:SABnzbd_nzo_1:" }, usenet.Commands);

            using var removed = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/activity/downloads", new ApplyActivityDownloadsDataV1([operation], DownloadBulkActionType.Remove));
            Assert.AreEqual(HttpStatusCode.OK, removed.StatusCode, await removed.Content.ReadAsStringAsync());
            Assert.AreEqual("download_removed", await host.ScalarAsync($"SELECT \"ErrorKey\" FROM \"Operations\" WHERE \"Id\" = {operation}"));
            Assert.AreEqual((short)5, await host.ScalarAsync("SELECT \"AcquisitionReleaseStatusTypeId\" FROM \"AcquisitionReleases\""), "Removed without blocking, the release stays allowed.");
        }

        // Sonarr's remove dialog: a running download cannot be ignored and stays; one whose import waits is ignored without telling SABnzbd and its release stays allowed;
        // taken again and removed from the client with "block and search", SABnzbd deletes the job, the release is blocked and the target searched at once.
        [TestMethod]
        public async Task QueueAction_RemoveDialog_IgnoresOnlyWaitingImportsAndBlocksAsChosen()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet, razor: true);
            var operation = await GrabbedOperationAsync(host, usenet);
            async Task<object?> StatusAsync() => await host.ScalarAsync($"SELECT \"OperationStatusTypeId\" FROM \"Operations\" WHERE \"Id\" = {operation}");

            using var skipped = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/activity/downloads/remove",
                new RemoveActivityDownloadsDataV1([operation, 999_999], QueueRemovalMethodType.Ignore, QueueBlocklistMethodType.BlocklistOnly));
            Assert.AreEqual(HttpStatusCode.OK, skipped.StatusCode, await skipped.Content.ReadAsStringAsync());
            Assert.AreEqual((short)2, await StatusAsync(), "A running download is not ignored.");

            // The queue page's bulk form, as the bar and the dialog post it.
            await host.Fixture.RunSqlAsync($"UPDATE \"Operations\" SET \"AttentionKey\" = 'import_quality_not_allowed' WHERE \"Id\" = {operation}");
            using var queue = await host.SendAsync(HttpMethod.Get, "/Admin/Queue");
            var html = await queue.Content.ReadAsStringAsync();
            StringAssert.Contains(html, "data-dock-select-all");
            StringAssert.Contains(html, $"data-queue-remove=\"{operation}\"");
            StringAssert.Contains(html, "id=\"queue-remove-selected\"");
            using var ignored = await host.SendAsync(HttpMethod.Post, "/Admin/Queue?handler=Bulk", new FormUrlEncodedContent(new[]
            {
                new KeyValuePair<string, string>("operationIds", operation.ToString(System.Globalization.CultureInfo.InvariantCulture)), new("bulk", "Remove"),
                new("queueRemovalMethodTypeId", "Ignore"), new("queueBlocklistMethodTypeId", "DoNotBlocklist")
            }));
            Assert.AreEqual(HttpStatusCode.Redirect, ignored.StatusCode, await ignored.Content.ReadAsStringAsync());
            Assert.AreEqual((short)4, await StatusAsync());
            Assert.AreEqual(0, usenet.Commands.Count, "Ignored, SABnzbd keeps the job and its files.");
            Assert.AreEqual((short)5, await host.ScalarAsync("SELECT \"AcquisitionReleaseStatusTypeId\" FROM \"AcquisitionReleases\""));
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"NextSearchAt\" > now() + interval '20 minutes' FROM \"WantedItems\" WHERE \"Id\" = 600"), "Not blocked, no search now.");

            // The allowed release is taken again, then removed from the client and blocked with a search.
            await host.Fixture.RunSqlAsync("UPDATE \"WantedItems\" SET \"NextSearchAt\" = now() - interval '1 minute' WHERE \"Id\" = 600");
            await RunAsync<SearchDueWantedV1>(host);
            var next = (long?)await host.ScalarAsync("SELECT \"Id\" FROM \"Operations\" WHERE \"OperationTypeId\" = 2 AND \"OperationStatusTypeId\" IN (1, 2)");
            Assert.IsNotNull(next, "The allowed release is taken again.");
            var second = next.Value;
            using var blocked = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/activity/downloads/remove",
                new RemoveActivityDownloadsDataV1([second], QueueRemovalMethodType.RemoveFromClient, QueueBlocklistMethodType.BlocklistAndSearch));
            Assert.AreEqual(HttpStatusCode.OK, blocked.StatusCode, await blocked.Content.ReadAsStringAsync());
            Assert.IsTrue(usenet.Commands.Any(command => command.StartsWith("queue:delete:", StringComparison.Ordinal)), string.Join(", ", usenet.Commands));
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"AcquisitionReleases\" WHERE \"AcquisitionReleaseStatusTypeId\" <> 4"));
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"NextSearchAt\" <= now() FROM \"WantedItems\" WHERE \"Id\" = 600"));
        }

        // The queue's filter by reason: a running download is Downloading, then its refused quality, its files to assign, its source check; the page keeps the choice.
        [TestMethod]
        public async Task Queue_FilterByReason_ShowsOnlyEntriesWithThatReason()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet, razor: true);
            var operation = await GrabbedOperationAsync(host, usenet);
            async Task<int> CountAsync(string reason)
            {
                using var read = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/activity?QueueOnly=true&QueueReasonTypeId=" + reason);
                Assert.AreEqual(HttpStatusCode.OK, read.StatusCode, await read.Content.ReadAsStringAsync());
                return (await read.Content.ReadFromJsonAsync<PageResult<ActivityItemV1>>())!.Items.Count(item => item.Id == operation);
            }

            var all = new[] { "Downloading", "QualityNotAllowed", "Mapping", "Source", "OtherWait", "Limited" };
            async Task ExpectAsync(string only)
            {
                foreach (var reason in all) Assert.AreEqual(reason == only ? 1 : 0, await CountAsync(reason), reason + " while " + only);
            }

            await ExpectAsync("Downloading");
            await host.Fixture.RunSqlAsync($"UPDATE \"Operations\" SET \"AttentionKey\" = 'import_quality_not_allowed', \"AttentionProposal\" = '[]'::jsonb WHERE \"Id\" = {operation}");
            await ExpectAsync("QualityNotAllowed");
            await host.Fixture.RunSqlAsync($"UPDATE \"Operations\" SET \"AttentionKey\" = 'import_ambiguous_title' WHERE \"Id\" = {operation}");
            await ExpectAsync("Mapping");
            await host.Fixture.RunSqlAsync($"UPDATE \"Operations\" SET \"AttentionKey\" = 'source_check', \"AttentionUrl\" = 'https://source.example/book', \"AttentionProposal\" = NULL WHERE \"Id\" = {operation}");
            await ExpectAsync("Source");
            await host.Fixture.RunSqlAsync($"UPDATE \"Operations\" SET \"AttentionKey\" = 'import_storage_full', \"AttentionUrl\" = NULL WHERE \"Id\" = {operation}");
            await ExpectAsync("OtherWait");

            using var page = await host.SendAsync(HttpMethod.Get, "/Admin/Queue?reason=Mapping");
            var html = await page.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, page.StatusCode, html);
            StringAssert.Contains(html, "name=\"reason\"");
            StringAssert.Contains(html, "value=\"Mapping\" selected=\"selected\"");
            Assert.IsFalse(html.Contains($"data-queue-remove=\"{operation}\"", StringComparison.Ordinal), "A wait of another kind is not shown.");
        }

        // SABnzbd hears a priority, a move to the top and its speed limit through its own API; a download added by hand goes to it like a grab.
        [TestMethod]
        public async Task QueueAction_SabnzbdPriorityMoveLimitAndAdd_UseItsApi()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet);
            var operation = await GrabbedOperationAsync(host, usenet);
            var sab = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"AcquisitionConnections\" WHERE \"Name\" = 'SAB'"))!;

            using var prioritized = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/activity/downloads/priority", new PrioritizeActivityDownloadsDataV1([operation], DownloadPriorityType.Force));
            Assert.AreEqual(HttpStatusCode.OK, prioritized.StatusCode, await prioritized.Content.ReadAsStringAsync());
            using var top = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/activity/downloads", new ApplyActivityDownloadsDataV1([operation], DownloadBulkActionType.MoveToTop));
            Assert.AreEqual(HttpStatusCode.OK, top.StatusCode, await top.Content.ReadAsStringAsync());
            Assert.AreEqual((short)4, await host.ScalarAsync($"SELECT \"DownloadPriorityTypeId\" FROM \"Operations\" WHERE \"Id\" = {operation}"));

            // A forced download keeps running when its client is paused.
            using var paused = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/activity/queue/pause?downloadClientKindId=Sabnzbd", new PauseActivityDownloadDataV1(true));
            Assert.AreEqual(HttpStatusCode.OK, paused.StatusCode, await paused.Content.ReadAsStringAsync());

            var client = "downloadClientKindId=Sabnzbd&acquisitionConnectionId=" + sab;
            using var limited = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/activity/clients/speed-limit?" + client, new SetDownloadSpeedLimitDataV1(5_000_000));
            Assert.AreEqual(HttpStatusCode.OK, limited.StatusCode, await limited.Content.ReadAsStringAsync());
            using var limit = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/activity/clients/speed-limit?" + client);
            Assert.AreEqual(4882L * 1024, (await limit.Content.ReadFromJsonAsync<DownloadSpeedLimitV1>())!.MaxBytesPerSecond);
            using var freed = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/activity/clients/speed-limit?" + client, new SetDownloadSpeedLimitDataV1(null));
            Assert.AreEqual(HttpStatusCode.OK, freed.StatusCode, await freed.Content.ReadAsStringAsync());
            CollectionAssert.AreEqual(new[] { "queue:priority:SABnzbd_nzo_1:2", "switch::SABnzbd_nzo_1:0", "config:speedlimit:4882K:", "config:speedlimit:0:" }, usenet.Commands);

            // A torrent address is no NZB for SABnzbd; an NZB address goes to it as a grab of the wanted title, without an indexer.
            var wanted = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"WantedItems\" ORDER BY \"Id\" LIMIT 1"))!;
            using var refused = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/activity/downloads/add?" + client, new AddActivityDownloadDataV1(wanted, "magnet:?xt=urn:btih:abc&dn=Other"));
            Assert.AreEqual(HttpStatusCode.BadRequest, refused.StatusCode);
            await host.Fixture.RunSqlAsync($"UPDATE \"Operations\" SET \"OperationStatusTypeId\" = 3, \"FinishedAt\" = now(), \"DownloadStateTypeId\" = NULL WHERE \"Id\" = {operation}");
            using var added = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/activity/downloads/add?" + client, new AddActivityDownloadDataV1(wanted, "https://nzb.example.test/get/Example.Movie.2005.1080p.WEB-DL.nzb"));
            Assert.AreEqual(HttpStatusCode.OK, added.StatusCode, await added.Content.ReadAsStringAsync());
            Assert.AreEqual("https://nzb.example.test/get/Example.Movie.2005.1080p.WEB-DL.nzb", usenet.Grabbed[^1]);
            Assert.AreEqual("Example.Movie.2005.1080p.WEB-DL", await host.ScalarAsync("SELECT \"Title\" FROM \"AcquisitionReleases\" ORDER BY \"Id\" DESC LIMIT 1"));
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"AcquisitionConnectionId\" IS NULL FROM \"AcquisitionReleases\" ORDER BY \"Id\" DESC LIMIT 1"));
        }

        // The Downloads page: a tab per switched-on client with its open downloads, one client's queue and history, the category and failed-only filters, and the Direct panel's link.
        [TestMethod]
        public async Task DownloadsPage_TabsQueueAndHistory_FollowTheClients()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, new FakeUsenet(), razor: true);
            var sab = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"AcquisitionConnections\" WHERE \"Name\" = 'SAB'"))!;
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "AcquisitionConnections" ("Id", "Name", "AcquisitionConnectionTypeId", "Host", "Port", "UseSsl", "MaxConnections") VALUES (901, 'News A', 6, 'news.example.test', 563, TRUE, 20);
                INSERT INTO "AcquisitionConnections" ("Id", "Name", "AcquisitionConnectionTypeId", "BaseUrl") VALUES (902, 'Gutenberg', 3, 'https://gutendex.example.test');
                INSERT INTO "AcquisitionConnections" ("Id", "Name", "AcquisitionConnectionTypeId", "BaseUrl", "ProtectedApiKey", "IsEnabled") VALUES (903, 'Old qBit', 9, 'https://qbit.example.test', '\x00'::bytea, FALSE);
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (801, 1, 'Queue Film'), (802, 3, 'Queue Book');
                INSERT INTO "WantedItems" ("Id", "WorkId") VALUES (801, 801), (802, 802);
                INSERT INTO "WorkTitles" ("WorkId", "Title", "IsManual") VALUES (801, 'Queue Film', TRUE), (802, 'Queue Book', TRUE);
                INSERT INTO "AcquisitionReleases" ("Id", "WantedItemId", "ReleaseIdentity", "Title", "AcquisitionReleaseStatusTypeId")
                VALUES (1, 801, 'q-1', 'Release 1', 1), (2, 801, 'q-2', 'Release 2', 1), (3, 802, 'q-3', 'Release 3', 1), (4, 801, 'q-4', 'Release 4', 3), (5, 801, 'q-5', 'Release 5', 2),
                    (6, 801, 'q-6', 'Release 6', 1), (7, 801, 'q-7', 'Release 7', 2);
                INSERT INTO "Operations" ("Id", "OperationTypeId", "OperationStatusTypeId", "AcquisitionReleaseId", "AcquisitionConnectionId", "SizeBytes", "RemainingBytes", "EtaSeconds",
                    "DownloadStateTypeId", "AttentionKey", "AttentionUrl", "ErrorKey", "FinishedAt")
                VALUES
                    (1, 2, 2, 1, {sab}, 1000, 500, 10, 2, NULL, NULL, NULL, NULL),
                    (2, 2, 2, 2, 901, 1000, 900, NULL, 3, NULL, NULL, NULL, NULL),
                    (3, 2, 2, 3, 902, NULL, NULL, NULL, NULL, 'source_manual_link', 'https://books.example.test/dracula', NULL, NULL),
                    (4, 2, 4, 4, {sab}, NULL, NULL, NULL, NULL, NULL, NULL, 'download_failed', now()),
                    (5, 2, 3, 5, 901, NULL, NULL, NULL, NULL, NULL, NULL, NULL, now()),
                    (6, 2, 1, 6, 901, NULL, NULL, NULL, 1, NULL, NULL, NULL, NULL),
                    (7, 2, 3, 7, {sab}, NULL, NULL, NULL, NULL, NULL, NULL, NULL, now() - interval '1 hour');
                """);

            using var listed = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/activity/clients");
            Assert.AreEqual(HttpStatusCode.OK, listed.StatusCode, await listed.Content.ReadAsStringAsync());
            var clients = (await listed.Content.ReadFromJsonAsync<BaseDataList<DownloadClientV1>>())!;
            CollectionAssert.AreEqual(new[] { DownloadClientKind.Usenet, DownloadClientKind.Sabnzbd, DownloadClientKind.Direct }, clients.Select(client => client.DownloadClientKindId).ToArray(),
                "The switched-off qBittorrent has no tab.");
            var usenetTab = clients[0];
            Assert.AreEqual((null, 901L, 2, 0, 1, 0), (usenetTab.AcquisitionConnectionId, usenetTab.SettingsConnectionId, usenetTab.QueueCount, usenetTab.ActiveCount, usenetTab.PausedCount, usenetTab.WarningCount));
            var sabTab = clients[1];
            Assert.AreEqual((sab, 1, 1, 1, 50L, 500L), ((long)sabTab.AcquisitionConnectionId!, sabTab.QueueCount, sabTab.ActiveCount, sabTab.WarningCount, sabTab.BytesPerSecond, sabTab.RemainingBytes));
            Assert.AreEqual((1, 1), (clients[2].QueueCount, clients[2].WarningCount));

            async Task<long[]> IdsAsync(string query)
            {
                using var response = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/activity?downloadsOnly=true&" + query);
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
                return [.. (await response.Content.ReadFromJsonAsync<PageResult<ActivityItemV1>>())!.Items.Select(item => item.Id)];
            }

            CollectionAssert.AreEqual(new long[] { 1, 2, 3, 6 }, await IdsAsync("activityFilterTypeId=All"), "The queue in the order its clients take it, the oldest first.");
            CollectionAssert.AreEqual(new long[] { 2, 6 }, await IdsAsync("activityFilterTypeId=All&downloadClientKindId=Usenet"));
            CollectionAssert.AreEqual(new long[] { 1 }, await IdsAsync("activityFilterTypeId=All&downloadClientKindId=Sabnzbd&acquisitionConnectionId=" + sab));
            CollectionAssert.AreEqual(new long[] { 3 }, await IdsAsync("activityFilterTypeId=All&mediaTypeId=Book"));
            CollectionAssert.AreEqual(new long[] { 5 }, await IdsAsync("activityFilterTypeId=History&downloadClientKindId=Usenet"));
            CollectionAssert.AreEqual(new long[] { 4 }, await IdsAsync("activityFilterTypeId=History&failedOnly=true"));

            // Jularr's own Usenet downloader: a priority, a download dragged before another (it takes that one's priority), and its speed limit.
            using var prioritized = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/activity/downloads/priority", new PrioritizeActivityDownloadsDataV1([2], DownloadPriorityType.High));
            Assert.AreEqual(HttpStatusCode.OK, prioritized.StatusCode, await prioritized.Content.ReadAsStringAsync());
            CollectionAssert.AreEqual(new long[] { 2 }, await IdsAsync("activityFilterTypeId=All&downloadPriorityTypeId=High"));
            using var moved = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/activity/6/move", new MoveActivityDownloadDataV1(2));
            Assert.AreEqual(HttpStatusCode.OK, moved.StatusCode, await moved.Content.ReadAsStringAsync());
            CollectionAssert.AreEqual(new long[] { 2, 6 }, await IdsAsync("activityFilterTypeId=All&downloadClientKindId=Usenet"), "An already started download stays above untouched downloads; their engine order remains saved.");
            Assert.AreEqual((short)3, await host.ScalarAsync("SELECT \"DownloadPriorityTypeId\" FROM \"Operations\" WHERE \"Id\" = 6"));
            using var limited = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/activity/clients/speed-limit?downloadClientKindId=Usenet", new SetDownloadSpeedLimitDataV1(5_000_000));
            Assert.AreEqual(HttpStatusCode.OK, limited.StatusCode, await limited.Content.ReadAsStringAsync());
            using var limit = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/activity/clients/speed-limit?downloadClientKindId=Usenet");
            Assert.AreEqual(5_000_000L, (await limit.Content.ReadFromJsonAsync<DownloadSpeedLimitV1>())!.MaxBytesPerSecond);
            using var servers = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/activity/news-servers");
            var server = (await servers.Content.ReadFromJsonAsync<BaseDataList<NewsServerV1>>())!.Single();
            Assert.AreEqual((901L, 20, 0), (server.AcquisitionConnectionId, server.MaxConnections, server.Connections));

            // The history: one entry deleted, then SABnzbd's completed ones cleared; its failed one stays.
            using var deleted = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/activity/history/delete", new DeleteActivityHistoryDataV1([5]));
            Assert.AreEqual(HttpStatusCode.OK, deleted.StatusCode, await deleted.Content.ReadAsStringAsync());
            using var cleared = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/activity/history/clear?downloadClientKindId=Sabnzbd&acquisitionConnectionId=" + sab);
            Assert.AreEqual(HttpStatusCode.OK, cleared.StatusCode, await cleared.Content.ReadAsStringAsync());
            CollectionAssert.AreEqual(new long[] { 4 }, await IdsAsync("activityFilterTypeId=History"));

            // The page: All and a tab per client, the phase on each row, and the Direct panel's link for the download that needs one.
            using var page = await host.SendAsync(HttpMethod.Get, "/Admin/Downloads");
            var html = await page.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, page.StatusCode, html);
            StringAssert.Contains(html, "href=\"/Admin/Downloads?Client=Usenet\"");
            StringAssert.Contains(html, "href=\"/Admin/Downloads?Client=Sabnzbd&amp;ConnectionId=" + sab + "\"");
            StringAssert.Contains(html, "href=\"/Admin/Downloads?Client=Direct\"");
            Assert.IsFalse(html.Contains("Client=Qbittorrent", StringComparison.Ordinal));
            StringAssert.Contains(html, "data-phase=\"downloading\"");
            StringAssert.Contains(html, "data-phase=\"failed\"");
            using var usenetPage = await host.SendAsync(HttpMethod.Get, "/Admin/Downloads?Client=Usenet");
            var usenetHtml = await usenetPage.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, usenetPage.StatusCode, usenetHtml);
            StringAssert.Contains(usenetHtml, "data-move-id=\"6\"");
            StringAssert.Contains(usenetHtml, "name=\"maxBytesPerSecond\"");
            StringAssert.Contains(usenetHtml, "data-live=\"downloads:Usenet\"");
            StringAssert.Contains(usenetHtml, "data-live=\"news-server:901\"");
            StringAssert.Contains(usenetHtml, "href=\"/Admin/Downloads?Client=Usenet&amp;add=true\"");
            using var adding = await host.SendAsync(HttpMethod.Get, "/Admin/Downloads?Client=Usenet&add=true&addq=Queue%20Book");
            var addingHtml = await adding.Content.ReadAsStringAsync();
            StringAssert.Contains(addingHtml, "name=\"wantedItemId\" value=\"802\"");
            StringAssert.Contains(addingHtml, "handler=Add");
            using var direct = await host.SendAsync(HttpMethod.Get, "/Admin/Downloads?Client=Direct");
            var directHtml = await direct.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, direct.StatusCode, directHtml);
            StringAssert.Contains(directHtml, "handler=SourceLink&amp;operationId=3");
            StringAssert.Contains(directHtml, "https://books.example.test/dracula");
            Assert.IsFalse(directHtml.Contains("Release 1", StringComparison.Ordinal), "Another client's download is not on the Direct tab.");
            Assert.IsFalse(directHtml.Contains("add=true", StringComparison.Ordinal), "Direct sources take no download by hand.");
            Assert.IsFalse(directHtml.Contains("maxBytesPerSecond", StringComparison.Ordinal), "Direct sources keep their own pace.");
        }

        [TestMethod]
        public async Task DownloadsList_SearchesTheWholeListPagesByAKeysetAndFiltersTheHistoryByState()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, new FakeUsenet(), razor: true);
            // ten open downloads (some started, one with a high priority, some with a queue position) and five finished ones (failed, done, importing) with different end times
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "AcquisitionConnections" ("Id", "Name", "AcquisitionConnectionTypeId", "Host", "UseSsl") VALUES (951, 'Keyset news', 6, 'news.example.test', TRUE);
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle")
                    SELECT 950 + n, 1, CASE n WHEN 2 THEN 'Beta_Film 100%' WHEN 3 THEN 'Gamma Alpha' ELSE 'Film number ' || n END FROM generate_series(1, 15) AS n;
                INSERT INTO "WantedItems" ("Id", "WorkId") SELECT 950 + n, 950 + n FROM generate_series(1, 15) AS n;
                INSERT INTO "AcquisitionReleases" ("Id", "WantedItemId", "ReleaseIdentity", "Title", "AcquisitionReleaseStatusTypeId")
                    SELECT 950 + n, 950 + n, 'k-' || n, 'Release.' || n, 1 FROM generate_series(1, 15) AS n;
                INSERT INTO "Operations" ("Id", "OperationTypeId", "OperationStatusTypeId", "AcquisitionReleaseId", "AcquisitionConnectionId", "DownloadStateTypeId", "ProgressPercent", "DownloadPriorityTypeId", "QueuePosition",
                    "ErrorKey", "FinishedAt", "CreatedAt")
                SELECT 950 + n, 2,
                    CASE WHEN n <= 10 THEN 2 WHEN n IN (11, 12) THEN 4 WHEN n IN (13, 14) THEN 3 ELSE 2 END,
                    950 + n, 951,
                    CASE WHEN n <= 10 THEN CASE WHEN n % 3 = 0 THEN 2 ELSE 1 END WHEN n = 15 THEN 4 WHEN n IN (13, 14) THEN 5 ELSE 3 END,
                    CASE WHEN n % 4 = 0 AND n <= 10 THEN 20 END,
                    CASE WHEN n = 5 THEN 4 ELSE 2 END,
                    CASE WHEN n % 2 = 0 AND n <= 10 THEN n END,
                    CASE WHEN n IN (11, 12) THEN 'download_failed' END,
                    CASE WHEN n IN (11, 12, 13, 14) THEN now() - make_interval(mins => n) END,
                    now() - make_interval(secs => n)
                FROM generate_series(1, 15) AS n;
                """);

            async Task<long[]> IdsAsync(string query)
            {
                using var response = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/activity?downloadsOnly=true&" + query);
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
                return [.. (await response.Content.ReadFromJsonAsync<PageResult<ActivityItemV1>>())!.Items.Select(item => item.Id)];
            }

            // the search covers the work's title and the release's title, in any case, and LIKE's own characters are plain
            CollectionAssert.AreEqual(new long[] { 953 }, await IdsAsync("activityFilterTypeId=All&search=gamma"));
            CollectionAssert.AreEqual(new long[] { 952 }, await IdsAsync("activityFilterTypeId=All&search=100%25"));
            CollectionAssert.AreEqual(new long[] { 952 }, await IdsAsync("activityFilterTypeId=All&search=a_f"));
            CollectionAssert.AreEqual(new long[] { 952 }, await IdsAsync("activityFilterTypeId=All&search=%25"), "A percent sign is the character itself.");
            CollectionAssert.AreEqual(Array.Empty<long>(), await IdsAsync("activityFilterTypeId=All&search=a%25f"), "and no wildcard.");
            CollectionAssert.AreEqual(new long[] { 957 }, await IdsAsync("activityFilterTypeId=All&search=release.7"));
            CollectionAssert.AreEqual(new long[] { 955 }, await IdsAsync("activityFilterTypeId=All&search=film%20number%205"));

            // the keyset: pages of three, each starting after the last row of the one before, give the whole list once and in the list's own order
            foreach (var filter in new[] { "All", "History" })
            {
                var whole = await IdsAsync("pageSize=100&activityFilterTypeId=" + filter);
                Assert.IsTrue(whole.Length >= 5, filter);
                var walked = new List<long>();
                long[] page;
                var after = "";
                do
                {
                    page = await IdsAsync("pageSize=3&activityFilterTypeId=" + filter + after);
                    walked.AddRange(page);
                    if (page.Length > 0) after = "&afterId=" + page[^1];
                }
                while (page.Length == 3);
                CollectionAssert.AreEqual(whole, walked.ToArray(), "The keyset walk of " + filter + " is the list itself.");
            }

            // the history by state, from SQL: failed, importing (post-processing), done
            CollectionAssert.AreEquivalent(new long[] { 961, 962 }, await IdsAsync("pageSize=100&activityFilterTypeId=History&historyStatus=1"));
            CollectionAssert.AreEquivalent(new long[] { 965 }, await IdsAsync("pageSize=100&activityFilterTypeId=History&historyStatus=2"));
            CollectionAssert.AreEquivalent(new long[] { 963, 964 }, await IdsAsync("pageSize=100&activityFilterTypeId=History&historyStatus=3"));
            // a cursor on a row that is gone gives nothing rather than the list again
            CollectionAssert.AreEqual(Array.Empty<long>(), await IdsAsync("activityFilterTypeId=All&afterId=99999"));
        }

        [TestMethod]
        public async Task DownloadsLifecycle_PostProcessingAndImportAttention_AreHistoryWithoutFinishingTheOperation()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, new FakeUsenet(), razor: true);
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "AcquisitionConnections" ("Id", "Name", "AcquisitionConnectionTypeId", "Host", "UseSsl") VALUES (901, 'Lifecycle news', 6, 'news.example.test', TRUE);
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (901, 1, 'Lifecycle Film');
                INSERT INTO "WantedItems" ("Id", "WorkId") VALUES (901, 901);
                INSERT INTO "AcquisitionReleases" ("Id", "WantedItemId", "ReleaseIdentity", "Title", "AcquisitionReleaseStatusTypeId")
                VALUES (901, 901, 'lifecycle', 'Lifecycle.Film.2020.1080p', 1);
                INSERT INTO "Operations" ("Id", "OperationTypeId", "OperationStatusTypeId", "AcquisitionReleaseId", "AcquisitionConnectionId", "DownloadStateTypeId")
                VALUES (901, 2, 2, 901, 901, 1);
                """);

            async Task<long[]> IdsAsync(string query)
            {
                using var response = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/activity?" + query);
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
                return [.. (await response.Content.ReadFromJsonAsync<PageResult<ActivityItemV1>>())!.Items.Select(item => item.Id)];
            }
            async Task<DownloadClientV1> ClientAsync()
            {
                using var response = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/activity/clients");
                return (await response.Content.ReadFromJsonAsync<BaseDataList<DownloadClientV1>>())!.Single(client => client.DownloadClientKindId == DownloadClientKind.Usenet);
            }

            CollectionAssert.Contains(await IdsAsync("downloadsOnly=true"), 901L);
            await host.Fixture.RunSqlAsync("""UPDATE "Operations" SET "DownloadStateTypeId" = 2, "SizeBytes" = 1000, "RemainingBytes" = 600, "EtaSeconds" = 6 WHERE "Id" = 901""");
            var client = await ClientAsync();
            Assert.AreEqual((1, 1, 0, 100L), (client.QueueCount, client.ActiveCount, client.PostProcessingCount, client.BytesPerSecond));
            foreach (var stage in new[] { 6, 7, 8, 9, 4 })
            {
                await host.Fixture.RunSqlAsync($"""UPDATE "Operations" SET "DownloadStateTypeId" = {stage}, "RemainingBytes" = 0, "EtaSeconds" = NULL WHERE "Id" = 901""");
                CollectionAssert.DoesNotContain(await IdsAsync("downloadsOnly=true"), 901L);
                CollectionAssert.Contains(await IdsAsync("downloadsOnly=true&activityFilterTypeId=History"), 901L);
                client = await ClientAsync();
                Assert.AreEqual((0, 0, 1, 0L), (client.QueueCount, client.ActiveCount, client.PostProcessingCount, client.BytesPerSecond));
            }

            await host.Fixture.RunSqlAsync("""UPDATE "Operations" SET "DownloadStateTypeId" = 5, "AttentionKey" = 'import_ambiguous_title' WHERE "Id" = 901""");
            CollectionAssert.Contains(await IdsAsync("queueOnly=true"), 901L, "Arr+ retains the unresolved import.");
            CollectionAssert.DoesNotContain(await IdsAsync("downloadsOnly=true"), 901L);
            CollectionAssert.Contains(await IdsAsync("downloadsOnly=true&activityFilterTypeId=History"), 901L);
            client = await ClientAsync();
            Assert.AreEqual((0, 0, 0, 1), (client.QueueCount, client.ActiveCount, client.PostProcessingCount, client.WarningCount));
            Assert.AreEqual((short)2, await host.ScalarAsync("""SELECT "OperationStatusTypeId" FROM "Operations" WHERE "Id" = 901"""));
            Assert.AreEqual(DBNull.Value, await host.ScalarAsync("""SELECT "FinishedAt" FROM "Operations" WHERE "Id" = 901"""));

            using var fragment = await host.SendAsync(HttpMethod.Get, "/Admin/Downloads?handler=Live&Client=Usenet");
            var html = await fragment.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, fragment.StatusCode, html);
            StringAssert.Contains(html, "Download completed");
            StringAssert.Contains(html, "Import needs help:");
            StringAssert.Contains(html, "/Admin/Queue?operation=901");
            Assert.IsFalse(html.Contains("handler=DeleteHistory", StringComparison.Ordinal), "An unresolved import cannot be deleted through history.");
            Assert.AreEqual("no-store", fragment.Headers.CacheControl!.ToString());
            await host.Fixture.RunSqlAsync("""UPDATE "Operations" SET "OperationStatusTypeId" = 4, "AttentionKey" = NULL, "ErrorKey" = 'download_failed', "FinishedAt" = now() WHERE "Id" = 901""");
            using var failed = await host.SendAsync(HttpMethod.Get, "/Admin/Downloads?handler=Live&Client=Usenet");
            var failureHtml = await failed.Content.ReadAsStringAsync();
            StringAssert.Contains(failureHtml, "Failed");
            Assert.IsFalse(failureHtml.Contains("Imported into library", StringComparison.Ordinal), "An import failure cannot claim library availability.");
        }

        // The pages of the Downloads group: the news servers with what their last pass measured, the external clients, and the speed limit of every client that can be held back.
        [TestMethod]
        public async Task DownloaderPages_ServersClientsAndSpeed_ShowTheirOwnKind()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, new FakeUsenet(), razor: true);
            var sab = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"AcquisitionConnections\" WHERE \"Name\" = 'SAB'"))!;
            await host.Fixture.RunSqlAsync("""INSERT INTO "AcquisitionConnections" ("Id", "Name", "AcquisitionConnectionTypeId", "Host", "Port", "UseSsl", "MaxConnections") VALUES (901, 'News A', 6, 'news.example.test', 563, TRUE, 20)""");

            // The list service keeps to the kinds it is asked for.
            using var listed = await host.SendAsync(HttpMethod.Get, Connections + "?acquisitionConnectionTypeIds=6");
            Assert.AreEqual(HttpStatusCode.OK, listed.StatusCode, await listed.Content.ReadAsStringAsync());
            CollectionAssert.AreEqual(new long[] { 901 }, (await listed.Content.ReadFromJsonAsync<PageResult<AcquisitionConnectionDetailsV1>>())!.Items.Select(item => item.Id).ToArray());

            // Servers: the news server's card with its live figures and the add button for another; no external client.
            using var servers = await host.SendAsync(HttpMethod.Get, "/Admin/Downloads/Servers");
            var serversHtml = await servers.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, servers.StatusCode, serversHtml);
            StringAssert.Contains(serversHtml, "News A");
            StringAssert.Contains(serversHtml, "data-live=\"news-server:901\" data-live-text=\"connections\">0 of 20<");
            StringAssert.Contains(serversHtml, "Add news server");
            Assert.IsFalse(serversHtml.Contains("AcquisitionConnectionId=" + sab, StringComparison.Ordinal));
            Assert.IsFalse(serversHtml.Contains("Add download client", StringComparison.Ordinal));

            // External clients: SABnzbd, not the news server; an older address of a client leads to the page of its kind.
            using var clients = await host.SendAsync(HttpMethod.Get, "/Admin/Downloads/Clients");
            var clientsHtml = await clients.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, clients.StatusCode, clientsHtml);
            StringAssert.Contains(clientsHtml, "AcquisitionConnectionId=" + sab);
            Assert.IsFalse(clientsHtml.Contains("News A", StringComparison.Ordinal));
            using var moved = await host.SendAsync(HttpMethod.Get, "/Admin/Acquisition/Downloads?PageNumber=1&AcquisitionConnectionId=" + sab + "&Pane=files");
            Assert.AreEqual(HttpStatusCode.Redirect, moved.StatusCode);
            Assert.AreEqual("/Admin/Downloads/Clients?PageNumber=1&AcquisitionConnectionId=" + sab + "&Pane=files", moved.Headers.Location!.OriginalString);
            Assert.IsFalse(clientsHtml.Contains("Type=Torrent", StringComparison.Ordinal), "The torrent engine is offered only with its module.");
            StringAssert.Contains(clientsHtml, "Type=Sabnzbd");
            using var former = await host.SendAsync(HttpMethod.Get, "/Admin/Acquisition/Downloads?Type=Torrent");
            Assert.AreEqual(HttpStatusCode.Redirect, former.StatusCode);
            Assert.AreEqual("/Admin/Downloads/Clients?Type=Torrent", former.Headers.Location!.OriginalString);

            // Speed: a card per client with its live speed and its limit, saved for Jularr's Usenet downloader into its workspace.
            using var speed = await host.SendAsync(HttpMethod.Get, "/Admin/Downloads/Speed");
            var speedHtml = await speed.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, speed.StatusCode, speedHtml);
            StringAssert.Contains(speedHtml, "Jularr Usenet");
            StringAssert.Contains(speedHtml, "data-live=\"downloads:Usenet\" data-live-text=\"speed\"");
            StringAssert.Contains(speedHtml, "handler=Limit&amp;client=Sabnzbd&amp;connectionId=" + sab);
            Assert.AreEqual(2, System.Text.RegularExpressions.Regex.Matches(speedHtml, "name=\"MaxBytesPerSecond\"").Count);
            using var limited = await host.SendAsync(HttpMethod.Post, "/Admin/Downloads/Speed?handler=Limit&client=Usenet",
                new Dictionary<string, string> { ["__RequestVerificationToken"] = LibraryTests.Token(speedHtml), ["MaxBytesPerSecond"] = "5000000" });
            Assert.AreEqual(HttpStatusCode.Redirect, limited.StatusCode, await limited.Content.ReadAsStringAsync());
            Assert.AreEqual(5_000_000L, await host.ScalarAsync("SELECT \"MaxBytesPerSecond\" FROM \"DownloadStorageSettings\" WHERE \"DownloadStorageAreaId\" = 1"));
            using var freed = await host.SendAsync(HttpMethod.Post, "/Admin/Downloads/Speed?handler=Limit&client=Usenet",
                new Dictionary<string, string> { ["__RequestVerificationToken"] = LibraryTests.Token(speedHtml), ["MaxBytesPerSecond"] = "" });
            Assert.AreEqual(HttpStatusCode.Redirect, freed.StatusCode, await freed.Content.ReadAsStringAsync());
            Assert.AreEqual(DBNull.Value, await host.ScalarAsync("SELECT \"MaxBytesPerSecond\" FROM \"DownloadStorageSettings\" WHERE \"DownloadStorageAreaId\" = 1"));
        }

        // A waiting download is read again on request; one that is not waiting has nothing to retry.
        [TestMethod]
        public async Task QueueAction_RetryImport_ReadsAWaitingDownloadAgain()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet);
            var operation = await GrabbedOperationAsync(host, usenet);
            using var nothing = await host.SendAsync(HttpMethod.Post, $"/api/v1/admin/activity/{operation}/retry-import");
            Assert.AreEqual(HttpStatusCode.BadRequest, nothing.StatusCode);

            var completed = Path.Combine(downloads.Path, "movies", Feature);
            Directory.CreateDirectory(completed);
            File.WriteAllBytes(Path.Combine(completed, "Example.Movie.2005.1080p.WEB-DL.H264-GRP.mkv"), new byte[4096]);
            usenet.Queue = FakeUsenet.EmptyQueue;
            usenet.History = """{"history":{"slots":[{"nzo_id":"SABnzbd_nzo_1","name":"Example","status":"Completed","storage":"/downloads/movies/FEATURE"}]}}""".Replace("FEATURE", Feature, StringComparison.Ordinal);
            await RunAsync<MonitorDownloadsV1>(host);
            Assert.AreEqual("import_ambiguous_title", await host.ScalarAsync($"SELECT \"AttentionKey\" FROM \"Operations\" WHERE \"Id\" = {operation}"));

            // The person put the right file in place; the next read imports it.
            File.Delete(Path.Combine(completed, "Example.Movie.2005.1080p.WEB-DL.H264-GRP.mkv"));
            File.WriteAllBytes(Path.Combine(completed, Feature + ".mkv"), new byte[4096]);
            using var retried = await host.SendAsync(HttpMethod.Post, $"/api/v1/admin/activity/{operation}/retry-import");
            Assert.AreEqual(HttpStatusCode.OK, retried.StatusCode, await retried.Content.ReadAsStringAsync());
            Assert.AreEqual(DBNull.Value, await host.ScalarAsync($"SELECT \"AttentionKey\" FROM \"Operations\" WHERE \"Id\" = {operation}"));
            await RunAsync<MonitorDownloadsV1>(host);
            Assert.AreEqual((short)3, await host.ScalarAsync($"SELECT \"OperationStatusTypeId\" FROM \"Operations\" WHERE \"Id\" = {operation}"));
        }

        private static async Task ImportClearFilmAsync(Host host, TemporaryDirectory downloads, FakeUsenet usenet)
        {
            await CreateWantedMovieAsync(host);
            await RunAsync<SearchDueWantedV1>(host);
            var completed = Path.Combine(downloads.Path, "movies", Feature);
            Directory.CreateDirectory(completed);
            File.WriteAllBytes(Path.Combine(completed, Feature + ".mkv"), new byte[4096]);
            usenet.Queue = FakeUsenet.EmptyQueue;
            usenet.History = """{"history":{"slots":[{"nzo_id":"SABnzbd_nzo_1","name":"Example","status":"Completed","storage":"/downloads/movies/FEATURE"}]}}""".Replace("FEATURE", Feature, StringComparison.Ordinal);
            await RunAsync<MonitorDownloadsV1>(host);
            Assert.AreEqual((short)3, await host.ScalarAsync("SELECT \"OperationStatusTypeId\" FROM \"Operations\" WHERE \"OperationTypeId\" = 2"));
        }

        // After a successful import the terminal job and completed source are cleaned up by default; the connection may opt out.
        [TestMethod]
        public async Task CompletedSabImport_RemovesItsJobFromTheClient_UnlessTheConnectionKeepsIt()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet);
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"RemovesCompleted\" FROM \"AcquisitionConnections\" WHERE \"AcquisitionConnectionTypeId\" = 2"));
            await ImportClearFilmAsync(host, downloads, usenet);
            CollectionAssert.AreEqual(new[] { "history:delete:SABnzbd_nzo_1:0" }, usenet.Commands);
            Assert.IsFalse(Directory.Exists(Path.Combine(downloads.Path, "movies", Feature)));
        }

        [TestMethod]
        public async Task CompletedSabImport_KeepsItsJobWhenTheConnectionSaysSo_AndWhenTheClientIsDown()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet);

            // Saved through the contract; the setting stays with the SABnzbd connection.
            using var read = await host.SendAsync(HttpMethod.Get, Connections + "/2");
            var sab = (await read.Content.ReadFromJsonAsync<AcquisitionConnectionDetailsV1>())!;
            Assert.IsTrue(sab.RemovesCompleted);
            using var saved = await host.SendAsync(HttpMethod.Put, Connections + "/2", new
            {
                sab.Name, sab.AcquisitionConnectionTypeId, sab.BaseUrl, ApiKey = (string?)null, sab.IsEnabled, sab.Priority, sab.Categories, sab.DownloadCategory, sab.RemotePath, sab.LocalPath,
                sab.DownloadStorageMountId, RemovesCompleted = false
            });
            Assert.AreEqual(HttpStatusCode.OK, saved.StatusCode, await saved.Content.ReadAsStringAsync());
            Assert.AreEqual(false, await host.ScalarAsync("SELECT \"RemovesCompleted\" FROM \"AcquisitionConnections\" WHERE \"AcquisitionConnectionTypeId\" = 2"));
            await ImportClearFilmAsync(host, downloads, usenet);
            Assert.AreEqual(0, usenet.Commands.Count, "A connection that keeps its jobs removes nothing.");

            // A client that cannot be told does not fail the import: a second film (the import moved the first one away) imports with it down.
            await host.Fixture.RunSqlAsync("UPDATE \"AcquisitionConnections\" SET \"RemovesCompleted\" = TRUE WHERE \"AcquisitionConnectionTypeId\" = 2");
            usenet.FailCommands = true;
            Directory.CreateDirectory(Path.Combine(downloads.Path, "movies", Feature));
            File.WriteAllBytes(Path.Combine(downloads.Path, "movies", Feature, Feature + ".mkv"), new byte[4096]);
            await host.Fixture.RunSqlAsync("UPDATE \"Operations\" SET \"OperationStatusTypeId\" = 2, \"FinishedAt\" = NULL WHERE \"OperationTypeId\" = 2");
            await RunAsync<MonitorDownloadsV1>(host);
            Assert.AreEqual((short)3, await host.ScalarAsync("SELECT \"OperationStatusTypeId\" FROM \"Operations\" WHERE \"OperationTypeId\" = 2"));
            Assert.AreEqual(0, usenet.Commands.Count);
        }

        private const string ManualImport = "/api/v1/admin/activity/manual-import";

        // A folder of any connected storage is read without a title: its film is recognised by the file's name, the release facts follow, and the import moves the file with its
        // subtitle into the library, says where it went and takes the folders it emptied, the chosen one too.
        [TestMethod]
        public async Task ManualImport_RecognisesTheFilmOfAFolder_AndMovesIt()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, new FakeUsenet());
            var wantedId = await CreateWantedMovieAsync(host);
            await CreateWantedMovieAsync(host, "Other Movie", 2019, 501, 601);
            var folder = Path.Combine(storage.Path, "1", "Incoming", "Release");
            Directory.CreateDirectory(Path.Combine(folder, "Sub"));
            File.WriteAllBytes(Path.Combine(folder, "Sub", Feature + ".mkv"), new byte[4096]);
            File.WriteAllBytes(Path.Combine(folder, "Sub", Feature + ".en.srt"), new byte[10]);

            using var read = await host.SendAsync(HttpMethod.Post, ManualImport + "/files", new ReadManualImportDataV1(1, "Incoming/Release"));
            Assert.AreEqual(HttpStatusCode.OK, read.StatusCode, await read.Content.ReadAsStringAsync());
            var file = (await read.Content.ReadFromJsonAsync<ManualImportFolderV1>())!.Files.Single();
            Assert.AreEqual(("Sub/" + Feature + ".mkv", wantedId, MediaType.Movie, "Example Movie (2020)"), (file.Path, file.WantedItemId, file.MediaTypeId, file.WorkTitle));
            Assert.AreEqual(("WEBDL-1080p", "GRP", (string?)null), (file.QualityKey, file.ReleaseGroup, file.ProblemKey));
            StringAssert.StartsWith(file.TargetName!, "Example Movie (2020)");

            using var imported = await host.SendAsync(HttpMethod.Post, ManualImport + "/import",
                new RunManualImportDataV1(1, "Incoming/Release", new BaseDataList<ManualImportChoiceV1>([new ManualImportChoiceV1(file.Path, true, null, null, file.WantedItemId)])));
            Assert.AreEqual(HttpStatusCode.OK, imported.StatusCode, await imported.Content.ReadAsStringAsync());
            var result = (await imported.Content.ReadFromJsonAsync<ManualImportResultV1>())!;
            Assert.AreEqual(1, result.Imported);
            var outcome = result.Files.Single();
            Assert.AreEqual((null, false), (outcome.FailureKey, outcome.SourceKept));
            StringAssert.EndsWith(outcome.TargetPath!, "/Movies/" + file.TargetName);

            var library = Path.Combine(storage.Path, "1", "Movies", file.TargetName!);
            Assert.AreEqual(4096, new FileInfo(library).Length);
            Assert.IsTrue(File.Exists(library[..^".mkv".Length] + ".en.srt"), "The subtitle named like the video follows it.");
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"MediaAssets\""));
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"ActivityEvents\" WHERE \"ActivityEventTypeId\" = 7"));

            // Every import moves: the source and the folders it emptied are gone, the storage's own folders stay.
            Assert.IsFalse(Directory.Exists(folder));
            Assert.IsTrue(Directory.Exists(Path.Combine(storage.Path, "1", "Incoming")));
        }

        // One folder of several kinds is recognised file by file: an episode of a series, an episode of it in a season folder whose file name says nothing, a film, a home video
        // no title fits; samples are left out. Only what fits is ready, the rest says why.
        [TestMethod]
        public async Task ManualImport_FolderOfSeveralKinds_IsRecognisedFileByFile()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, new FakeUsenet());
            var movieId = await CreateWantedMovieAsync(host);
            using var created = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works", new CreateWorkDataV1(MediaType.Series, "Example Show", 2019));
            var showId = (await created.Content.ReadFromJsonAsync<WorkDetailsV1>())!.Id;
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "WorkUnits" ("WorkId", "WorkUnitTypeId", "Number") VALUES ({showId}, 1, 1);
                INSERT INTO "WorkUnits" ("WorkId", "ParentWorkUnitId", "WorkUnitTypeId", "Number", "IsMonitored")
                SELECT {showId}, season."Id", 2, episode."Number", TRUE
                FROM (VALUES (1), (2), (3)) AS episode ("Number") CROSS JOIN "WorkUnits" AS season
                WHERE season."WorkId" = {showId} AND season."WorkUnitTypeId" = 1;
                INSERT INTO "WantedItems" ("Id", "WorkId") VALUES (700, {showId});
                """);
            var folder = Path.Combine(storage.Path, "1", "Incoming", "Mixed");
            Directory.CreateDirectory(Path.Combine(folder, "Example.Show.S01.1080p.WEB-DL-GRP"));
            File.WriteAllBytes(Path.Combine(folder, "Example.Show.S01E02.1080p.WEB-DL.H264-GRP.mkv"), new byte[4096]);
            File.WriteAllBytes(Path.Combine(folder, "Example.Show.S01.1080p.WEB-DL-GRP", "episode.mkv"), new byte[4096]);
            File.WriteAllBytes(Path.Combine(folder, Feature + ".mkv"), new byte[4096]);
            File.WriteAllBytes(Path.Combine(folder, "Holiday.at.the.lake.mkv"), new byte[4096]);
            File.WriteAllBytes(Path.Combine(folder, "Example.Show.S01E02.sample.mkv"), new byte[64]);

            using var read = await host.SendAsync(HttpMethod.Post, ManualImport + "/files", new ReadManualImportDataV1(1, "Incoming/Mixed"));
            Assert.AreEqual(HttpStatusCode.OK, read.StatusCode, await read.Content.ReadAsStringAsync());
            var files = (await read.Content.ReadFromJsonAsync<ManualImportFolderV1>())!.Files.ToDictionary(file => file.Path);
            Assert.HasCount(4, files, string.Join(", ", files.Keys));

            var episode = files["Example.Show.S01E02.1080p.WEB-DL.H264-GRP.mkv"];
            Assert.AreEqual((700L, MediaType.Series, 1, 2, (string?)null), (episode.WantedItemId, episode.MediaTypeId, episode.Season, episode.Episode, episode.ProblemKey));
            var unnamed = files["Example.Show.S01.1080p.WEB-DL-GRP/episode.mkv"];
            Assert.AreEqual((700L, "episode_unknown"), (unnamed.WantedItemId, unnamed.ProblemKey));
            Assert.AreEqual((movieId, (string?)null), (files[Feature + ".mkv"].WantedItemId, files[Feature + ".mkv"].ProblemKey));
            var unknown = files["Holiday.at.the.lake.mkv"];
            Assert.AreEqual(((long?)null, "work_unknown"), (unknown.WantedItemId, unknown.ProblemKey));

            // Nothing was touched by reading.
            Assert.AreEqual(5, Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Count());
        }

        // A move that fails leaves its source as it was: the library is gone, so nothing is placed and the file stays where it lay.
        [TestMethod]
        public async Task ManualImport_FailedMove_LeavesTheSourceIntact()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, new FakeUsenet());
            var wantedId = await CreateWantedMovieAsync(host);
            var folder = Path.Combine(storage.Path, "1", "Incoming");
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, Feature + ".mkv"), new byte[4096]);
            Directory.Delete(Path.Combine(storage.Path, "1", "Movies"));

            using var imported = await host.SendAsync(HttpMethod.Post, ManualImport + "/import",
                new RunManualImportDataV1(1, "Incoming", new BaseDataList<ManualImportChoiceV1>([new ManualImportChoiceV1(Feature + ".mkv", true, null, null, wantedId)])));
            Assert.AreEqual(HttpStatusCode.ServiceUnavailable, imported.StatusCode, await imported.Content.ReadAsStringAsync());
            StringAssert.Contains(await imported.Content.ReadAsStringAsync(), "import_library_unavailable");
            Assert.AreEqual(4096, new FileInfo(Path.Combine(folder, Feature + ".mkv")).Length);
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"StoredFiles\""));
        }

        // A file of a folder must name its title: without one nothing is placed.
        [TestMethod]
        public async Task ManualImport_FileWithoutItsTitle_IsRefused()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, new FakeUsenet());
            await CreateWantedMovieAsync(host);
            var folder = Path.Combine(storage.Path, "1", "Incoming");
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, Feature + ".mkv"), new byte[4096]);

            using var imported = await host.SendAsync(HttpMethod.Post, ManualImport + "/import",
                new RunManualImportDataV1(1, "Incoming", new BaseDataList<ManualImportChoiceV1>([new ManualImportChoiceV1(Feature + ".mkv", true, null, null)])));
            Assert.AreEqual(HttpStatusCode.BadRequest, imported.StatusCode);
            Assert.IsTrue(File.Exists(Path.Combine(folder, Feature + ".mkv")));
        }

        // The management page reads a film with its file graded against the profile.
        [TestMethod]
        public async Task WorkManagement_ShowsAFilmWithItsFile()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, new FakeUsenet());
            var wantedId = await CreateWantedMovieAsync(host);
            var folder = Path.Combine(storage.Path, "1", "Incoming");
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, Feature + ".mkv"), new byte[4096]);
            using var imported = await host.SendAsync(HttpMethod.Post, ManualImport + "/import",
                new RunManualImportDataV1(1, "Incoming", new BaseDataList<ManualImportChoiceV1>([new ManualImportChoiceV1(Feature + ".mkv", true, null, null, wantedId)])));
            Assert.AreEqual(HttpStatusCode.OK, imported.StatusCode, await imported.Content.ReadAsStringAsync());
            var workId = (long)(await host.ScalarAsync("SELECT \"WorkId\" FROM \"WantedItems\" WHERE \"Id\" = " + wantedId))!;

            using var read = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/works/" + workId + "/management");
            Assert.AreEqual(HttpStatusCode.OK, read.StatusCode, await read.Content.ReadAsStringAsync());
            var page = (await read.Content.ReadFromJsonAsync<WorkManagementV1>())!;
            Assert.AreEqual(wantedId, page.WantedItemId);
            Assert.AreEqual("Example Movie", page.CanonicalTitle);
            Assert.AreEqual(0, page.Units.Count);
            var file = page.Files.Single();
            Assert.AreEqual(0, file.WorkUnitIds.Length);
            Assert.AreEqual(4096L, file.SizeBytes);
            Assert.AreEqual("WEBDL-1080p", file.QualityKey);
            Assert.AreNotEqual(FileQualityGrade.Unknown, file.FileQualityGradeId);
            Assert.AreEqual(4096L, page.OnDiskBytes);
        }

        // An administrator deletes a file at once: it leaves the disk and the library, the film is searched again, and a unit is only switched off when the setting says so.
        [TestMethod]
        public async Task DeleteLibraryFiles_RemovesTheFile_AndSearchesTheTargetAgain()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, new FakeUsenet());
            var wantedId = await CreateWantedMovieAsync(host);
            var folder = Path.Combine(storage.Path, "1", "Incoming");
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, Feature + ".mkv"), new byte[4096]);
            using var imported = await host.SendAsync(HttpMethod.Post, ManualImport + "/import",
                new RunManualImportDataV1(1, "Incoming", new BaseDataList<ManualImportChoiceV1>([new ManualImportChoiceV1(Feature + ".mkv", true, null, null, wantedId)])));
            Assert.AreEqual(HttpStatusCode.OK, imported.StatusCode, await imported.Content.ReadAsStringAsync());
            var fileId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"StoredFiles\" WHERE \"MediaAssetId\" IS NOT NULL"))!;
            var path = Directory.EnumerateFiles(Path.Combine(storage.Path, "1"), "*.mkv", SearchOption.AllDirectories).Single(file => !file.Contains("Incoming", StringComparison.Ordinal));
            await host.Fixture.RunSqlAsync("UPDATE \"WantedItems\" SET \"NextSearchAt\" = now() + interval '30 days'");

            using var deleted = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/library/files/deletion", new DeleteLibraryFilesDataV1([fileId]));
            Assert.AreEqual(HttpStatusCode.OK, deleted.StatusCode, await deleted.Content.ReadAsStringAsync());
            var result = (await deleted.Content.ReadFromJsonAsync<DeleteLibraryFilesResultV1>())!;
            Assert.AreEqual(1, result.DeletedCount);
            Assert.AreEqual(0, result.KeptCount);
            Assert.IsFalse(File.Exists(path), "The file is still on disk.");
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"StoredFiles\" WHERE \"Id\" = " + fileId));
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"MediaAssets\""));
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"NextSearchAt\" <= now() FROM \"WantedItems\" WHERE \"Id\" = " + wantedId));
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"ActivityEvents\" WHERE \"ActivityEventTypeId\" = " + (byte)ActivityEventType.FileDeleted + " AND \"Path\" IS NOT NULL"));

            // A file already gone is refused nowhere: its record just leaves.
            using var again = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/library/files/deletion", new DeleteLibraryFilesDataV1([fileId]));
            Assert.AreEqual(0, (await again.Content.ReadFromJsonAsync<DeleteLibraryFilesResultV1>())!.DeletedCount);
        }

        // The quality and the audio language of files are overridden by hand, only with what the title's type knows; what stays empty is not changed.
        [TestMethod]
        public async Task UpdateLibraryFileFacts_OverridesQualityAndAudioLanguage()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, new FakeUsenet());
            var wantedId = await CreateWantedMovieAsync(host);
            var folder = Path.Combine(storage.Path, "1", "Incoming");
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, Feature + ".mkv"), new byte[4096]);
            using var imported = await host.SendAsync(HttpMethod.Post, ManualImport + "/import",
                new RunManualImportDataV1(1, "Incoming", new BaseDataList<ManualImportChoiceV1>([new ManualImportChoiceV1(Feature + ".mkv", true, null, null, wantedId)])));
            Assert.AreEqual(HttpStatusCode.OK, imported.StatusCode, await imported.Content.ReadAsStringAsync());
            var fileId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"StoredFiles\" WHERE \"MediaAssetId\" IS NOT NULL"))!;
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "MediaTracks" ("StoredFileId", "StreamIndex", "MediaTrackTypeId", "Language", "IsDefault", "IsForced")
                VALUES ({fileId}, 0, 1, NULL, TRUE, FALSE), ({fileId}, 1, 2, 'jpn', TRUE, FALSE), ({fileId}, 2, 2, 'eng', FALSE, FALSE), ({fileId}, 3, 3, 'eng', FALSE, FALSE);
                """);

            using var invalid = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/library/files/facts", new UpdateLibraryFileFactsDataV1([fileId], "FLAC"));
            Assert.AreEqual(HttpStatusCode.BadRequest, invalid.StatusCode);
            using var nothing = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/library/files/facts", new UpdateLibraryFileFactsDataV1([fileId]));
            Assert.AreEqual(HttpStatusCode.BadRequest, nothing.StatusCode);
            using var unknown = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/library/files/facts", new UpdateLibraryFileFactsDataV1([fileId], null, "xxx"));
            Assert.AreEqual(HttpStatusCode.BadRequest, unknown.StatusCode);

            using var changed = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/library/files/facts", new UpdateLibraryFileFactsDataV1([fileId], "HDTV-720p", "ger"));
            Assert.AreEqual(HttpStatusCode.OK, changed.StatusCode, await changed.Content.ReadAsStringAsync());
            Assert.AreEqual(1, (await changed.Content.ReadFromJsonAsync<UpdateLibraryFileFactsResultV1>())!.UpdatedCount);
            Assert.AreEqual("HDTV-720p", await host.ScalarAsync("SELECT \"QualityKey\" FROM \"StoredFiles\" WHERE \"Id\" = " + fileId));
            Assert.AreEqual(2L, await host.ScalarAsync("SELECT count(*) FROM \"MediaTracks\" WHERE \"StoredFileId\" = " + fileId + " AND \"MediaTrackTypeId\" = 2 AND \"Language\" = 'ger'"));
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"MediaTracks\" WHERE \"StoredFileId\" = " + fileId + " AND \"MediaTrackTypeId\" = 3 AND \"Language\" = 'eng'"));

            // The page offers each audio track of a file for a language of its own.
            var workId = (long)(await host.ScalarAsync("SELECT \"WorkId\" FROM \"WantedItems\" WHERE \"Id\" = " + wantedId))!;
            using var read = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/works/" + workId + "/management");
            var page = (await read.Content.ReadFromJsonAsync<WorkManagementV1>())!;
            CollectionAssert.AreEqual(new[] { 1, 2 }, page.Files.Single().AudioTracks.Select(track => track.StreamIndex).ToArray());

            // One audio track of one file gets a language of its own; several files cannot be told apart by track.
            using var track = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/library/files/facts", new UpdateLibraryFileFactsDataV1([fileId], null, null, "[{\"StreamIndex\":1,\"Language\":\"jpn\"}]"));
            Assert.AreEqual(HttpStatusCode.OK, track.StatusCode, await track.Content.ReadAsStringAsync());
            Assert.AreEqual("jpn", await host.ScalarAsync("SELECT \"Language\" FROM \"MediaTracks\" WHERE \"StoredFileId\" = " + fileId + " AND \"StreamIndex\" = 1"));
            Assert.AreEqual("ger", await host.ScalarAsync("SELECT \"Language\" FROM \"MediaTracks\" WHERE \"StoredFileId\" = " + fileId + " AND \"StreamIndex\" = 2"));
            using var many = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/library/files/facts", new UpdateLibraryFileFactsDataV1([fileId, fileId + 1], null, null, "[{\"StreamIndex\":1,\"Language\":\"jpn\"}]"));
            Assert.AreEqual(HttpStatusCode.BadRequest, many.StatusCode);
            using var wrong = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/library/files/facts", new UpdateLibraryFileFactsDataV1([fileId], null, null, "[{\"StreamIndex\":1,\"Language\":\"xxx\"}]"));
            Assert.AreEqual(HttpStatusCode.BadRequest, wrong.StatusCode);

            // Only the quality: the languages stay.
            using var quality = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/library/files/facts", new UpdateLibraryFileFactsDataV1([fileId], "Bluray-1080p"));
            Assert.AreEqual(HttpStatusCode.OK, quality.StatusCode, await quality.Content.ReadAsStringAsync());
            Assert.AreEqual("Bluray-1080p", await host.ScalarAsync("SELECT \"QualityKey\" FROM \"StoredFiles\" WHERE \"Id\" = " + fileId));
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"MediaTracks\" WHERE \"StoredFileId\" = " + fileId + " AND \"Language\" = 'ger'"));
        }

        // Deleting a title takes its requests, targets and files, the history keeps its texts, and an exclusion refuses a request until it is removed.
        [TestMethod]
        public async Task DeleteWork_RemovesTheTitle_WithItsFiles_AndAnExclusionRefusesRequests()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, new FakeUsenet());
            var wantedId = await CreateWantedMovieAsync(host);
            var folder = Path.Combine(storage.Path, "1", "Incoming");
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, Feature + ".mkv"), new byte[4096]);
            using var imported = await host.SendAsync(HttpMethod.Post, ManualImport + "/import",
                new RunManualImportDataV1(1, "Incoming", new BaseDataList<ManualImportChoiceV1>([new ManualImportChoiceV1(Feature + ".mkv", true, null, null, wantedId)])));
            Assert.AreEqual(HttpStatusCode.OK, imported.StatusCode, await imported.Content.ReadAsStringAsync());
            var workId = (long)(await host.ScalarAsync("SELECT \"WorkId\" FROM \"WantedItems\" WHERE \"Id\" = " + wantedId))!;
            var path = Directory.EnumerateFiles(Path.Combine(storage.Path, "1"), "*.mkv", SearchOption.AllDirectories).Single(file => !file.Contains("Incoming", StringComparison.Ordinal));
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") VALUES ({workId}, 'tmdb_movie', '4242');
                INSERT INTO "AcquisitionRequests" ("WorkId", "RequestedByAccountId", "UiLocaleId")
                SELECT {workId}, (SELECT min("Id") FROM "Accounts"), (SELECT min("Id") FROM "UiLocales");
                """);

            using var deleted = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works/" + workId + "/deletion", new DeleteWorkDataV1(true, true));
            Assert.AreEqual(HttpStatusCode.OK, deleted.StatusCode, await deleted.Content.ReadAsStringAsync());
            Assert.IsFalse(File.Exists(path), "The file is still on disk.");
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"Works\""));
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"StoredFiles\" WHERE \"MediaAssetId\" IS NOT NULL"));
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"WantedItems\""));
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"AcquisitionRequests\""));
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"ActivityEvents\" WHERE \"ActivityEventTypeId\" = " + (byte)ActivityEventType.WorkDeleted + " AND \"WorkTitle\" = 'Example Movie' AND \"WorkId\" IS NULL"));

            using var listed = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/works/exclusions");
            var exclusions = (await listed.Content.ReadFromJsonAsync<PageResult<WorkExclusionV1>>())!;
            Assert.AreEqual("Example Movie", exclusions.Items.Single().Title);

            // A request through the same provider identity is refused before anything is imported.
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "Works" ("MediaTypeId", "CanonicalTitle", "ReleaseYear", "CatalogNamespace") VALUES (1, 'Example Movie', 2020, 'tmdb_movie');
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") SELECT "Id", 'tmdb_movie', '4242' FROM "Works";
                """);
            var catalogWorkId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"Works\""))!;
            using var refused = await host.SendAsync(HttpMethod.Post, "/api/v1/works/" + catalogWorkId + "/requests", new CreateRequestDataV1(1));
            Assert.AreEqual(HttpStatusCode.BadRequest, refused.StatusCode, await refused.Content.ReadAsStringAsync());
            StringAssert.Contains(await refused.Content.ReadAsStringAsync(), "excluded");

            using var removed = await host.SendAsync(HttpMethod.Delete, "/api/v1/admin/works/exclusions/" + exclusions.Items.Single().Id);
            Assert.AreEqual(HttpStatusCode.OK, removed.StatusCode, await removed.Content.ReadAsStringAsync());
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"WorkExclusionIdentities\""));
        }

        // A title whose file stays is refused before its running download is touched, alone and through the bulk delete.
        [TestMethod]
        public async Task DeleteWork_WhoseFileStays_LeavesItsDownloadAlone()
        {
            if (OperatingSystem.IsWindows()) return;
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet);
            var wantedId = await CreateWantedMovieAsync(host);
            await RunAsync<SearchDueWantedV1>(host);
            var workId = (long)(await host.ScalarAsync("SELECT \"WorkId\" FROM \"WantedItems\" WHERE \"Id\" = " + wantedId))!;
            var folder = Path.Combine(storage.Path, "1", "Movies", "Kept");
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, "a.mkv"), new byte[10]);
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "WorkEditions" ("Id", "WorkId") VALUES (900, {workId});
                INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (900, {workId}, 900);
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId") VALUES (900, {workId}, 900, 1);
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "MediaAssetId", "LastSeenAt")
                SELECT "Id", 'Kept/a.mkv', 10, now(), 900, now() FROM "LibraryRoots" WHERE "RelativePath" = 'Movies';
                """);
            const string Active = "SELECT count(*) FROM \"Operations\" WHERE \"OperationTypeId\" = 2 AND \"OperationStatusTypeId\" IN (1, 2)";
            Assert.AreEqual(1L, await host.ScalarAsync(Active));

            File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            try
            {
                using var deleted = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works/" + workId + "/deletion", new DeleteWorkDataV1(true, false));
                Assert.AreEqual(HttpStatusCode.BadRequest, deleted.StatusCode, await deleted.Content.ReadAsStringAsync());
                StringAssert.Contains(await deleted.Content.ReadAsStringAsync(), "files_stay");
                using var bulk = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works/bulk/deletion", new DeleteWorksDataV1([workId], true, false));
                StringAssert.Contains(await bulk.Content.ReadAsStringAsync(), "files_stay");
            }
            finally
            {
                File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }

            Assert.AreEqual(1L, await host.ScalarAsync(Active), "The download was thrown away.");
            Assert.IsFalse(usenet.Commands.Any(command => command.Contains("delete", StringComparison.Ordinal)), "SABnzbd was told to remove the job.");
        }

        [TestMethod]
        public async Task DeleteWork_WithoutFiles_LeavesThemOnDisk_AndWithoutExclusion_AddsNone()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, new FakeUsenet());
            var wantedId = await CreateWantedMovieAsync(host);
            var folder = Path.Combine(storage.Path, "1", "Incoming");
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, Feature + ".mkv"), new byte[4096]);
            using var imported = await host.SendAsync(HttpMethod.Post, ManualImport + "/import",
                new RunManualImportDataV1(1, "Incoming", new BaseDataList<ManualImportChoiceV1>([new ManualImportChoiceV1(Feature + ".mkv", true, null, null, wantedId)])));
            Assert.AreEqual(HttpStatusCode.OK, imported.StatusCode, await imported.Content.ReadAsStringAsync());
            var workId = (long)(await host.ScalarAsync("SELECT \"WorkId\" FROM \"WantedItems\" WHERE \"Id\" = " + wantedId))!;
            var path = Directory.EnumerateFiles(Path.Combine(storage.Path, "1"), "*.mkv", SearchOption.AllDirectories).Single(file => !file.Contains("Incoming", StringComparison.Ordinal));
            await host.Fixture.RunSqlAsync($"INSERT INTO \"WorkExternalIdentities\" (\"WorkId\", \"Namespace\", \"Value\") VALUES ({workId}, 'tmdb_movie', '4242');");

            using var deleted = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works/" + workId + "/deletion", new DeleteWorkDataV1(false, false));
            Assert.AreEqual(HttpStatusCode.OK, deleted.StatusCode, await deleted.Content.ReadAsStringAsync());
            Assert.IsTrue(File.Exists(path), "The file was deleted although it was not asked for.");
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"Works\""));
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"StoredFiles\" WHERE \"MediaAssetId\" IS NULL AND \"RelativePath\" LIKE '%.mkv'"));
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"WorkExclusions\""));
        }

        [TestMethod]
        public async Task DeleteLibraryFiles_SwitchesTheEpisodeOff_OnlyWhenTheSettingSaysSo()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, new FakeUsenet());
            using var created = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works", new CreateWorkDataV1(MediaType.Series, "Show"));
            var workId = (await created.Content.ReadFromJsonAsync<WorkDetailsV1>())!.Id;
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "WorkUnits" ("WorkId", "WorkUnitTypeId", "Number") VALUES ({workId}, 1, 1);
                INSERT INTO "WorkUnits" ("WorkId", "ParentWorkUnitId", "WorkUnitTypeId", "Number", "IsMonitored")
                SELECT {workId}, season."Id", 2, episode."Number", TRUE
                FROM (VALUES (1), (2)) AS episode ("Number") CROSS JOIN "WorkUnits" AS season
                WHERE season."WorkId" = {workId} AND season."WorkUnitTypeId" = 1;
                INSERT INTO "WorkEditions" ("Id", "WorkId") VALUES (900, {workId});
                INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (900, {workId}, 900);
                INSERT INTO "MediaAssets" ("WorkId", "WorkVersionId", "WorkUnitId", "MediaAssetTypeId")
                SELECT {workId}, 900, unit."Id", 1 FROM "WorkUnits" AS unit WHERE unit."WorkUnitTypeId" = 2;
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "MediaAssetId", "LastSeenAt", "MissingSince")
                SELECT (SELECT "Id" FROM "LibraryRoots" WHERE "RelativePath" = 'Movies'), 'Show/E' || unit."Number" || '.mkv', 10, now(), asset."Id", now(), now()
                FROM "MediaAssets" AS asset JOIN "WorkUnits" AS unit ON unit."Id" = asset."WorkUnitId";
                """);
            var files = (await host.ScalarAsync("SELECT array_agg(\"Id\" ORDER BY \"Id\") FROM \"StoredFiles\""))!;
            var ids = ((long[])files);

            // Off by default: the episode stays monitored and is searched again.
            using var first = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/library/files/deletion", new DeleteLibraryFilesDataV1([ids[0]]));
            Assert.AreEqual(HttpStatusCode.OK, first.StatusCode, await first.Content.ReadAsStringAsync());
            Assert.AreEqual(2L, await host.ScalarAsync("SELECT count(*) FROM \"WorkUnits\" WHERE \"WorkUnitTypeId\" = 2 AND \"IsMonitored\""));

            await host.Fixture.RunSqlAsync("UPDATE \"InstanceSettings\" SET \"UnmonitorsDeletedUnits\" = TRUE");
            using var second = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/library/files/deletion", new DeleteLibraryFilesDataV1([ids[1]]));
            Assert.AreEqual(HttpStatusCode.OK, second.StatusCode, await second.Content.ReadAsStringAsync());
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"WorkUnits\" WHERE \"WorkUnitTypeId\" = 2 AND \"IsMonitored\""));
        }

        // The delete of an episode and of a season: all their files go, the units stay in the Work but are not monitored any more, and another season is not touched.
        [TestMethod]
        public async Task DeleteWorkUnitFiles_AnEpisodeAndASeason_RemoveTheirFilesAndSwitchThemOff()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, new FakeUsenet(), razor: true);
            using var created = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works", new CreateWorkDataV1(MediaType.Series, "Show"));
            var workId = (await created.Content.ReadFromJsonAsync<WorkDetailsV1>())!.Id;
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "WorkUnits" ("WorkId", "WorkUnitTypeId", "Number") VALUES ({workId}, 1, 1), ({workId}, 1, 2);
                INSERT INTO "WorkUnits" ("WorkId", "ParentWorkUnitId", "WorkUnitTypeId", "Number", "IsMonitored")
                SELECT {workId}, season."Id", 2, episode."Number", TRUE
                FROM (VALUES (1), (2)) AS episode ("Number") CROSS JOIN "WorkUnits" AS season
                WHERE season."WorkId" = {workId} AND season."WorkUnitTypeId" = 1;
                INSERT INTO "WorkEditions" ("Id", "WorkId") VALUES (900, {workId});
                INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (900, {workId}, 900);
                INSERT INTO "MediaAssets" ("WorkId", "WorkVersionId", "WorkUnitId", "MediaAssetTypeId")
                SELECT {workId}, 900, unit."Id", 1 FROM "WorkUnits" AS unit WHERE unit."WorkUnitTypeId" = 2;
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "MediaAssetId", "LastSeenAt")
                SELECT (SELECT "Id" FROM "LibraryRoots" WHERE "RelativePath" = 'Movies'), 'Show/S' || season."Number"::integer || 'E' || unit."Number"::integer || file.suffix || '.mkv', 10, now(), asset."Id", now()
                FROM "MediaAssets" AS asset
                    JOIN "WorkUnits" AS unit ON unit."Id" = asset."WorkUnitId"
                    JOIN "WorkUnits" AS season ON season."Id" = unit."ParentWorkUnitId"
                    CROSS JOIN (VALUES (''), ('-alt')) AS file (suffix)
                WHERE NOT (season."Number" = 2 AND file.suffix = '-alt');
                """);
            var mount = await host.ScalarAsync("SELECT \"StorageMountId\" FROM \"LibraryRoots\" WHERE \"RelativePath\" = 'Movies'");
            string DiskPath(string name) => Path.Combine(storage.Path, Convert.ToString(mount, System.Globalization.CultureInfo.InvariantCulture)!, "Movies", "Show", name);
            string[] names = ["S1E1.mkv", "S1E1-alt.mkv", "S1E2.mkv", "S1E2-alt.mkv", "S2E1.mkv", "S2E2.mkv"];
            Directory.CreateDirectory(Path.GetDirectoryName(DiskPath("x"))!);
            foreach (var name in names) await File.WriteAllTextAsync(DiskPath(name), "x");
            async Task<long> UnitAsync(int season, int episode) => (long)(await host.ScalarAsync($"SELECT unit.\"Id\" FROM \"WorkUnits\" AS unit JOIN \"WorkUnits\" AS parent ON parent.\"Id\" = unit.\"ParentWorkUnitId\" WHERE parent.\"WorkId\" = {workId} AND parent.\"Number\" = {season} AND unit.\"Number\" = {episode}"))!;
            async Task<long> SeasonAsync(int number) => (long)(await host.ScalarAsync($"SELECT \"Id\" FROM \"WorkUnits\" WHERE \"WorkId\" = {workId} AND \"WorkUnitTypeId\" = 1 AND \"Number\" = {number}"))!;
            async Task<DeleteLibraryFilesResultV1> DeleteAsync(long unitId)
            {
                using var response = await host.SendAsync(HttpMethod.Post, $"/api/v1/admin/works/{workId}/units/{unitId}/files/deletion");
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
                return (await response.Content.ReadFromJsonAsync<DeleteLibraryFilesResultV1>())!;
            }

            // The page asks first: one dialog and a button for each episode and season with files, no form of their own.
            using var page = await host.SendAsync(HttpMethod.Get, "/Admin/Works/" + workId);
            var html = await page.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, page.StatusCode, html);
            StringAssert.Contains(html, "id=\"work-unit-delete\"");
            StringAssert.Contains(html, "data-delete-kind=\"season\"");
            StringAssert.Contains(html, "data-delete-kind=\"unit\"");
            Assert.AreEqual(1, System.Text.RegularExpressions.Regex.Matches(html, "id=\"work-unit-delete\"").Count);

            await host.Fixture.RunSqlAsync($"INSERT INTO \"WantedItems\" (\"Id\", \"WorkId\") VALUES (600, {workId});");

            // An episode with two versions: both go and only that episode is not monitored; the episode itself stays.
            var first = await UnitAsync(1, 1);
            var result = await DeleteAsync(first);
            Assert.AreEqual(2, result.DeletedCount);
            Assert.AreEqual(0, result.KeptCount);
            Assert.IsFalse(File.Exists(DiskPath("S1E1.mkv")) || File.Exists(DiskPath("S1E1-alt.mkv")), "The files of the episode are still there.");
            Assert.IsTrue(File.Exists(DiskPath("S1E2.mkv")), "The file of another episode went.");
            Assert.AreEqual(false, await host.ScalarAsync($"SELECT \"IsMonitored\" FROM \"WorkUnits\" WHERE \"Id\" = {first}"));
            Assert.AreEqual(true, await host.ScalarAsync($"SELECT \"IsMonitored\" FROM \"WorkUnits\" WHERE \"Id\" = {await UnitAsync(1, 2)}"));

            // A season takes the files of all its episodes and switches every episode of it off, also the one that had no file.
            var season = await SeasonAsync(1);
            var seasonResult = await DeleteAsync(season);
            Assert.AreEqual(2, seasonResult.DeletedCount);
            Assert.IsFalse(File.Exists(DiskPath("S1E2.mkv")) || File.Exists(DiskPath("S1E2-alt.mkv")));
            Assert.AreEqual(0L, await host.ScalarAsync($"SELECT count(*) FROM \"WorkUnits\" WHERE \"ParentWorkUnitId\" = {season} AND \"IsMonitored\""));
            Assert.AreEqual(2L, await host.ScalarAsync($"SELECT count(*) FROM \"WorkUnits\" WHERE \"ParentWorkUnitId\" = {season}"), "The episodes stay in the Work.");
            Assert.IsTrue(File.Exists(DiskPath("S2E1.mkv")), "The file of another season went.");
            Assert.AreEqual(true, await host.ScalarAsync($"SELECT \"IsMonitored\" FROM \"WorkUnits\" WHERE \"Id\" = {await UnitAsync(2, 1)}"));

            // Nothing left to delete changes nothing.
            var empty = await DeleteAsync(season);
            Assert.AreEqual(0, empty.DeletedCount);

            // The page's own handler, with the token of its one form, does the same for the other season and reports it as a hint.
            var other = await SeasonAsync(2);
            using var posted = await host.SendAsync(HttpMethod.Post, "/Admin/Works/" + workId + "?handler=DeleteUnitFiles&workUnitId=" + other,
                new Dictionary<string, string> { ["__RequestVerificationToken"] = LibraryTests.Token(html) });
            Assert.AreEqual(HttpStatusCode.Redirect, posted.StatusCode, await posted.Content.ReadAsStringAsync());
            Assert.IsFalse(File.Exists(DiskPath("S2E1.mkv")));
            Assert.AreEqual(0L, await host.ScalarAsync($"SELECT count(*) FROM \"WorkUnits\" WHERE \"WorkId\" = {workId} AND \"WorkUnitTypeId\" = 2 AND \"IsMonitored\""));

            // A unit of another Work is not reachable through this one.
            using var other2 = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works", new CreateWorkDataV1(MediaType.Series, "Other"));
            var otherWork = (await other2.Content.ReadFromJsonAsync<WorkDetailsV1>())!.Id;
            var foreign = (long)(await host.ScalarAsync($"INSERT INTO \"WorkUnits\" (\"WorkId\", \"WorkUnitTypeId\", \"Number\") VALUES ({otherWork}, 1, 1) RETURNING \"Id\""))!;
            using var refused = await host.SendAsync(HttpMethod.Post, $"/api/v1/admin/works/{workId}/units/{foreign}/files/deletion");
            Assert.AreEqual(HttpStatusCode.NotFound, refused.StatusCode);
        }

        // Episodes show as missing, unaired or not monitored, counted without the specials.
        [TestMethod]
        public async Task WorkManagement_ShowsTheStateOfEveryEpisode()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, new FakeUsenet());
            using var created = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works", new CreateWorkDataV1(MediaType.Series, "Show"));
            var workId = (await created.Content.ReadFromJsonAsync<WorkDetailsV1>())!.Id;
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "WorkUnits" ("WorkId", "WorkUnitTypeId", "Number") VALUES ({workId}, 1, 0), ({workId}, 1, 1);
                INSERT INTO "WorkUnits" ("WorkId", "ParentWorkUnitId", "WorkUnitTypeId", "Number", "ReleasedOn", "IsMonitored")
                SELECT {workId}, season."Id", 2, episode."Number", episode."ReleasedOn", episode."IsMonitored"
                FROM (VALUES (1, current_date - 10, TRUE), (2, current_date - 3, FALSE), (3, current_date + 5, TRUE), (4, NULL::date, TRUE)) AS episode ("Number", "ReleasedOn", "IsMonitored")
                    CROSS JOIN "WorkUnits" AS season
                WHERE season."WorkId" = {workId} AND season."WorkUnitTypeId" = 1 AND season."Number" = 1;
                """);

            using var read = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/works/" + workId + "/management");
            Assert.AreEqual(HttpStatusCode.OK, read.StatusCode, await read.Content.ReadAsStringAsync());
            var page = (await read.Content.ReadFromJsonAsync<WorkManagementV1>())!;
            Assert.IsNull(page.WantedItemId);
            Assert.AreEqual(1L, page.SeasonCount);
            Assert.AreEqual(4L, page.EpisodeCount);
            Assert.AreEqual(1L, page.MissingCount);
            Assert.AreEqual(2L, page.UnairedCount);

            // Newest season first, and in it the newest episode first.
            var episodes = page.Units.Where(unit => unit.WorkUnitTypeId == WorkUnitType.Episode).ToArray();
            CollectionAssert.AreEqual(new[] { 4m, 3m, 2m, 1m }, episodes.Select(unit => unit.Number).ToArray());
            CollectionAssert.AreEqual(new[] { WorkUnitStatus.Unaired, WorkUnitStatus.Unaired, WorkUnitStatus.NotMonitored, WorkUnitStatus.Missing }, episodes.Select(unit => unit.WorkUnitStatusId).ToArray());
            Assert.AreEqual(0, page.Files.Count);
        }

        // An anime counts its episodes across seasons and, where its seasons are mapped to AniList entries, within the entry; a manga's volumes are units like episodes.
        [TestMethod]
        public async Task WorkManagement_NumbersAnimeEpisodesTwoWays_AndCountsVolumes()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, new FakeUsenet());
            using var created = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works", new CreateWorkDataV1(MediaType.Series, "Anime", null, MediaSubtype.Anime));
            var anime = (await created.Content.ReadFromJsonAsync<WorkDetailsV1>())!.Id;
            using var manga = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works", new CreateWorkDataV1(MediaType.Book, "Manga", null, MediaSubtype.Manga));
            var mangaId = (await manga.Content.ReadFromJsonAsync<WorkDetailsV1>())!.Id;
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "WorkUnits" ("WorkId", "WorkUnitTypeId", "Number") VALUES ({anime}, 1, 0), ({anime}, 1, 1), ({anime}, 1, 2);
                INSERT INTO "WorkUnits" ("WorkId", "ParentWorkUnitId", "WorkUnitTypeId", "Number")
                SELECT {anime}, season."Id", 2, episode."Number" FROM "WorkUnits" AS season CROSS JOIN generate_series(1, 3) AS episode ("Number")
                WHERE season."WorkId" = {anime} AND season."WorkUnitTypeId" = 1;
                INSERT INTO "WorkUnitExternalIdentities" ("WorkUnitId", "Namespace", "Value", "EpisodeOffset")
                SELECT season."Id", 'anilist', 'entry' || offsets."Offset", offsets."Offset"
                FROM "WorkUnits" AS season CROSS JOIN (VALUES (0), (2)) AS offsets ("Offset") WHERE season."WorkId" = {anime} AND season."WorkUnitTypeId" = 1 AND season."Number" = 2;
                INSERT INTO "WorkUnits" ("WorkId", "WorkUnitTypeId", "Number", "ReleasedOn") VALUES ({mangaId}, 3, 1, current_date - 30), ({mangaId}, 3, 2, current_date + 30);
                """);

            using var read = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/works/" + anime + "/management");
            var page = (await read.Content.ReadFromJsonAsync<WorkManagementV1>())!;
            var numbers = page.Units.Where(unit => unit.WorkUnitTypeId == WorkUnitType.Episode).Select(unit => (unit.ParentWorkUnitId, unit.Number, unit.AbsoluteNumber, unit.AniListNumber)).ToArray();
            var secondSeason = page.Units.Single(unit => unit.WorkUnitTypeId == WorkUnitType.Season && unit.Number == 2).Id;
            var firstSeason = page.Units.Single(unit => unit.WorkUnitTypeId == WorkUnitType.Season && unit.Number == 1).Id;

            // The special has none; the second season goes on from the first, and its entries restart the count.
            Assert.IsNull(page.Units.Single(unit => unit.WorkUnitTypeId == WorkUnitType.Season && unit.Number == 0).AbsoluteNumber);
            CollectionAssert.AreEqual(new int?[] { 4, 5, 6 }, numbers.Where(item => item.ParentWorkUnitId == secondSeason).OrderBy(item => item.Number).Select(item => item.AbsoluteNumber).ToArray());
            CollectionAssert.AreEqual(new decimal?[] { 1, 2, 1 }, numbers.Where(item => item.ParentWorkUnitId == secondSeason).OrderBy(item => item.Number).Select(item => item.AniListNumber).ToArray());
            Assert.IsTrue(numbers.Where(item => item.ParentWorkUnitId == firstSeason).All(item => item.AniListNumber is null), "An unmapped season has no AniList numbers.");

            using var volumes = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/works/" + mangaId + "/management");
            var volumePage = (await volumes.Content.ReadFromJsonAsync<WorkManagementV1>())!;
            Assert.AreEqual(2, volumePage.Units.Count(unit => unit.WorkUnitTypeId == WorkUnitType.Volume));
            Assert.AreEqual(1L, volumePage.MissingCount);
            Assert.AreEqual(1L, volumePage.UnairedCount);

            // An album's tracks are units too.
            using var album = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works", new CreateWorkDataV1(MediaType.Music, "Album"));
            var albumId = (await album.Content.ReadFromJsonAsync<WorkDetailsV1>())!.Id;
            await host.Fixture.RunSqlAsync($"INSERT INTO \"WorkUnits\" (\"WorkId\", \"WorkUnitTypeId\", \"Number\") VALUES ({albumId}, 5, 1), ({albumId}, 5, 2), ({albumId}, 5, 3);");
            using var tracks = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/works/" + albumId + "/management");
            var trackPage = (await tracks.Content.ReadFromJsonAsync<WorkManagementV1>())!;
            Assert.AreEqual(3, trackPage.Units.Count(unit => unit.WorkUnitTypeId == WorkUnitType.Track));
            Assert.AreEqual(3L, trackPage.MissingCount);
        }

        // A book's files belong to its editions, a game's to its platforms, each platform with its own target and a ROM check by hash.
        [TestMethod]
        public async Task WorkPage_AGamesPlatformsAndChosenTags_AreReadInABoundedNumberOfServiceCalls()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, new FakeUsenet(), razor: true);
            using var game = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works", new CreateWorkDataV1(MediaType.Game, "Game"));
            var gameId = (await game.Content.ReadFromJsonAsync<WorkDetailsV1>())!.Id;

            // Three wanted platforms and more tags than the first page of choices holds; the title carries the last one.
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "GamePlatforms" ("Id", "Name") VALUES (700, 'Switch'), (701, 'PC'), (702, 'Wii');
                INSERT INTO "WorkPlatforms" ("WorkId", "GamePlatformId") SELECT {gameId}, "Id" FROM "GamePlatforms" WHERE "Id" BETWEEN 700 AND 702;
                INSERT INTO "WantedItems" ("WorkId", "GamePlatformId") SELECT {gameId}, "Id" FROM "GamePlatforms" WHERE "Id" BETWEEN 700 AND 702;
                INSERT INTO "Tags" ("Label") SELECT 'tag ' || lpad(n::text, 2, '0') FROM generate_series(1, 30) AS n;
                INSERT INTO "WorkTags" ("WorkId", "TagId") SELECT {gameId}, "Id" FROM "Tags" WHERE "Label" = 'tag 30';
                """);
            var targets = ((string)(await host.ScalarAsync("SELECT string_agg(\"Id\"::text, ',') FROM \"WantedItems\" WHERE \"WorkId\" = " + gameId))!).Split(',');

            // Each target has its edit dialog and the chosen tag is a choice; the targets come in one read, the missing tag in one more.
            var timings = host.Services.GetRequiredService<Jularr.Backend.Service.Core.ServiceTimings>();
            Dictionary<string, long> Calls() => timings.Read(1000).ToDictionary(timing => timing.Service, timing => timing.Count);
            var before = Calls();
            using var page = await host.SendAsync(HttpMethod.Get, "/Admin/Works/" + gameId);
            var html = await page.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, page.StatusCode, html);
            var calls = Calls().Select(call => (call.Key, Count: call.Value - before.GetValueOrDefault(call.Key))).Where(call => call.Count > 0).ToDictionary(call => call.Key, call => call.Count);
            var described = string.Join(", ", calls.Select(call => call.Key + " " + call.Value));
            foreach (var target in targets) StringAssert.Contains(html, "id=\"work-edit-" + target + "\"");
            var tagId = await host.ScalarAsync("SELECT \"Id\" FROM \"Tags\" WHERE \"Label\" = 'tag 30'");
            StringAssert.Contains(html, "name=\"TagIds\" value=\"" + tagId + "\" checked=\"checked\"><span>tag 30</span>");
            Assert.AreEqual(1, calls.GetValueOrDefault("Admin/ReadWantedItemsV1"), described);
            Assert.AreEqual(0, calls.GetValueOrDefault("Admin/ReadWantedItemV1"), described);
            Assert.AreEqual(0, calls.GetValueOrDefault("Admin/ReadAcquisitionTagV1"), described);
            Assert.AreEqual(2, calls.GetValueOrDefault("Admin/ReadAcquisitionTagsV1"), described);
            Assert.IsLessThanOrEqualTo(7, calls.Where(call => call.Key.StartsWith("Admin/", StringComparison.Ordinal) && !call.Key.EndsWith("SummaryV1", StringComparison.Ordinal)).Sum(call => call.Value), described);
        }

        [TestMethod]
        public async Task WorkManagement_GroupsABooksFilesByEdition_AndAGamesByPlatform()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, new FakeUsenet());
            using var book = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works", new CreateWorkDataV1(MediaType.Book, "Novel"));
            var bookId = (await book.Content.ReadFromJsonAsync<WorkDetailsV1>())!.Id;
            using var game = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works", new CreateWorkDataV1(MediaType.Game, "Game"));
            var gameId = (await game.Content.ReadFromJsonAsync<WorkDetailsV1>())!.Id;
            var hash = new string('a', 40);
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "WorkEditions" ("Id", "WorkId", "LanguageCode", "EditionFormatId") VALUES (800, {bookId}, 'en', 2), (801, {bookId}, 'de', 1), (802, {gameId}, NULL, NULL);
                INSERT INTO "WorkEditionExternalIdentities" ("WorkEditionId", "Namespace", "Value") VALUES (800, 'isbn', '9780000000001'), (800, 'isbn', '9780000000002');
                INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (800, {bookId}, 800), (900, {gameId}, 802);
                INSERT INTO "GamePlatforms" ("Id", "Name") VALUES (700, 'Switch'), (701, 'PC');
                INSERT INTO "WorkPlatforms" ("WorkId", "GamePlatformId") VALUES ({gameId}, 700), ({gameId}, 701);
                INSERT INTO "WantedItems" ("WorkId", "GamePlatformId", "IsPaused") VALUES ({gameId}, 700, TRUE);
                INSERT INTO "GameReleases" ("WorkVersionId", "GamePlatformId") VALUES (900, 700);
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId") VALUES (800, {bookId}, 800, 1), (900, {gameId}, 900, 1);
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "MediaAssetId", "LastSeenAt", "Sha1")
                SELECT (SELECT min("Id") FROM "LibraryRoots"), item."Path", 100, now(), item."Asset", now(), item."Sha1"
                FROM (VALUES ('Novel/Novel.epub', 800, NULL::text), ('Game/Game.nsp', 900, '{hash}')) AS item ("Path", "Asset", "Sha1");
                INSERT INTO "GameRomCatalogs" ("Id", "Name", "GamePlatformId", "ImportedAt") VALUES (50, 'Switch DAT', 700, now());
                INSERT INTO "GameRoms" ("Sha1", "GameRomCatalogId", "Name") VALUES ('{hash}', 50, 'Game');
                """);

            using var books = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/works/" + bookId + "/management");
            var bookPage = (await books.Content.ReadFromJsonAsync<WorkManagementV1>())!;
            CollectionAssert.AreEqual(new long[] { 800, 801 }, bookPage.Groups.Select(group => group.Id).ToArray());
            Assert.AreEqual("9780000000001, 9780000000002", bookPage.Groups[0].Isbn);
            Assert.AreEqual(EditionFormat.Ebook, bookPage.Groups[0].EditionFormatId);
            Assert.AreEqual(800L, bookPage.Files.Single().GroupId);
            Assert.AreEqual(false, bookPage.Groups[1].IsPaused);

            // An edition is switched off and on; the editions of another title are out of reach.
            using var off = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/works/" + bookId + "/editions/801", new UpdateWorkEditionDataV1(false));
            Assert.AreEqual(HttpStatusCode.OK, off.StatusCode, await off.Content.ReadAsStringAsync());
            Assert.AreEqual(false, await host.ScalarAsync("SELECT \"IsMonitored\" FROM \"WorkEditions\" WHERE \"Id\" = 801"));
            using var stranger = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/works/" + (bookId + 1) + "/editions/801", new UpdateWorkEditionDataV1(true));
            Assert.AreEqual(HttpStatusCode.NotFound, stranger.StatusCode);
            using var reread = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/works/" + bookId + "/management");
            Assert.AreEqual(true, (await reread.Content.ReadFromJsonAsync<WorkManagementV1>())!.Groups[1].IsPaused);
            Assert.IsNull(bookPage.Files.Single().IsRomVerified);

            // What the server translated of the book: a language, its coverage and size; an administrator clears one language.
            await host.Fixture.RunSqlAsync($"""
                UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" IN ('Reading', 'Translation');
                INSERT INTO "ReadingDocuments" ("Id", "StoredFileId", "SourceSizeBytes", "SourceModifiedAt", "ContentHash", "AnalyzerVersion", "ReadingFormatTypeId", "Structure", "TotalCharacters")
                SELECT 500, file."Id", 100, now(), decode(repeat('ab', 32), 'hex'), 1, 1, '[]', 0 FROM "StoredFiles" AS file WHERE file."RelativePath" = 'Novel/Novel.epub';
                INSERT INTO "ReadingResources" ("ReadingDocumentId", "Path", "MediaType", "Bytes")
                SELECT 500, item."Path", 'text/html', convert_to('0123456789', 'UTF8')
                FROM (VALUES (':section/00000'), (':section/00001'), (':section/00002'), (':section/00003'), (':localtranslation/v4/translategemma:4b/de/00000'), (':localtranslation/v4/translategemma:4b/de/00001')) AS item ("Path");
                """);
            using var translated = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/works/" + bookId + "/management");
            var translations = (await translated.Content.ReadFromJsonAsync<WorkManagementV1>())!.Translations.Single();
            Assert.AreEqual("de", translations.Language);
            Assert.AreEqual(50, translations.CoveragePercent);
            Assert.AreEqual(20L, translations.Bytes);
            Assert.AreEqual(800L, translations.WorkEditionId);
            CollectionAssert.AreEqual(new[] { "ollama:translategemma:4b" }, translations.Models);

            // Deleting every model's translation of the language is refused until it is confirmed; nothing goes before.
            using var unconfirmed = await host.SendAsync(HttpMethod.Delete, "/api/v1/admin/library/documents/500/translations/de", new DeleteTranslationDataV1(false));
            Assert.AreEqual(HttpStatusCode.BadRequest, unconfirmed.StatusCode);
            using var bare = await host.SendAsync(HttpMethod.Delete, "/api/v1/admin/library/documents/500/translations/de");
            Assert.AreNotEqual(HttpStatusCode.OK, bare.StatusCode);
            Assert.AreEqual(6L, await host.ScalarAsync("SELECT count(*) FROM \"ReadingResources\" WHERE \"ReadingDocumentId\" = 500"));
            using var cleared = await host.SendAsync(HttpMethod.Delete, "/api/v1/admin/library/documents/500/translations/de", new DeleteTranslationDataV1(true));
            Assert.AreEqual(HttpStatusCode.OK, cleared.StatusCode, await cleared.Content.ReadAsStringAsync());
            Assert.AreEqual(4L, await host.ScalarAsync("SELECT count(*) FROM \"ReadingResources\" WHERE \"ReadingDocumentId\" = 500"));
            using var again = await host.SendAsync(HttpMethod.Delete, "/api/v1/admin/library/documents/500/translations/de", new DeleteTranslationDataV1(true));
            Assert.AreEqual(HttpStatusCode.NotFound, again.StatusCode);

            using var games = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/works/" + gameId + "/management");
            var gamePage = (await games.Content.ReadFromJsonAsync<WorkManagementV1>())!;
            CollectionAssert.AreEqual(new long[] { 701, 700 }, gamePage.Groups.Select(group => group.Id).ToArray());
            Assert.IsNull(gamePage.Groups[0].WantedItemId, "PC is not wanted.");
            Assert.AreEqual(true, gamePage.Groups[1].IsPaused);
            Assert.AreEqual(700L, gamePage.Files.Single().GroupId);
            Assert.AreEqual(true, gamePage.Files.Single().IsRomVerified);
        }

        [TestMethod]
        public async Task ManualImport_RefusesWhatItCannotDo_AndTouchesNothing()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, new FakeUsenet());
            var wantedId = await CreateWantedMovieAsync(host);
            var folder = Path.Combine(storage.Path, "1", "Incoming");
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, Feature + ".mkv"), new byte[4096]);

            // A folder that is not there, and a file that is not in the folder.
            using var missing = await host.SendAsync(HttpMethod.Post, ManualImport + "/files", new ReadManualImportDataV1(1, "Nowhere"));
            Assert.AreEqual(HttpStatusCode.BadRequest, missing.StatusCode);
            using var unknown = await host.SendAsync(HttpMethod.Post, ManualImport + "/import",
                new RunManualImportDataV1(1, "Incoming", new BaseDataList<ManualImportChoiceV1>([new ManualImportChoiceV1("other.mkv", true, null, null, wantedId)])));
            Assert.AreEqual(HttpStatusCode.BadRequest, unknown.StatusCode);
            using var nothing = await host.SendAsync(HttpMethod.Post, ManualImport + "/import",
                new RunManualImportDataV1(1, "Incoming", new BaseDataList<ManualImportChoiceV1>([new ManualImportChoiceV1(Feature + ".mkv", false, null, null, wantedId)])));
            Assert.AreEqual(HttpStatusCode.BadRequest, nothing.StatusCode);

            // A storage that may not be written to is not moved from.
            await host.Fixture.RunSqlAsync("UPDATE \"StorageMounts\" SET \"IsReadOnly\" = TRUE");
            using var moved = await host.SendAsync(HttpMethod.Post, ManualImport + "/import",
                new RunManualImportDataV1(1, "Incoming", new BaseDataList<ManualImportChoiceV1>([new ManualImportChoiceV1(Feature + ".mkv", true, null, null, wantedId)])));
            Assert.AreEqual(HttpStatusCode.BadRequest, moved.StatusCode);
            Assert.IsTrue(File.Exists(Path.Combine(folder, Feature + ".mkv")));
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"StoredFiles\" WHERE \"MediaAssetId\" IS NOT NULL"));
        }

        // A folder of two films is sorted by hand: the names preview shows each file under the title and quality its owner chose, and the report says what became of each.
        [TestMethod]
        public async Task ManualImport_SortsFilesToTheirOwnTitles_WithTheQualityAPersonGave()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, new FakeUsenet());
            var wantedId = await CreateWantedMovieAsync(host);
            var otherId = await CreateWantedMovieAsync(host, "Other Movie", 2019, 501, 601);
            var folder = Path.Combine(storage.Path, "1", "Incoming");
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, Feature + ".mkv"), new byte[4096]);
            File.WriteAllBytes(Path.Combine(folder, "unknown-rip.mkv"), new byte[2048]);

            // The preview names the files as chosen: the second one under the other film, as a 720p Bluray.
            BaseDataList<ManualImportChoiceV1> choices = new([new ManualImportChoiceV1(Feature + ".mkv", true, null, null, wantedId), new ManualImportChoiceV1("unknown-rip.mkv", true, null, null, otherId, "Bluray-720p")]);
            using var preview = await host.SendAsync(HttpMethod.Post, ManualImport + "/names", new PreviewManualImportDataV1(choices));
            Assert.AreEqual(HttpStatusCode.OK, preview.StatusCode, await preview.Content.ReadAsStringAsync());
            var names = (await preview.Content.ReadFromJsonAsync<BaseDataList<ManualImportNameV1>>())!;
            Assert.AreEqual(wantedId, names.Single(name => name.Path == Feature + ".mkv").WantedItemId);
            var other = names.Single(name => name.Path == "unknown-rip.mkv");
            Assert.AreEqual("Other Movie", other.WorkTitle);
            StringAssert.StartsWith(other.TargetName!, "Other Movie (2019)");

            // A quality the film cannot have is refused before anything is placed.
            using var refused = await host.SendAsync(HttpMethod.Post, ManualImport + "/import", new RunManualImportDataV1(1, "Incoming",
                new BaseDataList<ManualImportChoiceV1>([new ManualImportChoiceV1(Feature + ".mkv", true, null, null, wantedId, "FLAC")])));
            Assert.AreEqual(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"StoredFiles\" WHERE \"MediaAssetId\" IS NOT NULL"));

            using var imported = await host.SendAsync(HttpMethod.Post, ManualImport + "/import", new RunManualImportDataV1(1, "Incoming", choices));
            Assert.AreEqual(HttpStatusCode.OK, imported.StatusCode, await imported.Content.ReadAsStringAsync());
            var result = (await imported.Content.ReadFromJsonAsync<ManualImportResultV1>())!;
            Assert.AreEqual(2, result.Imported);
            CollectionAssert.AreEquivalent(new[] { "Example Movie", "Other Movie" }, result.Files.Select(file => file.WorkTitle).ToArray());
            Assert.IsTrue(result.Files.All(file => file.FailureKey is null));
            Assert.AreEqual(2L, await host.ScalarAsync("SELECT count(*) FROM \"MediaAssets\""));
            Assert.AreEqual("Bluray-720p", await host.ScalarAsync("SELECT \"QualityKey\" FROM \"StoredFiles\" WHERE \"RelativePath\" LIKE 'Other Movie%'"));
            Assert.IsTrue(File.Exists(Path.Combine(storage.Path, "1", "Movies", other.TargetName!)));
        }

        [TestMethod]
        public async Task Movie_ManualSearchGrabMonitorAndImport_CompletesTheRequest()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet);
            var wantedId = await CreateWantedMovieAsync(host);

            // Keys are write-only and the test stores capabilities.
            using var list = await host.SendAsync(HttpMethod.Get, Connections);
            Assert.IsFalse((await list.Content.ReadAsStringAsync()).Contains(FakeUsenet.IndexerKey, StringComparison.Ordinal));
            using var tested = await host.SendAsync(HttpMethod.Post, Connections + "/1/test");
            var test = (await tested.Content.ReadFromJsonAsync<AcquisitionConnectionTestV1>())!;
            Assert.IsTrue(test.IsAvailable);
            CollectionAssert.Contains(test.SearchModes, "Movie");

            // Every candidate stays visible with its decision.
            using var searched = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/wanted/" + wantedId + "/search", new SearchWantedDataV1());
            Assert.AreEqual(HttpStatusCode.OK, searched.StatusCode, await searched.Content.ReadAsStringAsync());
            var candidates = (await searched.Content.ReadFromJsonAsync<BaseDataList<WantedReleaseCandidateV1>>())!.ToArray();
            Assert.AreEqual(Feature, candidates[0].Title);
            Assert.AreEqual(ReleaseDecisionType.Eligible, candidates[0].ReleaseDecisionTypeId);
            Assert.AreEqual("HigherQuality", candidates[0].ReasonCode);
            var wrong = candidates.Single(candidate => candidate.Title.StartsWith("Other.Movie", StringComparison.Ordinal));
            Assert.AreEqual(ReleaseDecisionType.Rejected, wrong.ReleaseDecisionTypeId);
            Assert.AreEqual("WrongTitle", wrong.ReasonCode);
            Assert.AreEqual("WrongYear", candidates.Single(candidate => candidate.Title.Contains("1999", StringComparison.Ordinal)).ReasonCode);

            // Rejected candidates are not grabbable, not even by a direct call.
            using var rejected = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/wanted/" + wantedId + "/grab", new GrabWantedReleaseDataV1(wrong.CandidateId));
            Assert.AreEqual(HttpStatusCode.BadRequest, rejected.StatusCode);
            Assert.AreEqual(0, usenet.Grabbed.Count);

            using var grabbed = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/wanted/" + wantedId + "/grab", new GrabWantedReleaseDataV1(candidates[0].CandidateId));
            Assert.AreEqual(HttpStatusCode.OK, grabbed.StatusCode, await grabbed.Content.ReadAsStringAsync());
            Assert.AreEqual("https://indexer.example.test/getnzb/feature", usenet.Grabbed.Single());
            Assert.AreEqual((short)4, await host.ScalarAsync("SELECT \"AcquisitionRequestStatusTypeId\" FROM \"AcquisitionRequests\""));
            using var repeated = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/wanted/" + wantedId + "/grab", new GrabWantedReleaseDataV1(candidates[1].CandidateId));
            Assert.AreEqual(HttpStatusCode.BadRequest, repeated.StatusCode);

            // Progress comes from the client queue.
            usenet.Queue = """{"queue":{"paused":false,"slots":[{"nzo_id":"SABnzbd_nzo_1","filename":"Example","percentage":"40","mb":"1024.0","mbleft":"614.4","timeleft":"0:12:30","status":"Downloading"}]}}""";
            await RunAsync<MonitorDownloadsV1>(host);
            var running = (await ReadActivityAsync(host, ActivityFilterType.All)).Single();
            Assert.AreEqual("SAB", running.ConnectionName);
            Assert.AreEqual(DownloadStateType.Downloading, running.DownloadStateTypeId);
            Assert.AreEqual(1024L * 1024 * 1024, running.SizeBytes);
            Assert.AreEqual(750, running.EtaSeconds);
            usenet.Queue = """{"queue":{"paused":true,"slots":[{"nzo_id":"SABnzbd_nzo_1","filename":"Example","percentage":"40","timeleft":"0:00:00","status":"Downloading"}]}}""";
            await RunAsync<MonitorDownloadsV1>(host);
            running = (await ReadActivityAsync(host, ActivityFilterType.All)).Single();
            Assert.AreEqual(DownloadStateType.Paused, running.DownloadStateTypeId);
            Assert.IsNull(running.EtaSeconds);
            Assert.AreEqual(1024L * 1024 * 1024, running.SizeBytes);
            using var wantedRead = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/wanted/" + wantedId);
            var wanted = (await wantedRead.Content.ReadFromJsonAsync<WantedDetailsV1>())!;
            Assert.IsTrue(wanted.IsDownloading);
            Assert.AreEqual(40, wanted.ProgressPercent);

            // The completed job is mapped, moved into the library and assigned.
            // SABnzbd may organize completed releases into separate category folders.
            var completed = Path.Combine(downloads.Path, "movies", Feature);
            Directory.CreateDirectory(completed);
            File.WriteAllText(Path.Combine(completed, Feature + ".mkv"), new string('x', 4096));
            File.WriteAllText(Path.Combine(completed, Feature + ".en.srt"), "subtitle");
            File.WriteAllText(Path.Combine(completed, "sample.mkv"), new string('x', 8192));
            usenet.Queue = FakeUsenet.EmptyQueue;

            // Unpacking is shown until the client reports completion.
            usenet.History = """{"history":{"slots":[{"nzo_id":"SABnzbd_nzo_1","name":"Example","status":"Extracting"}]}}""";
            await RunAsync<MonitorDownloadsV1>(host);
            Assert.AreEqual(DownloadStateType.Extracting, (await ReadActivityAsync(host, ActivityFilterType.All)).Single().DownloadStateTypeId);

            // A path outside the client mapping is never read.
            usenet.History = """{"history":{"slots":[{"nzo_id":"SABnzbd_nzo_1","name":"Example","status":"Completed","storage":"/elsewhere/../downloads/x"}]}}""";
            await RunAsync<MonitorDownloadsV1>(host);
            Assert.AreEqual((short)2, await host.ScalarAsync("SELECT \"OperationStatusTypeId\" FROM \"Operations\" WHERE \"OperationTypeId\" = 2"));
            var waiting = (await ReadActivityAsync(host, ActivityFilterType.All)).Single();
            Assert.AreEqual("import_path_unmapped", waiting.ReasonKey);
            Assert.AreEqual("Example Movie", waiting.WorkTitle);
            Assert.AreEqual(DownloadStateType.Completed, waiting.DownloadStateTypeId);
            Assert.IsNotNull(waiting.DownloadCompletedAt, "The downloader is finished even though its import needs help.");
            var downloadCompletedAt = waiting.DownloadCompletedAt;

            // An existing library file is kept; the import takes a free name.
            var library = Path.Combine(storage.Path, "1", "Movies", "Example Movie (2020)");
            Directory.CreateDirectory(library);
            File.WriteAllText(Path.Combine(library, "Example Movie (2020) [WEBDL-1080p].mkv"), "existing");

            // The film's worse earlier release, already played, is replaced: in simple mode it waits in the library's recycle folder.
            File.WriteAllText(Path.Combine(library, "Example Movie (2020) [DVD].mkv"), "earlier");
            await host.Fixture.RunSqlAsync("""
                UPDATE "InstanceSettings" SET "RecycleModeId" = 2;
                INSERT INTO "WorkEditions" ("Id", "WorkId") SELECT 900, "Id" FROM "Works";
                INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") SELECT 900, "Id", 900 FROM "Works";
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId") SELECT 900, "Id", 900, 1 FROM "Works";
                INSERT INTO "StoredFiles" ("Id", "LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MediaAssetId")
                    SELECT 900, "Id", 'Example Movie (2020)/Example Movie (2020) [DVD].mkv', 7, now(), now(), 900 FROM "LibraryRoots" WHERE "RelativePath" = 'Movies';
                UPDATE "StoredFiles" SET "QualityKey" = 'WEBDL-720p', "ReleaseName" = 'Example.Movie.2020.720p.WEB-DL.H264-OLD' WHERE "Id" = 900;
                INSERT INTO "PlaybackSessions" ("PublicId", "ProfileId", "MediaAssetId", "StoredFileId", "PlaybackModeTypeId", "StartedAt", "LastSeenAt", "EndedAt")
                    VALUES (gen_random_uuid(), 101, 900, 900, 1, now() - interval '1 hour', now(), now());
                """);
            usenet.History = $$$"""{"history":{"slots":[{"nzo_id":"SABnzbd_nzo_1","name":"Example","status":"Completed","storage":"/downloads/movies/{{{Feature}}}"}]}}""";
            await RunAsync<MonitorDownloadsV1>(host);
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"Operations\" WHERE \"OperationTypeId\" = 1 AND \"OperationStatusTypeId\" = 1"));

            // The new video's tracks are not read yet, so the earlier file stays until the scan the import queued has compared them.
            Assert.IsTrue(File.Exists(Path.Combine(library, "Example Movie (2020) [DVD].mkv")));
            await ReadGermanTracksAndScanAsync(host, library);

            Assert.AreEqual(downloadCompletedAt, (await ReadActivityAsync(host, ActivityFilterType.History)).Single(item => item.OperationTypeId == OperationType.Download).DownloadCompletedAt,
                "Import completion does not change when the downloader finished.");
            Assert.IsFalse(File.Exists(Path.Combine(completed, Feature + ".mkv")), "The import moved the film.");
            Assert.IsFalse(Directory.Exists(completed), "The move left only a sample, so SABnzbd's job goes with it.");
            Assert.AreEqual("existing", File.ReadAllText(Path.Combine(library, "Example Movie (2020) [WEBDL-1080p].mkv")));
            Assert.IsFalse(File.Exists(Path.Combine(library, "Example Movie (2020) [DVD].mkv")));
            Assert.AreEqual("earlier", File.ReadAllText(Path.Combine(storage.Path, "1", "Movies", ".jularr-recycle", "Example Movie (2020)", "Example Movie (2020) [DVD].mkv")));
            Assert.AreEqual("Movies/.jularr-recycle", await host.ScalarAsync("SELECT \"FolderPath\" FROM \"RecycledFiles\""));
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"MediaAssets\" WHERE \"Id\" = 900"));
            Assert.AreEqual("Example Movie (2020)/Example Movie (2020) [WEBDL-1080p] (2).mkv", await host.ScalarAsync(
                "SELECT file.\"RelativePath\" FROM \"PlaybackSessions\" AS session JOIN \"StoredFiles\" AS file ON file.\"Id\" = session.\"StoredFileId\""));
            Assert.IsTrue(File.Exists(Path.Combine(library, "Example Movie (2020) [WEBDL-1080p] (2).mkv")));
            Assert.IsTrue(File.Exists(Path.Combine(library, "Example Movie (2020) [WEBDL-1080p] (2).en.srt")));
            // The video and its subtitle; the scan has meanwhile also taken in the file that was there before.
            Assert.AreEqual(2L, await host.ScalarAsync("SELECT count(*) FROM \"StoredFiles\" WHERE \"MediaAssetId\" IS NOT NULL AND \"RelativePath\" NOT LIKE '%WEBDL-1080p].mkv'"));
            Assert.AreEqual((short)2, await host.ScalarAsync("SELECT \"AcquisitionReleaseStatusTypeId\" FROM \"AcquisitionReleases\""));

            // The grabbed release names the imported file's facts.
            Assert.AreEqual("GRP", await host.ScalarAsync("SELECT \"ReleaseGroup\" FROM \"StoredFiles\" WHERE \"RelativePath\" LIKE '%(2).mkv'"));
            Assert.AreEqual("WEBDL-1080p", await host.ScalarAsync("SELECT \"QualityKey\" FROM \"StoredFiles\" WHERE \"RelativePath\" LIKE '%(2).mkv'"));
            Assert.AreEqual((short)6, await host.ScalarAsync("SELECT \"AcquisitionRequestStatusTypeId\" FROM \"AcquisitionRequests\""));
            using var history = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/wanted/" + wantedId + "/releases");
            var release = (await history.Content.ReadFromJsonAsync<BaseDataList<WantedReleaseV1>>())!.Single();
            Assert.AreEqual(AcquisitionReleaseStatusType.Imported, release.AcquisitionReleaseStatusTypeId);
            Assert.AreEqual(100, release.ProgressPercent);
            Assert.AreEqual(OperationType.Download, (await ReadActivityAsync(host, ActivityFilterType.History)).Single(item => item.OperationTypeId == OperationType.Download).OperationTypeId);
            Assert.AreEqual(0, (await ReadActivityAsync(host, ActivityFilterType.All)).Count(item => item.OperationTypeId == OperationType.Download), "A finished download leaves the queue.");

            // The history keeps what happened with the texts of the moment: who grabbed which release where, the imported file and the worse one it replaced.
            var workId = (long)(await host.ScalarAsync("SELECT \"WorkId\" FROM \"WantedItems\""))!;
            using var events = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/activity/events?workId=" + workId);
            Assert.AreEqual(HttpStatusCode.OK, events.StatusCode, await events.Content.ReadAsStringAsync());
            var happened = (await events.Content.ReadFromJsonAsync<PageResult<ActivityEventV1>>())!.Items.Reverse().ToArray();
            CollectionAssert.AreEqual(new[] { ActivityEventType.Grabbed, ActivityEventType.Imported, ActivityEventType.Upgraded }, happened.Select(item => item.ActivityEventTypeId).ToArray());
            Assert.AreEqual((Feature, "WEBDL-1080p", "SAB"), (happened[0].ReleaseTitle, happened[0].QualityKey, happened[0].ClientName));
            Assert.IsNotNull(happened[0].AccountName);
            StringAssert.EndsWith(happened[1].Path, "Example Movie (2020) [WEBDL-1080p] (2).mkv");
            Assert.AreEqual(("WEBDL-720p", "Example Movie"), (happened[2].QualityKey, happened[2].WorkTitle));
            StringAssert.EndsWith(happened[2].Path, "Example Movie (2020) [DVD].mkv");

            // The history page's chips: a group narrows the list to what arrived, and the summary counts every group of the Work.
            using var arrived = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/activity/events?workId=" + workId + "&activityEventGroupTypeId=Arrived");
            CollectionAssert.AreEqual(new[] { ActivityEventType.Upgraded, ActivityEventType.Imported }, (await arrived.Content.ReadFromJsonAsync<PageResult<ActivityEventV1>>())!.Items.Select(item => item.ActivityEventTypeId).ToArray());
            using var counted = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/activity/events/summary?workId=" + workId);
            var counts = (await counted.Content.ReadFromJsonAsync<ActivityEventsSummaryV1>())!;
            Assert.AreEqual((3, 1, 2, 0, 0), (counts.TotalCount, counts.GrabbedCount, counts.ArrivedCount, counts.FailedCount, counts.FilesCount));

            // The requester sees the steps of their request, without releases, indexers or paths.
            var profileId = (await (await host.SendAsync(HttpMethod.Get, "/api/v1/auth")).Content.ReadFromJsonAsync<Jularr.Backend.Data.Public.Authentication.V1.AuthenticationResultV1>())!.ProfileId;
            await host.Fixture.RunSqlAsync($"UPDATE \"AcquisitionRequests\" SET \"RequestedByProfileId\" = {profileId}, \"CreatedAt\" = now() - interval '1 hour'");
            using var steps = await host.SendAsync(HttpMethod.Get, "/api/v1/requests/500/steps");
            Assert.AreEqual(HttpStatusCode.OK, steps.StatusCode, await steps.Content.ReadAsStringAsync());
            var stepsJson = await steps.Content.ReadAsStringAsync();
            Assert.IsFalse(stepsJson.Contains(Feature, StringComparison.Ordinal) || stepsJson.Contains("SAB", StringComparison.Ordinal), stepsJson);
            CollectionAssert.AreEqual(new[] { ActivityEventType.Upgraded, ActivityEventType.Imported, ActivityEventType.Grabbed },
                (await steps.Content.ReadFromJsonAsync<BaseDataList<RequestStepV1>>())!.Select(step => step.ActivityEventTypeId).ToArray());
        }

        // The requester asked in German; another account that did not request the film wants Indonesian. A disabled account's language does not count.
        [TestMethod]
        public async Task ImportComparison_KeepsTheLanguageOfAnotherAccount_ThatDidNotRequestTheFilm()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet);
            await CreateWantedMovieAsync(host);
            var folder = Directory.CreateDirectory(Path.Combine(storage.Path, "1", "Movies", "Example Movie (2020)")).FullName;
            foreach (var name in new[] { "Indonesian.mkv", "Japanese.mkv", "German.mkv" })
            {
                File.WriteAllText(Path.Combine(folder, name), "x");
                File.SetLastWriteTimeUtc(Path.Combine(folder, name), new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            }

            await host.Fixture.RunSqlAsync("""
                INSERT INTO "Accounts" ("Id", "Username", "DisplayName", "AccountRoleTypeId", "IsEnabled")
                    SELECT item."Id", item."Name", item."Name", account."AccountRoleTypeId", item."IsEnabled"
                    FROM "Accounts" AS account, (VALUES (901, 'second', TRUE), (902, 'gone', FALSE)) AS item("Id", "Name", "IsEnabled") WHERE account."Id" = 42;
                INSERT INTO "Profiles" ("Id", "OwnerAccountId", "DisplayName", "UiLocaleId", "FirstContentLanguage") VALUES (901, 901, 'Second', 1, 'id'), (902, 902, 'Gone', 1, 'ja');
                INSERT INTO "AccountProfiles" ("AccountId", "ProfileId") VALUES (901, 901), (902, 902);
                INSERT INTO "WorkEditions" ("Id", "WorkId") SELECT 900, "Id" FROM "Works";
                INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") SELECT version, "Id", 900 FROM "Works", unnest(ARRAY[901, 902, 903]) AS version;
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId") SELECT asset, "Id", asset, 1 FROM "Works", unnest(ARRAY[901, 902, 903]) AS asset;
                INSERT INTO "StoredFiles" ("Id", "LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MediaAssetId", "QualityKey", "ReleaseName", "ProbedAt", "DurationMs")
                    SELECT item."Id", root."Id", 'Example Movie (2020)/' || item."Name" || '.mkv', 1, '2020-01-01Z', now(), item."Id", item."Quality", 'Example.Movie.2020.' || item."Name", now(), 7200000
                    FROM "LibraryRoots" AS root, (VALUES (901, 'Indonesian', 'WEBDL-720p'), (902, 'Japanese', 'WEBDL-720p'), (903, 'German', 'WEBDL-1080p')) AS item("Id", "Name", "Quality")
                    WHERE root."RelativePath" = 'Movies';
                INSERT INTO "MediaTracks" ("StoredFileId", "StreamIndex", "MediaTrackTypeId", "Language", "IsDefault", "IsForced")
                    VALUES (901, 1, 2, 'ind', TRUE, FALSE), (902, 1, 2, 'jpn', TRUE, FALSE), (903, 1, 2, 'ger', TRUE, FALSE);
                INSERT INTO "PendingReplacements" ("MediaAssetId") VALUES (903);
                INSERT INTO "Operations" ("OperationTypeId", "LibraryRootId") SELECT 1, "Id" FROM "LibraryRoots" WHERE "RelativePath" = 'Movies';
                """);
            await using (var scope = host.Services.CreateAsyncScope())
            {
                Assert.IsTrue(await OperationWorker.RunNextAsync(scope.ServiceProvider, NullLogger.Instance, OperationType.LibraryScan, CancellationToken.None, CancellationToken.None));
            }

            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"PendingReplacements\""));
            Assert.IsTrue(File.Exists(Path.Combine(folder, "Indonesian.mkv")), "Another account wants Indonesian.");
            Assert.IsFalse(File.Exists(Path.Combine(folder, "Japanese.mkv")), "Nobody who is still here wants Japanese.");
            Assert.IsTrue(File.Exists(Path.Combine(folder, "German.mkv")));
        }

        [TestMethod]
        public async Task AutomaticSearch_GrabsTheBestRelease_AndSkipsItAfterAReleaseFault()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet, razor: true);
            await CreateWantedMovieAsync(host);

            await RunAsync<SearchDueWantedV1>(host);
            Assert.AreEqual("https://indexer.example.test/getnzb/feature", usenet.Grabbed.Single());
            Assert.AreEqual("grabbed", await host.ScalarAsync("SELECT \"LastOutcomeKey\" FROM \"WantedItems\""));

            // A broken release is failed, never retried, and the next best one is taken.
            usenet.History = """{"history":{"slots":[{"nzo_id":"SABnzbd_nzo_1","name":"Example","status":"Failed","fail_message":"Not enough articles"}]}}""";
            await RunAsync<MonitorDownloadsV1>(host);
            Assert.AreEqual("download_failed", await host.ScalarAsync("SELECT \"ReasonKey\" FROM \"AcquisitionReleases\""));

            // As Sonarr's, the failure needs no person: it leaves the queue at once, the History keeps it with its reason, and its target is due again.
            using var todo = await host.SendAsync(HttpMethod.Get, "/Admin/Queue");
            var html = await todo.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, todo.StatusCode, html);
            Assert.IsFalse(html.Contains("Download failed", StringComparison.Ordinal));
            Assert.AreEqual(0, (await ReadActivityAsync(host, ActivityFilterType.All)).Count);
            var failedId = (await ReadActivityAsync(host, ActivityFilterType.History)).Single().Id;
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"ActivityEvents\" WHERE \"ActivityEventTypeId\" = 2 AND \"ReasonKey\" = 'download_failed'"));
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"NextSearchAt\" <= now() FROM \"WantedItems\""));

            // A failed backup is no download: the Jobs entry's Tasks show it with the tool's reason, the queue does not.
            await host.Fixture.RunSqlAsync("INSERT INTO \"Operations\" (\"OperationTypeId\", \"OperationStatusTypeId\", \"ErrorKey\", \"FinishedAt\") VALUES (3, 4, 'backup_version_mismatch', now())");
            using var backup = await host.SendAsync(HttpMethod.Get, "/Admin/Queue");
            var backupHtml = await backup.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, backup.StatusCode, backupHtml);
            Assert.IsFalse(backupHtml.Contains("pg_dump or pg_restore is older than the PostgreSQL server.", StringComparison.Ordinal));
            using var tasks = await host.SendAsync(HttpMethod.Get, "/Admin/Jobs/Tasks");
            var tasksHtml = await tasks.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, tasks.StatusCode, tasksHtml);
            StringAssert.Contains(tasksHtml, "pg_dump or pg_restore is older than the PostgreSQL server.");
            var backupId = (await ReadActivityAsync(host, ActivityFilterType.All)).Single(item => item.OperationTypeId == OperationType.Backup).Id;
            StringAssert.Contains(tasksHtml, "handler=Retry&amp;operationId=" + backupId);
            StringAssert.Contains(tasksHtml, "handler=Dismiss&amp;operationId=" + backupId);
            Assert.AreEqual(failedId, (await ReadActivityAsync(host, ActivityFilterType.History)).Single().Id);
            using var again = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/activity/" + failedId + "/dismiss");
            Assert.AreEqual(HttpStatusCode.NotFound, again.StatusCode);
            await RunAsync<SearchDueWantedV1>(host);
            CollectionAssert.AreEqual(new[] { "https://indexer.example.test/getnzb/feature", "https://indexer.example.test/getnzb/lower" }, usenet.Grabbed);
            Assert.AreEqual(2L, await host.ScalarAsync("SELECT count(*) FROM \"AcquisitionReleases\""));

            // Nothing new is searched while a download runs.
            await RunAsync<SearchDueWantedV1>(host);
            Assert.AreEqual(2, usenet.Grabbed.Count);
        }

        [TestMethod]
        public async Task AutomaticSearch_BelowTheCutoff_TakesOnlyAnUpgrade()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet);
            var wantedId = await CreateWantedMovieAsync(host);
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "WorkEditions" ("Id", "WorkId") SELECT 900, "Id" FROM "Works";
                INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") SELECT 900, "Id", 900 FROM "Works";
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId") SELECT 900, "Id", 900, 1 FROM "Works";
                INSERT INTO "StoredFiles" ("Id", "LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MediaAssetId", "QualityKey")
                    SELECT 900, "Id", 'Example Movie (2020)/Example Movie (2020).mkv', 7, now(), now(), 900, 'WEBDL-1080p' FROM "LibraryRoots" WHERE "RelativePath" = 'Movies';
                """);

            async Task<long> CutoffUnmetAsync()
            {
                using var listed = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/wanted?pageSize=50&wantedViewTypeId=" + (int)WantedViewType.CutoffUnmet);
                return (await listed.Content.ReadFromJsonAsync<PageResult<WantedDetailsV1>>())!.Items.Count;
            }

            // At its cutoff the film is not searched again.
            await RunAsync<SearchDueWantedV1>(host);
            Assert.AreEqual(0, usenet.Grabbed.Count);
            Assert.AreEqual(0L, await CutoffUnmetAsync());

            // Below it, an equal release is no upgrade and left to a person; the automatic search takes the better one.
            await host.Fixture.RunSqlAsync("UPDATE \"StoredFiles\" SET \"QualityKey\" = 'WEBDL-720p' WHERE \"Id\" = 900");
            Assert.AreEqual(1L, await CutoffUnmetAsync());
            using var searched = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/wanted/" + wantedId + "/search", new SearchWantedDataV1());
            var candidates = (await searched.Content.ReadFromJsonAsync<BaseDataList<WantedReleaseCandidateV1>>())!;
            var equal = candidates.Single(candidate => candidate.Title == Lower);
            Assert.AreEqual((ReleaseDecisionType.ManualReview, "NotAnUpgrade"), (equal.ReleaseDecisionTypeId, equal.ReasonCode));
            Assert.AreEqual(ReleaseDecisionType.Eligible, candidates.Single(candidate => candidate.Title == Feature).ReleaseDecisionTypeId);
            await RunAsync<SearchDueWantedV1>(host);
            Assert.AreEqual("https://indexer.example.test/getnzb/feature", usenet.Grabbed.Single());
        }

        [TestMethod]
        public async Task ReleaseGroups_SearchesCollectThem_ARatingScoresOrBlocksTheirReleases()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet);
            var wantedId = await CreateWantedMovieAsync(host);

            async Task<WantedReleaseCandidateV1[]> SearchAsync()
            {
                using var searched = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/wanted/" + wantedId + "/search", new SearchWantedDataV1());
                Assert.AreEqual(HttpStatusCode.OK, searched.StatusCode, await searched.Content.ReadAsStringAsync());
                return (await searched.Content.ReadFromJsonAsync<BaseDataList<WantedReleaseCandidateV1>>())!.ToArray();
            }

            async Task<T> ReadAsync<T>(string address)
            {
                using var read = await host.SendAsync(HttpMethod.Get, address);
                Assert.AreEqual(HttpStatusCode.OK, read.StatusCode, await read.Content.ReadAsStringAsync());
                return (await read.Content.ReadFromJsonAsync<T>())!;
            }

            async Task RateAsync(long id, ReleaseGroupRating? rating)
            {
                using var rated = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/acquisition/release-groups/" + id + "/rating", new RateReleaseGroupDataV1(rating));
                Assert.AreEqual(HttpStatusCode.OK, rated.StatusCode, await rated.Content.ReadAsStringAsync());
            }

            // Every search counts the group of its results once, in one list for every media type; nothing is rated yet.
            var unrated = await SearchAsync();
            Assert.AreEqual("GRP", unrated.Single(candidate => candidate.Title == Feature).ReleaseGroup);
            await SearchAsync();
            var group = (await ReadAsync<PageResult<ReleaseGroupDetailsV1>>("/api/v1/admin/acquisition/release-groups")).Items.Single();
            Assert.AreEqual(("GRP", 2, (ReleaseGroupRating?)null), (group.Name, group.SeenCount, group.ReleaseGroupRatingId));
            Assert.IsNotNull(group.LastSeenAt);
            CollectionAssert.AreEqual(new[] { AcquisitionMediaKind.Movie }, group.MediaKinds, "The search of a film counts its groups for films.");
            Assert.AreEqual(2, Convert.ToInt32(await host.ScalarAsync("SELECT \"SeenCount\" FROM \"ReleaseGroupMediaKinds\" WHERE \"AcquisitionMediaKindId\" = 1")));

            // A group typed by hand in another case is the same group; a new one is not seen yet.
            using (var added = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/acquisition/release-groups", new AddReleaseGroupDataV1(" grp ")))
            {
                Assert.AreEqual(group.Id, (await added.Content.ReadFromJsonAsync<SavedReleaseGroupV1>())!.Id);
            }

            using (var added = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/acquisition/release-groups", new AddReleaseGroupDataV1("FLUX")))
            {
                Assert.AreEqual(HttpStatusCode.OK, added.StatusCode, await added.Content.ReadAsStringAsync());
            }

            // A good group adds the profile's points to every release of it and names the rule; not rated groups are listed first.
            await RateAsync(group.Id, ReleaseGroupRating.Good);
            var listed = (await ReadAsync<PageResult<ReleaseGroupDetailsV1>>("/api/v1/admin/acquisition/release-groups")).Items;
            CollectionAssert.AreEqual(new[] { "FLUX", "GRP" }, listed.Select(item => item.Name).ToArray());
            Assert.AreEqual("GRP", (await ReadAsync<PageResult<ReleaseGroupDetailsV1>>("/api/v1/admin/acquisition/release-groups?search=gr")).Items.Single().Name);

            // A rating filter, a media type and another order narrow and sort the list; a group typed by hand has no media type yet.
            async Task<string[]> NamesAsync(string query) =>
                (await ReadAsync<PageResult<ReleaseGroupDetailsV1>>("/api/v1/admin/acquisition/release-groups?" + query)).Items.Select(item => item.Name).ToArray();
            CollectionAssert.AreEqual(new[] { "FLUX" }, await NamesAsync("filter=NotRated"));
            CollectionAssert.AreEqual(new[] { "GRP" }, await NamesAsync("filter=Good"));
            Assert.AreEqual(0, (await NamesAsync("filter=Blocked")).Length);
            CollectionAssert.AreEqual(new[] { "GRP" }, await NamesAsync("mediaKind=Movie"));
            Assert.AreEqual(0, (await NamesAsync("mediaKind=Anime")).Length);
            CollectionAssert.AreEqual(new[] { "FLUX", "GRP" }, await NamesAsync("sort=Name"));
            CollectionAssert.AreEqual(new[] { "GRP", "FLUX" }, await NamesAsync("sort=SeenCount"));
            CollectionAssert.AreEqual(new[] { "GRP", "FLUX" }, await NamesAsync("sort=LastSeen"));
            var figures = await ReadAsync<ReleaseGroupFiguresV1>("/api/v1/admin/acquisition/release-groups/figures?mediaTypeId=1");
            Assert.AreEqual((2, 1, 1, 0), (figures.GroupCount, figures.GoodCount, figures.NotRatedCount, figures.BlockedCount));
            var good = await SearchAsync();
            var feature = good.Single(candidate => candidate.Title == Feature);
            Assert.AreEqual(unrated.Single(candidate => candidate.Title == Feature).Score + 50, feature.Score);
            Assert.IsTrue(feature.ScorePoints.Any(point => (point.Code, point.Value, point.Points) == ("GroupGood", "GRP", 50)));

            // A blocked group stays visible and selectable by hand, but the automatic search takes none of its releases.
            await RateAsync(group.Id, ReleaseGroupRating.Blocked);
            var blocked = await SearchAsync();
            Assert.IsTrue(blocked.Where(candidate => candidate.ReleaseGroup == "GRP" && candidate.ReleaseDecisionTypeId != ReleaseDecisionType.Rejected)
                .All(candidate => (candidate.ReleaseDecisionTypeId, candidate.ReasonCode) == (ReleaseDecisionType.ManualReview, "GroupBlocked")));
            Assert.AreEqual(ReleaseDecisionType.ManualReview, blocked.Single(candidate => candidate.Title == Feature).ReleaseDecisionTypeId);
            await RunAsync<SearchDueWantedV1>(host);
            Assert.AreEqual(0, usenet.Grabbed.Count);

            using var missing = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/acquisition/release-groups/999999/rating", new RateReleaseGroupDataV1(ReleaseGroupRating.Bad));
            Assert.AreEqual(HttpStatusCode.NotFound, missing.StatusCode);
        }

        [TestMethod]
        public async Task AClientFault_LeavesTheQueue_AndTheNextSearchTakesTheSameReleaseAgain()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet);
            await CreateWantedMovieAsync(host);
            await RunAsync<SearchDueWantedV1>(host);

            // A client fault keeps the release: the download leaves the queue for the History, and once its wait is over the next search reuses its operation.
            usenet.History = """{"history":{"slots":[{"nzo_id":"SABnzbd_nzo_1","name":"Example","status":"Failed","fail_message":"Post-processing script failed"}]}}""";
            await RunAsync<MonitorDownloadsV1>(host);
            Assert.AreEqual(0, (await ReadActivityAsync(host, ActivityFilterType.All)).Count);
            var failed = (await ReadActivityAsync(host, ActivityFilterType.History)).Single();
            Assert.AreEqual("download_interrupted", failed.ReasonKey);
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"NextSearchAt\" > now() FROM \"WantedItems\""), "An interruption is tried again later, not at once.");
            await host.Fixture.RunSqlAsync("UPDATE \"WantedItems\" SET \"NextSearchAt\" = now()");
            usenet.History = """{"history":{"slots":[]}}""";
            await RunAsync<SearchDueWantedV1>(host);
            CollectionAssert.AreEqual(new[] { "https://indexer.example.test/getnzb/feature", "https://indexer.example.test/getnzb/feature" }, usenet.Grabbed);
            Assert.AreEqual(failed.Id, (await ReadActivityAsync(host, ActivityFilterType.All)).Single().Id);
        }

        // A download that waits for a person tells the staff once per title and reason; a repeat folds into the unread notice.
        [TestMethod]
        public async Task CompletedSabImport_AWaitingDownload_TellsTheStaffOnceAndFoldsRepeats()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet, razor: true);
            await CreateWantedMovieAsync(host);
            await RunAsync<SearchDueWantedV1>(host);
            var completed = Path.Combine(downloads.Path, "movies", Feature);
            Directory.CreateDirectory(completed);
            File.WriteAllBytes(Path.Combine(completed, "Example.Movie.2005.1080p.WEB-DL.H264-GRP.mkv"), new byte[4096]);
            usenet.Queue = FakeUsenet.EmptyQueue;
            usenet.History = """{"history":{"slots":[{"nzo_id":"SABnzbd_nzo_1","name":"Example","status":"Completed","storage":"/downloads/movies/FEATURE"}]}}""".Replace("FEATURE", Feature, StringComparison.Ordinal);
            await RunAsync<MonitorDownloadsV1>(host);

            // Read again unchanged, the same doubt is no new notice.
            await RunAsync<MonitorDownloadsV1>(host);
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"Notifications\" WHERE \"NotificationTypeId\" = 6"));
            Assert.AreEqual("waiting", await host.ScalarAsync("SELECT \"Subject\" FROM \"Notifications\" WHERE \"NotificationTypeId\" = 6"));
            Assert.AreEqual("/Admin/Queue", await host.ScalarAsync("SELECT \"Link\" FROM \"Notifications\" WHERE \"NotificationTypeId\" = 6"));

            // The same doubt after another try folds into the unread notice.
            await host.Fixture.RunSqlAsync("UPDATE \"Operations\" SET \"AttentionKey\" = NULL, \"AttentionProposal\" = NULL WHERE \"OperationTypeId\" = 2");
            await RunAsync<MonitorDownloadsV1>(host);
            Assert.AreEqual((1L, 2), ((long)(await host.ScalarAsync("SELECT count(*) FROM \"Notifications\" WHERE \"NotificationTypeId\" = 6"))!, (int)(await host.ScalarAsync("SELECT max(\"Occurrences\") FROM \"Notifications\" WHERE \"NotificationTypeId\" = 6"))!));

            // The inbox shows one summary that points to the queue, without a title or a repeat count.
            using var inbox = await host.SendAsync(HttpMethod.Get, "/Notifications");
            var html = await inbox.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, inbox.StatusCode, html);
            StringAssert.Contains(html, "Downloads are waiting for a decision. Open the queue to see which.");
            Assert.IsFalse(html.Contains("(2×)", StringComparison.Ordinal), html);
        }

        [TestMethod]
        public async Task Profiles_EditKeepsRulesSwitchesDefaultsAndApplyPerTarget()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet, razor: true);
            var wantedId = await CreateWantedMovieAsync(host);
            const string Profiles = "/api/v1/admin/acquisition/profiles";
            var seeded = await ReadProfilesAsync(host);
            var movies = seeded.Single(profile => profile.DefaultFor.Contains(AcquisitionMediaKind.Movie));
            var books = seeded.Single(profile => profile.DefaultFor.Contains(AcquisitionMediaKind.Book));
            CollectionAssert.Contains(movies.MediaKinds, AcquisitionMediaKind.Movie);
            CollectionAssert.Contains(movies.AllowedQualities, "WEBDL-1080p");

            // A cutoff outside the allowed qualities is rejected.
            using var invalid = await host.SendAsync(HttpMethod.Post, Profiles,
                new SaveAcquisitionProfileDataV1("4K", [AcquisitionMediaKind.Movie], [], ["WEBDL-2160p"], true, "WEBDL-1080p", null, null));
            Assert.AreEqual(HttpStatusCode.BadRequest, invalid.StatusCode);

            // A new default replaces the old one; the old default keeps its score rules.
            using var created = await host.SendAsync(HttpMethod.Post, Profiles,
                new SaveAcquisitionProfileDataV1("4K", [AcquisitionMediaKind.Movie], [AcquisitionMediaKind.Movie], ["WEBDL-2160p", "Bluray-2160p"], true, "Bluray-2160p", 1000, 80000));
            Assert.AreEqual(HttpStatusCode.OK, created.StatusCode, await created.Content.ReadAsStringAsync());
            var uhdId = (await created.Content.ReadFromJsonAsync<CreateAcquisitionProfileResultV1>())!.Id;
            var current = await ReadProfilesAsync(host);
            var uhd = current.Single(profile => profile.Id == uhdId);
            CollectionAssert.AreEqual(new[] { AcquisitionMediaKind.Movie }, uhd.DefaultFor);
            CollectionAssert.AreEqual(new[] { "Bluray-2160p", "WEBDL-2160p" }, uhd.AllowedQualities);
            Assert.AreEqual(1000, uhd.MinimumSizeMb);
            movies = current.Single(profile => profile.Id == movies.Id);
            CollectionAssert.DoesNotContain(movies.DefaultFor, AcquisitionMediaKind.Movie);
            using var renamed = await host.SendAsync(HttpMethod.Put, Profiles + "/" + movies.Id, new SaveAcquisitionProfileDataV1("HD", movies.MediaKinds, movies.DefaultFor, ["WEBDL-1080p"], false, null,
                null, null, movies.Version));
            Assert.AreEqual(HttpStatusCode.OK, renamed.StatusCode, await renamed.Content.ReadAsStringAsync());
            Assert.AreEqual(0, (await ReadProfilesAsync(host)).Single(profile => profile.Id == movies.Id).FormatScores.Count);

            // A default is replaced, never removed or deleted.
            using var undefault = await host.SendAsync(HttpMethod.Put, Profiles + "/" + uhdId, new SaveAcquisitionProfileDataV1("4K", [AcquisitionMediaKind.Movie], [], ["WEBDL-2160p"], false, null,
                null, null, uhd.Version));
            Assert.AreEqual(HttpStatusCode.BadRequest, undefault.StatusCode);
            using var deleteDefault = await host.SendAsync(HttpMethod.Delete, Profiles + "/" + uhdId + "?version=" + uhd.Version);
            Assert.AreEqual(HttpStatusCode.BadRequest, deleteDefault.StatusCode);

            // A target takes only a profile of its media type.
            using var wantedRead = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/wanted/" + wantedId);
            var wanted = (await wantedRead.Content.ReadFromJsonAsync<WantedDetailsV1>())!;
            using var mismatch = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/wanted/" + wantedId, new UpdateWantedDataV1(false, wanted.Version, books.Id));
            Assert.AreEqual(HttpStatusCode.BadRequest, mismatch.StatusCode);
            using var assigned = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/wanted/" + wantedId, new UpdateWantedDataV1(false, wanted.Version, movies.Id));
            Assert.AreEqual(HttpStatusCode.OK, assigned.StatusCode, await assigned.Content.ReadAsStringAsync());
            Assert.AreEqual(1, (await ReadProfilesAsync(host)).Single(profile => profile.Id == movies.Id).WantedCount);
            using var currentTab = await host.SendAsync(HttpMethod.Get, "/Admin/Works/" + wanted.WorkId);
            var currentHtml = await currentTab.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, currentTab.StatusCode, currentHtml);
            StringAssert.Contains(currentHtml, "value=\"" + movies.Id + "\" selected=\"selected\"");

            // The chosen profile drives the search: only WEBDL-1080p is eligible.
            using var searched = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/wanted/" + wantedId + "/search", new SearchWantedDataV1());
            var candidates = (await searched.Content.ReadFromJsonAsync<BaseDataList<WantedReleaseCandidateV1>>())!;
            Assert.AreEqual(ReleaseDecisionType.Eligible, candidates.Single(candidate => candidate.Title == Feature).ReleaseDecisionTypeId);
            Assert.AreEqual(ReleaseDecisionType.Rejected, candidates.Single(candidate => candidate.Title == Lower).ReleaseDecisionTypeId);

            // Deleting a used profile preserves its targets and requires reassignment first.
            movies = (await ReadProfilesAsync(host)).Single(profile => profile.Id == movies.Id);
            using var deleted = await host.SendAsync(HttpMethod.Delete, Profiles + "/" + movies.Id + "?version=" + movies.Version);
            Assert.AreEqual(HttpStatusCode.BadRequest, deleted.StatusCode, await deleted.Content.ReadAsStringAsync());
            Assert.AreEqual(movies.Id, await host.ScalarAsync("SELECT \"AcquisitionProfileId\" FROM \"WantedItems\""));

            // The editor renders the stored values and saves through the same service.
            using var page = await host.SendAsync(HttpMethod.Get, "/Admin/Acquisition/Profiles/" + uhdId);
            var html = await page.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, page.StatusCode, html);
            StringAssert.Contains(html, "type=\"hidden\" name=\"AllowedQualities\" value=\"Bluray-2160p\"");
            Assert.IsFalse(html.Contains("FallbackQualities", StringComparison.Ordinal));
            using var saved = await host.SendAsync(HttpMethod.Post, "/Admin/Acquisition/Profiles/" + uhdId, new FormUrlEncodedContent(
            [
                new("__RequestVerificationToken", LibraryTests.Token(html)), new("MediaKinds", "Movie"), new("Version", uhd.Version.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                new("Name", "UHD"), new("DefaultFor", "Movie"), new("AllowedQualities", "WEBDL-2160p"), new("AllowedQualities", "WEBDL-1080p"), new("UpgradeAllowed", "True"),
                new("UpgradeCutoffQuality", "WEBDL-2160p")
            ]));
            Assert.AreEqual(HttpStatusCode.Redirect, saved.StatusCode, await saved.Content.ReadAsStringAsync());
            uhd = (await ReadProfilesAsync(host)).Single(profile => profile.Id == uhdId);
            Assert.AreEqual("UHD", uhd.Name);
            CollectionAssert.AreEqual(new[] { "WEBDL-2160p", "WEBDL-1080p" }, uhd.AllowedQualities);
            Assert.AreEqual(0, uhd.FormatScores.Count);
        }

        [TestMethod]
        public async Task Profiles_TheLanguagesOfTheChoice_AndTheFallback_AreStoredAndReadBack()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, new FakeUsenet());
            var seeded = await ReadProfilesAsync(host);
            var books = seeded.Single(profile => profile.DefaultFor.Contains(AcquisitionMediaKind.Book));
            Assert.AreEqual(LanguageFallbackType.Any, books.LanguageFallback);
            Assert.AreEqual(0, books.LanguageOrder.Length);

            // The profile names the languages of the choice and the fallback.
            using var saved = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/acquisition/profiles/" + books.Id,
                new SaveAcquisitionProfileDataV1(books.Name, books.MediaKinds, books.DefaultFor, books.AllowedQualities, books.UpgradeAllowed,
                    books.UpgradeCutoffQuality, null, null, books.Version, languageOrder: ["DE", "EN"], languageFallback: LanguageFallbackType.English));
            Assert.AreEqual(HttpStatusCode.OK, saved.StatusCode, await saved.Content.ReadAsStringAsync());
            var stored = (await ReadProfilesAsync(host)).Single(profile => profile.Id == books.Id);
            CollectionAssert.AreEqual(new[] { "de", "en" }, stored.LanguageOrder);
            Assert.AreEqual(LanguageFallbackType.English, stored.LanguageFallback);

            // An unknown language is rejected.
            using var invalid = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/acquisition/profiles/" + books.Id,
                new SaveAcquisitionProfileDataV1(books.Name, books.MediaKinds, books.DefaultFor, books.AllowedQualities, books.UpgradeAllowed,
                    books.UpgradeCutoffQuality, null, null, books.Version, languageOrder: ["XX"]));
            Assert.AreEqual(HttpStatusCode.BadRequest, invalid.StatusCode);

            // The stored definition carries both into the profile of the acquisition.
            var definition = System.Text.Json.JsonSerializer.Deserialize<AcquisitionProfileDefinition>(
                (string)(await host.ScalarAsync($"SELECT \"Definition\"::text FROM \"AcquisitionProfiles\" WHERE \"Id\" = {books.Id}"))!,
                AcquisitionSelectionLogic.DefinitionOptions)!;
            CollectionAssert.AreEqual(new[] { "de", "en" }, definition.LanguageOrder);
            Assert.AreEqual(LanguageFallbackType.English, definition.LanguageFallback);
        }

        [TestMethod]
        public async Task Profiles_OneDefaultPerType_AnimeFilmsAndSeriesShareIt_AndAProfileJoinsOneQualityList()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, new FakeUsenet());
            const string Profiles = "/api/v1/admin/acquisition/profiles";
            var seeded = await ReadProfilesAsync(host);
            var seriesDefault = seeded.Single(profile => profile.DefaultFor.Contains(AcquisitionMediaKind.Series)).Id;
            var movieDefault = seeded.Single(profile => profile.DefaultFor.Contains(AcquisitionMediaKind.Movie)).Id;

            // Every media type has exactly one default; a new installation has one HD profile for films, series and anime (the two it brought were alike).
            CollectionAssert.AreEquivalent(Enum.GetValues<AcquisitionMediaKind>(), seeded.SelectMany(profile => profile.DefaultFor).ToArray());
            Assert.AreEqual(seriesDefault, seeded.Single(profile => profile.DefaultFor.Contains(AcquisitionMediaKind.Anime)).Id);

            async Task<long> WantedAsync(string title, MediaSubtype? subtype, MediaType type = MediaType.Series)
            {
                using var created = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works", new CreateWorkDataV1(type, title, null, subtype));
                var workId = (await created.Content.ReadFromJsonAsync<WorkDetailsV1>())!.Id;
                return (long)(await host.ScalarAsync("INSERT INTO \"WantedItems\" (\"WorkId\") VALUES (" + workId + ") RETURNING \"Id\""))!;
            }

            async Task<long?> ResolvedAsync(long wantedId)
            {
                await using var sql = new SqlContext(host.Fixture.Database);
                await sql.BeginAsync(SqlAccessMode.ReadOnly);
                return (await new LogicContext(sql).ReadWantedTargetAsync(wantedId, default)).AcquisitionProfileId;
            }

            async Task<HttpResponseMessage> CreateAsync(string name, AcquisitionMediaKind[] kinds, AcquisitionMediaKind[] defaults, string quality = "WEBDL-1080p") =>
                await host.SendAsync(HttpMethod.Post, Profiles, new SaveAcquisitionProfileDataV1(name, kinds, defaults, [quality], false, null, null, null));

            // Anime series and anime films follow the one Anime default; a plain film its own.
            var animeSeries = await WantedAsync("Anime Series", MediaSubtype.Anime);
            var animeFilm = await WantedAsync("Anime Film", MediaSubtype.Anime, MediaType.Movie);
            var film = await WantedAsync("Plain Film", null, MediaType.Movie);
            Assert.AreEqual(seriesDefault, await ResolvedAsync(animeSeries));
            Assert.AreEqual(seriesDefault, await ResolvedAsync(animeFilm));
            Assert.AreEqual(movieDefault, await ResolvedAsync(film));

            // A profile for Anime that becomes its default takes over every Anime title without a profile of its own; Series keeps its default.
            using var anime = await CreateAsync("Anime HD", [AcquisitionMediaKind.Anime], [AcquisitionMediaKind.Anime]);
            Assert.AreEqual(HttpStatusCode.OK, anime.StatusCode, await anime.Content.ReadAsStringAsync());
            var animeDefault = (await anime.Content.ReadFromJsonAsync<CreateAcquisitionProfileResultV1>())!.Id;
            Assert.AreEqual(animeDefault, await ResolvedAsync(animeSeries));
            Assert.AreEqual(animeDefault, await ResolvedAsync(animeFilm));
            var profiles = await ReadProfilesAsync(host);
            CollectionAssert.AreEqual(new[] { AcquisitionMediaKind.Movie, AcquisitionMediaKind.Series }, profiles.Single(profile => profile.Id == seriesDefault).DefaultFor);

            // One list of qualities per profile: films with books are refused, books with light novels are one list; a default must be a type the profile applies to.
            using (var mixed = await CreateAsync("Mixed", [AcquisitionMediaKind.Movie, AcquisitionMediaKind.Book], [], "EPUB"))
                StringAssert.Contains(await mixed.Content.ReadAsStringAsync(), "mixed_quality_lists");
            using (var reading = await CreateAsync("Reading", [AcquisitionMediaKind.Book, AcquisitionMediaKind.LightNovel], [], "EPUB"))
                Assert.AreEqual(HttpStatusCode.OK, reading.StatusCode, await reading.Content.ReadAsStringAsync());
            using (var foreign = await CreateAsync("Foreign default", [AcquisitionMediaKind.Movie], [AcquisitionMediaKind.Series]))
                Assert.AreEqual(HttpStatusCode.BadRequest, foreign.StatusCode);

            // A target may choose a profile of its type only; the profile then keeps that type until the target chooses another.
            using var both = await CreateAsync("Films and series", [AcquisitionMediaKind.Movie, AcquisitionMediaKind.Series], []);
            var bothId = (await both.Content.ReadFromJsonAsync<CreateAcquisitionProfileResultV1>())!.Id;
            await host.Fixture.RunSqlAsync($"UPDATE \"WantedItems\" SET \"AcquisitionProfileId\" = {bothId} WHERE \"Id\" = {film}");
            Assert.AreEqual(bothId, await ResolvedAsync(film));
            var stored = (await ReadProfilesAsync(host)).Single(profile => profile.Id == bothId);
            using var narrowed = await host.SendAsync(HttpMethod.Put, Profiles + "/" + bothId, new SaveAcquisitionProfileDataV1(stored.Name, [AcquisitionMediaKind.Series], [],
                stored.AllowedQualities, false, null, null, null, stored.Version));
            StringAssert.Contains(await narrowed.Content.ReadAsStringAsync(), "kind_in_use");

            // A default stays until another profile takes it over, and a default cannot be deleted.
            stored = (await ReadProfilesAsync(host)).Single(profile => profile.Id == animeDefault);
            using var dropped = await host.SendAsync(HttpMethod.Put, Profiles + "/" + animeDefault, new SaveAcquisitionProfileDataV1(stored.Name, stored.MediaKinds, [],
                stored.AllowedQualities, false, null, null, null, stored.Version));
            StringAssert.Contains(await dropped.Content.ReadAsStringAsync(), "default_required");
            using var deleted = await host.SendAsync(HttpMethod.Delete, Profiles + "/" + animeDefault + "?version=" + stored.Version);
            Assert.AreEqual(HttpStatusCode.BadRequest, deleted.StatusCode);

            // Titles keep a profile and the refusal names them; a request rule that offers it loses it with the profile.
            stored = (await ReadProfilesAsync(host)).Single(profile => profile.Id == bothId);
            using (var used = await host.SendAsync(HttpMethod.Delete, Profiles + "/" + bothId + "?version=" + stored.Version))
                StringAssert.Contains(await used.Content.ReadAsStringAsync(), "profile_has_titles");
            using var offered = await CreateAsync("Offered only", [AcquisitionMediaKind.Movie], []);
            var offeredId = (await offered.Content.ReadFromJsonAsync<CreateAcquisitionProfileResultV1>())!.Id;
            await host.Fixture.RunSqlAsync($"UPDATE \"RequestRules\" SET \"AcquisitionProfileIds\" = ARRAY[{offeredId}, {bothId}]::bigint[] WHERE \"IsDefault\"");
            var rule = await host.ScalarAsync("SELECT \"Version\" FROM \"RequestRules\" WHERE \"IsDefault\"");
            stored = (await ReadProfilesAsync(host)).Single(profile => profile.Id == offeredId);
            Assert.AreEqual((1, 0, 0), (stored.RuleCount, stored.OpenRequestCount, stored.WantedCount));
            using (var removed = await host.SendAsync(HttpMethod.Delete, Profiles + "/" + offeredId + "?version=" + stored.Version))
                Assert.AreEqual(HttpStatusCode.OK, removed.StatusCode, await removed.Content.ReadAsStringAsync());
            Assert.AreEqual($"{{{bothId}}}", await host.ScalarAsync("SELECT \"AcquisitionProfileIds\"::text FROM \"RequestRules\" WHERE \"IsDefault\""));
            Assert.AreEqual((long)rule! + 1, await host.ScalarAsync("SELECT \"Version\" FROM \"RequestRules\" WHERE \"IsDefault\""));
        }

        [TestMethod]
        public async Task Profiles_ReleaseGroupScores_DefaultSaveRangeAndEditor()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, new FakeUsenet(), razor: true);
            const string Profiles = "/api/v1/admin/acquisition/profiles/";
            var movies = (await ReadProfilesAsync(host)).Single(profile => profile.DefaultFor.Contains(AcquisitionMediaKind.Movie));
            Assert.AreEqual((50, -50), (movies.GoodGroupScore, movies.BadGroupScore));

            // The scores are stored in the definition the selection reads.
            using var saved = await host.SendAsync(HttpMethod.Put, Profiles + movies.Id, new SaveAcquisitionProfileDataV1(movies.Name, movies.MediaKinds, movies.DefaultFor, movies.AllowedQualities,
                movies.UpgradeAllowed, movies.UpgradeCutoffQuality, null, null, movies.Version, goodGroupScore: 80, badGroupScore: -30));
            Assert.AreEqual(HttpStatusCode.OK, saved.StatusCode, await saved.Content.ReadAsStringAsync());
            movies = (await ReadProfilesAsync(host)).Single(profile => profile.Id == movies.Id);
            Assert.AreEqual((80, -30), (movies.GoodGroupScore, movies.BadGroupScore));
            var definition = System.Text.Json.JsonSerializer.Deserialize<AcquisitionProfileDefinition>(
                (string)(await host.ScalarAsync($"SELECT \"Definition\"::text FROM \"AcquisitionProfiles\" WHERE \"Id\" = {movies.Id}"))!, AcquisitionSelectionLogic.DefinitionOptions)!;
            Assert.AreEqual((80, -30), (definition.GoodGroupScore, definition.BadGroupScore));

            // A good group earns points and a bad one loses them.
            foreach (var (good, bad) in new[] { (-1, -50), (50, 1), (1000001, -50) })
            {
                using var invalid = await host.SendAsync(HttpMethod.Put, Profiles + movies.Id, new SaveAcquisitionProfileDataV1(movies.Name, movies.MediaKinds, movies.DefaultFor, movies.AllowedQualities,
                    movies.UpgradeAllowed, movies.UpgradeCutoffQuality, null, null, movies.Version, goodGroupScore: good, badGroupScore: bad));
                Assert.AreEqual(HttpStatusCode.BadRequest, invalid.StatusCode, good + " / " + bad);
            }

            // The editor shows the expert's points in the closed expert part, the groups switch as custom, the upgrade scores once, and round arrows that stop at the ends.
            using var page = await host.SendAsync(HttpMethod.Get, "/Admin/Acquisition/Profiles/" + movies.Id);
            var html = await page.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, page.StatusCode, html);
            StringAssert.Contains(html, "name=\"GoodGroupScore\" type=\"number\" autocomplete=\"off\" value=\"80\"");
            StringAssert.Contains(html, "name=\"BadGroupScore\" type=\"number\" autocomplete=\"off\" value=\"-30\"");
            StringAssert.Contains(html, "Rate groups (0, 0 blocked)");
            StringAssert.Contains(html, "<details class=\"profile-advanced\"><summary>");
            StringAssert.Contains(html, ">For experts</span>");
            Assert.AreEqual(1, html.Split("name=\"MinimumFormatScore\"").Length - 1);
            Assert.IsTrue(html.IndexOf("name=\"MinimumUpgradeFormatScore\"", StringComparison.Ordinal) > html.IndexOf("profile-advanced", StringComparison.Ordinal));
            StringAssert.Contains(html, "name=\"GroupPreference\" value=\"custom\" id=\"profile-groups-2\" checked=\"checked\"");
            StringAssert.Contains(html, "name=\"GroupPreferenceWas\" value=\"custom\"");
            StringAssert.Contains(html, "name=\"BlockBadSources\" value=\"True\" checked=\"checked\"");
            StringAssert.Contains(html, "name=\"CodecPreference\" value=\"0\" checked=\"checked\"");
            Assert.AreEqual(1, html.Split("aria-label=\"Move up\" disabled=\"disabled\"").Length - 1);
            Assert.AreEqual(1, html.Split("aria-label=\"Move down\" disabled=\"disabled\"").Length - 1);

            // The page saves them through the same service; an out of range score is refused.
            using var posted = await host.SendAsync(HttpMethod.Post, "/Admin/Acquisition/Profiles/" + movies.Id, new FormUrlEncodedContent(
            [
                new("__RequestVerificationToken", LibraryTests.Token(html)), new("Version", movies.Version.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                .. KindFields(movies), new("Name", movies.Name), new("AllowedQualities", "WEBDL-1080p"), new("GoodGroupScore", "120"), new("BadGroupScore", "-70")
            ]));
            Assert.AreEqual(HttpStatusCode.Redirect, posted.StatusCode, await posted.Content.ReadAsStringAsync());
            movies = (await ReadProfilesAsync(host)).Single(profile => profile.Id == movies.Id);
            Assert.AreEqual((120, -70), (movies.GoodGroupScore, movies.BadGroupScore));

            // A changed groups switch sets the points; an unchanged one keeps the expert's. The other switches save as they are.
            using (var switched = await host.SendAsync(HttpMethod.Post, "/Admin/Acquisition/Profiles/" + movies.Id, new FormUrlEncodedContent(
            [
                new("__RequestVerificationToken", LibraryTests.Token(html)), new("Version", movies.Version.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                .. KindFields(movies), new("Name", movies.Name), new("AllowedQualities", "WEBDL-1080p"), new("GoodGroupScore", "120"), new("BadGroupScore", "-70"),
                new("GroupPreference", "ignore"), new("GroupPreferenceWas", "custom"), new("BlockBadSources", "false"), new("CodecPreference", "AvoidHevc"), new("SizePreference", "Smaller")
            ])))
                Assert.AreEqual(HttpStatusCode.Redirect, switched.StatusCode, await switched.Content.ReadAsStringAsync());
            movies = (await ReadProfilesAsync(host)).Single(profile => profile.Id == movies.Id);
            Assert.AreEqual((0, 0, false, CodecPreference.AvoidHevc, SizePreference.Smaller),
                (movies.GoodGroupScore, movies.BadGroupScore, movies.BlockBadSources, movies.CodecPreference, movies.SizePreference));

            // A switch changed before an arrow is clicked stays changed in the draft that the arrow shows.
            using (var draft = await host.SendAsync(HttpMethod.Post, "/Admin/Acquisition/Profiles/" + movies.Id + "?handler=Draft", new FormUrlEncodedContent(
            [
                new("__RequestVerificationToken", LibraryTests.Token(html)), new("Version", movies.Version.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                .. KindFields(movies), new("Name", movies.Name), new("AllowedQualities", "WEBDL-1080p"), new("AllowedQualities", "WEBDL-720p"), new("GoodGroupScore", "0"),
                new("BadGroupScore", "0"), new("GroupPreference", "respect"), new("GroupPreferenceWas", "ignore"), new("moveDown", "WEBDL-1080p")
            ])))
            {
                var shown = await draft.Content.ReadAsStringAsync();
                Assert.AreEqual(HttpStatusCode.OK, draft.StatusCode, shown);
                StringAssert.Contains(shown, "name=\"GroupPreference\" value=\"respect\" id=\"profile-groups-1\" checked=\"checked\"");
                Assert.IsTrue(shown.IndexOf("value=\"WEBDL-720p\"", StringComparison.Ordinal) < shown.IndexOf("value=\"WEBDL-1080p\"", StringComparison.Ordinal), "The arrow moved it.");
            }
            using var refused = await host.SendAsync(HttpMethod.Post, "/Admin/Acquisition/Profiles/" + movies.Id, new FormUrlEncodedContent(
            [
                new("__RequestVerificationToken", LibraryTests.Token(html)), new("Version", movies.Version.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                .. KindFields(movies), new("Name", movies.Name), new("AllowedQualities", "WEBDL-1080p"), new("GoodGroupScore", "-5")
            ]));
            Assert.AreNotEqual(HttpStatusCode.Redirect, refused.StatusCode);
            Assert.AreEqual(0, (await ReadProfilesAsync(host)).Single(profile => profile.Id == movies.Id).GoodGroupScore);
        }

        [TestMethod]
        public async Task Blocklist_BlocksAndAllowsReleasesOfTheTarget()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet);
            var wantedId = await CreateWantedMovieAsync(host);
            await RunAsync<SearchDueWantedV1>(host);
            usenet.History = """{"history":{"slots":[{"nzo_id":"SABnzbd_nzo_1","name":"Example","status":"Failed","fail_message":"Not enough articles"}]}}""";
            await RunAsync<MonitorDownloadsV1>(host);

            // A release fault blocks; allowing it lets the search take it again.
            var release = (await ReadReleasesAsync(host, wantedId)).Single();
            Assert.IsTrue(release.IsBlocked);
            var address = "/api/v1/admin/wanted/" + wantedId + "/releases/" + release.Id;
            using var allowed = await host.SendAsync(HttpMethod.Put, address, new MarkWantedReleaseDataV1(AcquisitionReleaseStatusType.Allowed));
            Assert.AreEqual(HttpStatusCode.OK, allowed.StatusCode, await allowed.Content.ReadAsStringAsync());
            release = (await ReadReleasesAsync(host, wantedId)).Single();
            Assert.AreEqual(AcquisitionReleaseStatusType.Allowed, release.AcquisitionReleaseStatusTypeId);
            Assert.IsFalse(release.IsBlocked);
            using var again = await host.SendAsync(HttpMethod.Put, address, new MarkWantedReleaseDataV1(AcquisitionReleaseStatusType.Allowed));
            Assert.AreEqual(HttpStatusCode.BadRequest, again.StatusCode);

            // A manual block wins over the ranking; other targets cannot touch it.
            using var blocked = await host.SendAsync(HttpMethod.Put, address, new MarkWantedReleaseDataV1(AcquisitionReleaseStatusType.Blocked));
            Assert.AreEqual(HttpStatusCode.OK, blocked.StatusCode, await blocked.Content.ReadAsStringAsync());
            using var foreign = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/wanted/1/releases/" + release.Id, new MarkWantedReleaseDataV1(AcquisitionReleaseStatusType.Allowed));
            Assert.AreEqual(HttpStatusCode.BadRequest, foreign.StatusCode);
            usenet.History = """{"history":{"slots":[]}}""";
            await host.Fixture.RunSqlAsync("UPDATE \"WantedItems\" SET \"NextSearchAt\" = now()");
            await RunAsync<SearchDueWantedV1>(host);
            CollectionAssert.AreEqual(new[] { "https://indexer.example.test/getnzb/feature", "https://indexer.example.test/getnzb/lower" }, usenet.Grabbed);
        }

        [TestMethod]
        public async Task Movie_Upgrade_ReplacesOnlyWorseAutomaticVersionsUntilTheAdministratorKeepsOne()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet);
            var wantedId = await CreateWantedMovieAsync(host);
            var library = Path.Combine(storage.Path, "1", "Movies", "Example Movie (2020)");
            Directory.CreateDirectory(library);
            foreach (var name in new[] { "DVD", "Manual", "Bluray", "Unknown" })
            {
                File.WriteAllText(Path.Combine(library, "Example Movie (2020) [" + name + "].mkv"), name);
                File.SetLastWriteTimeUtc(Path.Combine(library, "Example Movie (2020) [" + name + "].mkv"), new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            }

            // A worse earlier release, one added by hand, a better one and one of unknown quality.
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "WorkEditions" ("Id", "WorkId") SELECT 900, "Id" FROM "Works";
                INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") SELECT version, "Id", 900 FROM "Works", unnest(ARRAY[900, 901, 902, 903]) AS version;
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId", "IsProtected") SELECT asset, "Id", asset, 1, asset = 901 FROM "Works", unnest(ARRAY[900, 901, 902, 903]) AS asset;
                INSERT INTO "StoredFiles" ("Id", "LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MediaAssetId", "QualityKey", "ReleaseName")
                    SELECT item.id, root."Id", 'Example Movie (2020)/Example Movie (2020) [' || item.name || '].mkv', length(item.name), '2020-01-01Z', now(), item.id, item.quality, 'Example.Movie.2020.' || item.name
                    FROM "LibraryRoots" AS root, (VALUES (900, 'DVD', 'WEBDL-720p'), (901, 'Manual', NULL), (902, 'Bluray', 'Bluray-1080p'), (903, 'Unknown', NULL)) AS item(id, name, quality)
                    WHERE root."RelativePath" = 'Movies';
                """);

            using var searched = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/wanted/" + wantedId + "/search", new SearchWantedDataV1());
            var candidate = (await searched.Content.ReadFromJsonAsync<BaseDataList<WantedReleaseCandidateV1>>())!.First();
            using var grabbed = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/wanted/" + wantedId + "/grab", new GrabWantedReleaseDataV1(candidate.CandidateId));
            Assert.AreEqual(HttpStatusCode.OK, grabbed.StatusCode, await grabbed.Content.ReadAsStringAsync());
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"IsChosenByHand\" FROM \"AcquisitionReleases\""));
            var completed = Path.Combine(downloads.Path, Feature);
            Directory.CreateDirectory(completed);
            File.WriteAllText(Path.Combine(completed, Feature + ".mkv"), new string('x', 4096));
            usenet.Queue = FakeUsenet.EmptyQueue;
            usenet.History = $$$"""{"history":{"slots":[{"nzo_id":"SABnzbd_nzo_1","name":"Example","status":"Completed","storage":"/downloads/{{{Feature}}}"}]}}""";
            await RunAsync<MonitorDownloadsV1>(host);
            await ReadGermanTracksAndScanAsync(host, library);

            // Deleted by default: only the worse automatic release; the manual, the better and the unknown one stay.
            Assert.IsTrue(File.Exists(Path.Combine(library, "Example Movie (2020) [WEBDL-1080p].mkv")));
            Assert.IsFalse(File.Exists(Path.Combine(library, "Example Movie (2020) [DVD].mkv")));
            Assert.IsTrue(File.Exists(Path.Combine(library, "Example Movie (2020) [Manual].mkv")));
            Assert.IsTrue(File.Exists(Path.Combine(library, "Example Movie (2020) [Bluray].mkv")));
            Assert.IsTrue(File.Exists(Path.Combine(library, "Example Movie (2020) [Unknown].mkv")));
            Assert.IsFalse(Directory.Exists(Path.Combine(storage.Path, "1", "Movies", ".jularr-recycle")));

            // Keeping only the new version is the administrator's confirmation.
            var newFile = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"StoredFiles\" WHERE \"RelativePath\" LIKE '%WEBDL-1080p].mkv'"))!;
            using var files = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/library/files?onlyUnmatched=false");
            Assert.IsTrue((await files.Content.ReadFromJsonAsync<PageResult<Jularr.Backend.Data.Admin.Library.V1.LibraryFileDetailsV1>>())!.Items.Single(file => file.Id == newFile).HasOtherVersions);
            using var protectedNew = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/library/files/" + newFile + "/protection",
                new Jularr.Backend.Data.Admin.Library.V1.ProtectLibraryFileDataV1(true));
            Assert.AreEqual(HttpStatusCode.OK, protectedNew.StatusCode, await protectedNew.Content.ReadAsStringAsync());
            Assert.AreEqual(true, await host.ScalarAsync("SELECT asset.\"IsProtected\" FROM \"MediaAssets\" AS asset JOIN \"StoredFiles\" AS file ON file.\"MediaAssetId\" = asset.\"Id\" WHERE file.\"Id\" = " + newFile));
            // Is the one to keep not in the storage, nothing goes.
            var versions = Directory.GetFiles(library).Length;
            var chosen = Path.Combine(library, "Example Movie (2020) [WEBDL-1080p].mkv");
            File.Move(chosen, chosen + ".away");
            using var gone = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/library/files/" + newFile + "/keep-only");
            Assert.AreNotEqual(HttpStatusCode.OK, gone.StatusCode);
            Assert.AreEqual(versions, Directory.GetFiles(library).Length);
            File.Move(chosen + ".away", chosen);

            using var kept = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/library/files/" + newFile + "/keep-only");
            Assert.AreEqual(HttpStatusCode.OK, kept.StatusCode, await kept.Content.ReadAsStringAsync());
            Assert.AreEqual(1, Directory.GetFiles(library).Length);
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"MediaAssets\""));
        }

        [TestMethod]
        public async Task Plex_ConnectSyncsAvailabilityAndRefreshesAfterImport()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet, razor: true);
            var wantedId = await CreateWantedMovieAsync(host);
            await host.Fixture.RunSqlAsync("INSERT INTO \"WorkExternalIdentities\" (\"WorkId\", \"Namespace\", \"Value\") SELECT \"WorkId\", 'tmdb_movie', '603' FROM \"WantedItems\"");
            const string Plex = "/api/v1/admin/providers/plex";

            // A wrong token is not stored.
            using var rejected = await host.SendAsync(HttpMethod.Post, Plex, new SavePlexServerDataV1("http://plex.example.test:32400", "wrong"));
            Assert.AreEqual(HttpStatusCode.ServiceUnavailable, rejected.StatusCode);
            StringAssert.Contains(await rejected.Content.ReadAsStringAsync(), "plex_authentication_failed");
            using var connected = await host.SendAsync(HttpMethod.Post, Plex, new SavePlexServerDataV1("http://plex.example.test:32400", FakeUsenet.PlexToken));
            Assert.AreEqual(HttpStatusCode.OK, connected.StatusCode, await connected.Content.ReadAsStringAsync());
            CollectionAssert.AreEqual(new[] { "Movies", "Shows" }, (await connected.Content.ReadFromJsonAsync<PlexServerTestV1>())!.Sections);
            using var read = await host.SendAsync(HttpMethod.Get, Plex);
            var json = await read.Content.ReadAsStringAsync();
            Assert.IsFalse(json.Contains(FakeUsenet.PlexToken, StringComparison.Ordinal));
            var server = (await read.Content.ReadFromJsonAsync<PlexServerDetailsV1>())!;
            Assert.AreEqual("plexmachine1", server.ExternalId);
            Assert.AreEqual("http://plex.example.test:32400/", server.BaseUrl);

            // Known titles are linked, unknown ones become Works; items without ids are skipped.
            using var synced = await host.SendAsync(HttpMethod.Post, Plex + "/sync");
            Assert.AreEqual(HttpStatusCode.OK, synced.StatusCode, await synced.Content.ReadAsStringAsync());
            var result = (await synced.Content.ReadFromJsonAsync<PlexSyncResultV1>())!;
            Assert.AreEqual(3, result.LinkedCount);
            Assert.AreEqual(2, result.CreatedCount);
            using var library = await host.SendAsync(HttpMethod.Get, "/api/v1/library");
            var items = (await library.Content.ReadFromJsonAsync<PageResult<LibraryItemV1>>())!.Items;
            Assert.AreEqual(0, items.Count, "Plex identities alone are not local playable files.");
            var movieId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"Works\" WHERE \"CanonicalTitle\" = 'Example Movie'"))!;
            using var details = await host.SendAsync(HttpMethod.Get, "/api/v1/works/" + movieId);
            Assert.AreEqual("https://app.plex.tv/desktop/#!/server/plexmachine1/details?key=%2Flibrary%2Fmetadata%2F11",
                (await details.Content.ReadFromJsonAsync<Jularr.Backend.Data.User.Media.V1.WorkDetailsV1>())!.PlexUrl);
            using var page = await host.SendAsync(HttpMethod.Get, "/Details/" + movieId);
            var detailsHtml = await page.Content.ReadAsStringAsync();
            StringAssert.Contains(detailsHtml, "Open in Plex");

            // The tab names the film; a film on hand offers no request.
            StringAssert.Contains(detailsHtml, "<title>Example Movie · ");
            Assert.IsFalse(detailsHtml.Contains("Request this work", StringComparison.Ordinal));
            using var providers = await host.SendAsync(HttpMethod.Get, "/Admin/Providers?view=servers");
            var providersHtml = await providers.Content.ReadAsStringAsync();
            StringAssert.Contains(providersHtml, "3 titles linked");
            Assert.IsFalse(providersHtml.Contains(FakeUsenet.PlexToken, StringComparison.Ordinal));

            // A complete pass unlinks what Plex no longer has; the Work stays.
            usenet.PlexMovies = """{"MediaContainer":{"totalSize":1,"Metadata":[{"ratingKey":"11","title":"Example Movie","year":2020,"Guid":[{"id":"tmdb://603"}]}]}}""";
            using var again = await host.SendAsync(HttpMethod.Post, Plex + "/sync");
            Assert.AreEqual(HttpStatusCode.OK, again.StatusCode, await again.Content.ReadAsStringAsync());
            Assert.AreEqual(2L, await host.ScalarAsync("SELECT count(*) FROM \"WorkExternalIdentities\" WHERE \"Namespace\" = 'plex'"));
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"Works\" WHERE \"CanonicalTitle\" = 'Plex Only'"));

            // An import asks Plex to scan its movie libraries.
            await RunAsync<SearchDueWantedV1>(host);
            var completed = Path.Combine(downloads.Path, Feature);
            Directory.CreateDirectory(completed);
            File.WriteAllText(Path.Combine(completed, Feature + ".mkv"), new string('x', 4096));
            usenet.History = $$$"""{"history":{"slots":[{"nzo_id":"SABnzbd_nzo_1","name":"Example","status":"Completed","storage":"/downloads/{{{Feature}}}"}]}}""";
            usenet.PlexRequests.Clear();
            await RunAsync<MonitorDownloadsV1>(host);
            CollectionAssert.Contains(usenet.PlexRequests, "/library/sections/1/refresh");
            CollectionAssert.DoesNotContain(usenet.PlexRequests, "/library/sections/2/refresh");

            // Disconnecting removes the links, not the Works.
            using var disconnected = await host.SendAsync(HttpMethod.Delete, Plex);
            Assert.AreEqual(HttpStatusCode.OK, disconnected.StatusCode, await disconnected.Content.ReadAsStringAsync());
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"WorkExternalIdentities\" WHERE \"Namespace\" = 'plex'"));
            Assert.AreEqual(DBNull.Value, await host.ScalarAsync("SELECT \"ProtectedSecret\" FROM \"Providers\" WHERE \"Key\" = 'plex'"));
        }

        [TestMethod]
        public async Task ProviderSync_Plex_LinksThroughOnePass_AndUnlinksOnlyAfterACompleteOne()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet);
            await using var scope = host.Services.CreateAsyncScope();
            var sync = scope.ServiceProvider.GetRequiredService<SyncProviderV1>();
            var plex = new ProviderSyncParametersV1(ProviderSyncType.Plex);

            // Without a connected server there is nothing to do.
            Assert.IsFalse((await sync.ExecuteAsync<UpdateResult>(plex, default)).Success);
            using var connected = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/providers/plex", new SavePlexServerDataV1("http://plex.example.test:32400", FakeUsenet.PlexToken));
            Assert.AreEqual(HttpStatusCode.OK, connected.StatusCode, await connected.Content.ReadAsStringAsync());

            // Titles are matched by their provider ids and unknown ones become Works; the media servers wait for the progress sync switch.
            Assert.IsTrue((await sync.ExecuteAsync<UpdateResult>(plex, default)).Success);
            Assert.AreEqual(3L, await host.ScalarAsync("SELECT count(*) FROM \"WorkExternalIdentities\" WHERE \"Namespace\" = 'plex'"));
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"Works\" WHERE \"CanonicalTitle\" = 'Plex Only'"));
            await Assert.ThrowsExactlyAsync<System.Security.SecurityException>(() => sync.ExecuteAsync<UpdateResult>(new ProviderSyncParametersV1(ProviderSyncType.Jellyfin), default));

            // A pass that could not read every library unlinks nothing, however little Plex now lists.
            usenet.PlexMovies = """{"MediaContainer":{"totalSize":1,"Metadata":[{"ratingKey":"11","title":"Example Movie","year":2020,"Guid":[{"id":"tmdb://603"}]}]}}""";
            usenet.PlexShowsFail = true;
            await Assert.ThrowsExactlyAsync<ServiceUnavailableException>(() => sync.ExecuteAsync<UpdateResult>(plex, default));
            Assert.AreEqual(3L, await host.ScalarAsync("SELECT count(*) FROM \"WorkExternalIdentities\" WHERE \"Namespace\" = 'plex'"));

            // The complete pass unlinks what Plex no longer has; the Work stays.
            usenet.PlexShowsFail = false;
            Assert.IsTrue((await sync.ExecuteAsync<UpdateResult>(plex, default)).Success);
            Assert.AreEqual(2L, await host.ScalarAsync("SELECT count(*) FROM \"WorkExternalIdentities\" WHERE \"Namespace\" = 'plex'"));
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"Works\" WHERE \"CanonicalTitle\" = 'Plex Only'"));
        }

        [TestMethod]
        public async Task Razor_WantedSearchAndConnections_RenderRealResults()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet, razor: true);
            var wantedId = await CreateWantedMovieAsync(host);

            // A download client opened at the indexers' address leads to the External clients page, which shows it.
            using var moved = await host.SendAsync(HttpMethod.Get, "/Admin/Acquisition?AcquisitionConnectionId=2");
            Assert.AreEqual(HttpStatusCode.Redirect, moved.StatusCode);
            Assert.AreEqual("/Admin/Downloads/Clients?AcquisitionConnectionId=2", moved.Headers.Location!.OriginalString);
            using var connections = await host.SendAsync(HttpMethod.Get, "/Admin/Downloads/Clients?AcquisitionConnectionId=2");
            var html = await connections.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, connections.StatusCode, html);
            StringAssert.Contains(html, "Path reported by the client");
            Assert.IsFalse(html.Contains(FakeUsenet.ClientKey, StringComparison.Ordinal));

            // The search form renders every candidate with its decision.
            var workOfWanted = (long)(await host.ScalarAsync("SELECT \"WorkId\" FROM \"WantedItems\" WHERE \"Id\" = " + wantedId))!;
            using var page = await host.SendAsync(HttpMethod.Get, "/Admin/Works/" + workOfWanted);
            html = await page.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, page.StatusCode, html);
            StringAssert.Contains(html, "href=\"/Admin/Wanted/" + wantedId + "/Search\"");
            using var searchPage = await host.SendAsync(HttpMethod.Get, "/Admin/Wanted/" + wantedId + "/Search");
            html = await searchPage.Content.ReadAsStringAsync();
            StringAssert.Contains(html, "action=\"/Admin/Wanted/" + wantedId + "/Search?handler=Search\"");
            using var searched = await host.SendAsync(HttpMethod.Post, "/Admin/Wanted/" + wantedId + "/Search?handler=Search",
                new Dictionary<string, string> { ["__RequestVerificationToken"] = LibraryTests.Token(html) });
            html = await searched.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, searched.StatusCode, html);
            StringAssert.Contains(html, Feature);
            StringAssert.Contains(html, "Different title");
            StringAssert.Contains(html, "In queue");

            // The links open the same search as a dialog: its panel lists the sources, and each source answers on its own request with its rows.
            using var workPage = await host.SendAsync(HttpMethod.Get, "/Admin/Works/" + workOfWanted);
            StringAssert.Contains(await workPage.Content.ReadAsStringAsync(), "data-search-dialog");
            using var dialog = await host.SendAsync(HttpMethod.Get, "/Admin/Wanted/" + wantedId + "/Search?handler=Dialog&returnUrl=%2FAdmin%2FWorks%2F" + workOfWanted);
            var fragment = await dialog.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, dialog.StatusCode, fragment);
            StringAssert.Contains(fragment, "data-search-panel");
            StringAssert.Contains(fragment, "data-return-url=\"/Admin/Works/" + workOfWanted + "\"");
            StringAssert.Contains(fragment, "data-filter=\"title\"");
            StringAssert.Contains(fragment, "data-multi=\"quality\"");
            StringAssert.Contains(fragment, "data-filter=\"decision\"");
            var indexerId = await host.ScalarAsync("SELECT \"Id\" FROM \"AcquisitionConnections\" WHERE \"AcquisitionConnectionTypeId\" = 1 ORDER BY \"Id\" LIMIT 1");
            StringAssert.Contains(fragment, "data-source=\"" + indexerId + "\"");
            using var source = await host.SendAsync(HttpMethod.Post, "/Admin/Wanted/" + wantedId + "/Search?handler=Source&connectionId=" + indexerId,
                new Dictionary<string, string> { ["__RequestVerificationToken"] = LibraryTests.Token(html) });
            var rows = await source.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, source.StatusCode, rows);
            StringAssert.Contains(rows, "data-state=\"done\"");
            StringAssert.Contains(rows, Feature);
            StringAssert.Contains(rows, "name=\"overridesRejection\" value=\"true\"");
            StringAssert.Contains(rows, "data-title=\"");
            StringAssert.Contains(rows, "data-quality=\"");
            StringAssert.Contains(rows, "data-decision=\"");

            // A source that is not one of the list answers as failed, never as an empty list.
            using var unknown = await host.SendAsync(HttpMethod.Post, "/Admin/Wanted/" + wantedId + "/Search?handler=Source&connectionId=999999",
                new Dictionary<string, string> { ["__RequestVerificationToken"] = LibraryTests.Token(html) });
            StringAssert.Contains(await unknown.Content.ReadAsStringAsync(), "data-state=\"failed\"");
        }

        [TestMethod]
        public Task Series_TmdbImportSeasonPackAndEpisodes_CompleteOnlyWhenAllAiredEpisodesExist() => SeriesPackAndEpisodesAsync(chosenByHand: false);

        // A pack a person picked is not marked as an automatic import's: its files are never removed beside present ones.
        [TestMethod]
        public Task Series_SeasonPackChosenByHand_IsNotMarkedAsAnAutomaticPack() => SeriesPackAndEpisodesAsync(chosenByHand: true);

        private static async Task SeriesPackAndEpisodesAsync(bool chosenByHand)
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet { Results = FakeUsenet.SeriesResults };
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet, razor: true);
            await host.Fixture.RunSqlAsync("UPDATE \"LibraryRoots\" SET \"MediaTypeId\" = 2");

            // Without a key TheTVDB's series search is unavailable; the keys are stored write-only.
            var search = new SearchMetadataDataV1(MediaType.Series, "Example Show");
            using var unavailable = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/metadata/search", search);
            Assert.AreEqual(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
            var tmdb = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"Providers\" WHERE \"Key\" = 'tmdb'"))!;
            using var saved = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/providers/" + tmdb + "/secret", new SaveProviderSecretDataV1(FakeUsenet.TmdbToken));
            await SaveTvdbKeyAsync(host);
            Assert.AreEqual(HttpStatusCode.OK, saved.StatusCode, await saved.Content.ReadAsStringAsync());
            using var providers = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/providers");
            Assert.IsFalse((await providers.Content.ReadAsStringAsync()).Contains(FakeUsenet.TmdbToken, StringComparison.Ordinal));

            using var found = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/metadata/search", search);
            Assert.AreEqual(HttpStatusCode.OK, found.StatusCode, await found.Content.ReadAsStringAsync());
            var result = (await found.Content.ReadFromJsonAsync<BaseDataList<MetadataSearchResultV1>>())!.Single();
            Assert.AreEqual(2020, result.ReleaseYear);
            Assert.IsNull(result.WorkId);

            // Import maps identities and the episode catalog; a repeat updates the same Work.
            Assert.AreEqual(("tvdb", "81189"), (result.Namespace, result.ExternalId));
            using var imported = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works/metadata", new ImportMetadataWorkDataV1(MediaType.Series, result.ExternalId, null, result.Namespace));
            Assert.AreEqual(HttpStatusCode.OK, imported.StatusCode, await imported.Content.ReadAsStringAsync());
            var work = (await imported.Content.ReadFromJsonAsync<WorkDetailsV1>())!;
            using var again = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works/metadata", new ImportMetadataWorkDataV1(MediaType.Series, result.ExternalId, null, result.Namespace));
            Assert.AreEqual(work.Id, (await again.Content.ReadFromJsonAsync<WorkDetailsV1>())!.Id);
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"Works\""));
            Assert.AreEqual(3L, await host.ScalarAsync("SELECT count(*) FROM \"WorkExternalIdentities\""));
            Assert.AreEqual(6L, await host.ScalarAsync("SELECT count(*) FROM \"WorkUnits\" WHERE \"WorkUnitTypeId\" = 2"));

            // TheTVDB names the structure only: no episode credits.
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"People\""));
            Assert.AreEqual("Beispiel Serie", await host.ScalarAsync("SELECT \"Title\" FROM \"WorkTitles\" WHERE \"Title\" <> 'Example Show'"));

            // Viewers see the seasons, specials last, and each episode with its still, summary, length and state.
            using var seasonsRead = await host.SendAsync(HttpMethod.Get, "/api/v1/works/" + work.Id + "/seasons");
            Assert.AreEqual(HttpStatusCode.OK, seasonsRead.StatusCode, await seasonsRead.Content.ReadAsStringAsync());
            var seasonList = (await seasonsRead.Content.ReadFromJsonAsync<BaseDataList<WorkSeasonV1>>())!;
            CollectionAssert.AreEqual(new[] { 1, 2, 0 }, seasonList.Select(season => season.SeasonNumber).ToArray());
            Assert.AreEqual((3, 0, (string?)null), (seasonList[0].EpisodeCount, seasonList[0].AvailableCount, seasonList[0].ImageUrl));
            using var episodesRead = await host.SendAsync(HttpMethod.Get, "/api/v1/works/" + work.Id + "/seasons/1/episodes");
            var first = (await episodesRead.Content.ReadFromJsonAsync<BaseDataList<WorkEpisodeV1>>())![0];
            Assert.AreEqual(("One", (string?)null, (string?)null, (int?)42, MediaStateType.NotRequested),
                (first.Title, first.Overview, first.ImageUrl, first.RuntimeMinutes, first.MediaStateTypeId));
            using var laterRead = await host.SendAsync(HttpMethod.Get, "/api/v1/works/" + work.Id + "/seasons/2/episodes");
            Assert.IsTrue((await laterRead.Content.ReadFromJsonAsync<BaseDataList<WorkEpisodeV1>>())![1].IsUpcoming);

            // The details page lists the seasons beside the episodes of the chosen one.
            using var details = await host.SendAsync(HttpMethod.Get, "/Details/" + work.Id);
            var detailsHtml = await details.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, details.StatusCode, detailsHtml);
            using var episodesTab = await host.SendAsync(HttpMethod.Get, "/Details/" + work.Id + "?tab=episodes");
            var episodesHtml = await episodesTab.Content.ReadAsStringAsync();
            StringAssert.Contains(episodesHtml, "href=\"/Details/" + work.Id + "?tab=episodes&amp;season=2\"");
            StringAssert.Contains(detailsHtml, "S01 E01");
            using var later = await host.SendAsync(HttpMethod.Get, "/Details/" + work.Id + "?season=2");
            StringAssert.Contains(await later.Content.ReadAsStringAsync(), "Upcoming");

            // A fully aired season comes as a pack, the aired episode of the running season alone.
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "AcquisitionRequests" ("Id", "WorkId", "RequestedByProfileId", "RequestedByAccountId", "UiLocaleId", "AcquisitionRequestStatusTypeId", "DecidedByAccountId", "DecidedAt")
                VALUES (500, {work.Id}, 202, 42, 1, 2, 41, now());
                INSERT INTO "WantedItems" ("Id", "WorkId") VALUES (600, {work.Id});
                INSERT INTO "RequestTargets" ("AcquisitionRequestId", "WantedItemId") VALUES (500, 600);
                """);
            await RunAsync<SearchDueWantedV1>(host);
            CollectionAssert.AreEquivalent(new[] { "https://indexer.example.test/getnzb/s1", "https://indexer.example.test/getnzb/s2e1" }, usenet.Grabbed);
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"AcquisitionReleases\" WHERE \"ParentUnitNumber\" = 1 AND \"UnitStart\" IS NULL"));
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"AcquisitionReleases\" WHERE \"ParentUnitNumber\" = 2 AND \"UnitStart\" = 1 AND \"UnitEnd\" = 1"));

            // Claimed episodes are not searched again.
            await host.Fixture.RunSqlAsync("UPDATE \"WantedItems\" SET \"NextSearchAt\" = NULL");
            await RunAsync<SearchDueWantedV1>(host);
            Assert.AreEqual(2, usenet.Grabbed.Count);

            // The pack imports into the existing TMDB episodes; the request waits for season 2.
            var pack = Path.Combine(downloads.Path, "Example.Show.S01.1080p.WEB-DL.H264-GRP");
            Directory.CreateDirectory(pack);
            foreach (var episode in new[] { 1, 2, 3 })
            {
                File.WriteAllText(Path.Combine(pack, $"Example.Show.S01E0{episode}.1080p.WEB-DL.H264-GRP.mkv"), new string('x', 1000 + episode));
            }

            usenet.History = """{"history":{"slots":[{"nzo_id":"SABnzbd_nzo_1","name":"Pack","status":"Completed","storage":"/downloads/Example.Show.S01.1080p.WEB-DL.H264-GRP"}]}}""";

            // The searches that ran by themselves marked nothing; a person's pick does.
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"AcquisitionReleases\" WHERE \"IsChosenByHand\""));
            if (chosenByHand)
            {
                await host.Fixture.RunSqlAsync("UPDATE \"AcquisitionReleases\" SET \"IsChosenByHand\" = TRUE WHERE \"UnitStart\" IS NULL");
            }

            await RunAsync<MonitorDownloadsV1>(host);
            Assert.IsTrue(File.Exists(Path.Combine(storage.Path, "1", "Movies", "Example Show", "Season 01", "Example Show - S01E03 [WEBDL-1080p].mkv")));
            Assert.AreEqual(3L, await host.ScalarAsync("SELECT count(*) FROM \"MediaAssets\" WHERE \"WorkUnitId\" IS NOT NULL"));
            Assert.AreEqual(6L, await host.ScalarAsync("SELECT count(*) FROM \"WorkUnits\" WHERE \"WorkUnitTypeId\" = 2"));
            Assert.AreEqual((short)4, await host.ScalarAsync("SELECT \"AcquisitionRequestStatusTypeId\" FROM \"AcquisitionRequests\""));
            // Its videos wait for their comparison as a pack's.
            Assert.AreEqual(chosenByHand ? 0L : 3L, await host.ScalarAsync("SELECT count(*) FROM \"PendingReplacements\" WHERE \"IsFromCollection\""));

            var single = Path.Combine(downloads.Path, "Example.Show.S02E01.1080p.WEB-DL.H264-GRP");
            Directory.CreateDirectory(single);
            File.WriteAllText(Path.Combine(single, "Example.Show.S02E01.1080p.WEB-DL.H264-GRP.mkv"), new string('x', 2000));
            usenet.History = """{"history":{"slots":[{"nzo_id":"SABnzbd_nzo_2","name":"Episode","status":"Completed","storage":"/downloads/Example.Show.S02E01.1080p.WEB-DL.H264-GRP"}]}}""";
            await RunAsync<MonitorDownloadsV1>(host);
            Assert.AreEqual((short)6, await host.ScalarAsync("SELECT \"AcquisitionRequestStatusTypeId\" FROM \"AcquisitionRequests\""));
            Assert.AreEqual(chosenByHand ? 4L : 1L, await host.ScalarAsync("SELECT count(*) FROM \"PendingReplacements\" WHERE NOT \"IsFromCollection\""));
            using var wantedRead = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/wanted/600");
            Assert.IsTrue((await wantedRead.Content.ReadFromJsonAsync<WantedDetailsV1>())!.HasMedia);

            // Manual search can target one episode; the release it came from is already in the library.
            using var manual = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/wanted/600/search", new SearchWantedDataV1(2, 1));
            var candidates = (await manual.Content.ReadFromJsonAsync<BaseDataList<WantedReleaseCandidateV1>>())!.ToArray();
            var installedEpisode = candidates.Single(candidate => candidate.Title == "Example.Show.S02E01.1080p.WEB-DL.H264-GRP");
            Assert.AreEqual("AlreadyInLibrary", installedEpisode.ReasonCode);
            Assert.AreEqual(ReleaseDecisionType.ManualReview, installedEpisode.ReleaseDecisionTypeId);
            Assert.AreEqual("WrongSeason", candidates.Single(candidate => candidate.Title == "Example.Show.S01E01.1080p.WEB-DL.H264-GRP").ReasonCode);
        }

        // A long series stays light: its rows' actions share the page's one form, so the page carries a handful of forms and tokens however many episodes it lists.
        [TestMethod]
        public async Task WorkPage_ALongSeries_CarriesOneFormForItsRows()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet { Results = FakeUsenet.SeriesResults };
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet, razor: true);
            await host.Fixture.RunSqlAsync("UPDATE \"LibraryRoots\" SET \"MediaTypeId\" = 2");
            var tmdb = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"Providers\" WHERE \"Key\" = 'tmdb'"))!;
            using var saved = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/providers/" + tmdb + "/secret", new SaveProviderSecretDataV1(FakeUsenet.TmdbToken));
            await SaveTvdbKeyAsync(host);
            using var imported = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works/metadata", new ImportMetadataWorkDataV1(MediaType.Series, "1399"));
            var work = (await imported.Content.ReadFromJsonAsync<WorkDetailsV1>())!;
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "AcquisitionRequests" ("Id", "WorkId", "RequestedByProfileId", "RequestedByAccountId", "UiLocaleId", "AcquisitionRequestStatusTypeId", "DecidedByAccountId", "DecidedAt")
                VALUES (500, {work.Id}, 202, 42, 1, 2, 41, now());
                INSERT INTO "WantedItems" ("Id", "WorkId") VALUES (600, {work.Id});
                INSERT INTO "RequestTargets" ("AcquisitionRequestId", "WantedItemId") VALUES (500, 600);
                INSERT INTO "WorkUnits" ("WorkId", "ParentWorkUnitId", "WorkUnitTypeId", "Number", "ReleasedOn")
                SELECT {work.Id}, season."Id", 2, 100 + episode, current_date - episode
                FROM "WorkUnits" AS season CROSS JOIN generate_series(1, 200) AS episode
                WHERE season."WorkId" = {work.Id} AND season."WorkUnitTypeId" = 1 AND season."Number" = 1;
                """);

            using var page = await host.SendAsync(HttpMethod.Get, "/Admin/Works/" + work.Id);
            var html = await page.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, page.StatusCode, html);
            Assert.IsTrue(System.Text.RegularExpressions.Regex.Matches(html, "work-switch").Count >= 400, "The episodes' switches are missing.");
            var forms = System.Text.RegularExpressions.Regex.Matches(html, "<form[ >]").Count;
            var tokens = System.Text.RegularExpressions.Regex.Matches(html, "__RequestVerificationToken").Count;
            Console.WriteLine($"work page of {200 + 2} episodes: {html.Length / 1024} KB, {forms} forms, {tokens} tokens");
            Assert.IsTrue(forms < 20 && tokens < 20, $"The page carries {forms} forms and {tokens} tokens.");
        }

        [TestMethod]
        public async Task Monitoring_SpecialsStartOff_ASeasonSwitchesItsEpisodes_NewUnitsFollowTheTarget()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet { Results = FakeUsenet.SeriesResults };
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet, razor: true);
            await host.Fixture.RunSqlAsync("UPDATE \"LibraryRoots\" SET \"MediaTypeId\" = 2");
            var tmdb = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"Providers\" WHERE \"Key\" = 'tmdb'"))!;
            using var saved = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/providers/" + tmdb + "/secret", new SaveProviderSecretDataV1(FakeUsenet.TmdbToken));
            await SaveTvdbKeyAsync(host);
            using var imported = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works/metadata", new ImportMetadataWorkDataV1(MediaType.Series, "1399"));
            var work = (await imported.Content.ReadFromJsonAsync<WorkDetailsV1>())!;
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "AcquisitionRequests" ("Id", "WorkId", "RequestedByProfileId", "RequestedByAccountId", "UiLocaleId", "AcquisitionRequestStatusTypeId", "DecidedByAccountId", "DecidedAt")
                VALUES (500, {work.Id}, 202, 42, 1, 2, 41, now());
                INSERT INTO "WantedItems" ("Id", "WorkId") VALUES (600, {work.Id});
                INSERT INTO "RequestTargets" ("AcquisitionRequestId", "WantedItemId") VALUES (500, 600);
                """);

            // The list holds seasons with their counts; specials start unmonitored, every other episode monitored.
            async Task<WantedUnitV1[]> UnitsAsync(string query)
            {
                using var listed = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/wanted/600/units" + query);
                Assert.AreEqual(HttpStatusCode.OK, listed.StatusCode, await listed.Content.ReadAsStringAsync());
                return (await listed.Content.ReadFromJsonAsync<BaseDataList<WantedUnitV1>>())!.ToArray();
            }
            var units = await UnitsAsync("");
            Assert.IsTrue(units.All(unit => unit.WorkUnitTypeId == WorkUnitType.Season));
            var seasons = units.ToDictionary(unit => (int)unit.Number);
            Assert.AreEqual(0, seasons[0].MonitoredEpisodes);
            Assert.IsTrue(seasons[0].Episodes > 0);
            Assert.IsTrue(units.Where(unit => unit.Number > 0).All(unit => unit.MonitoredEpisodes == unit.Episodes));
            var episodes = await UnitsAsync("?seasonId=" + seasons[1].Id);
            Assert.IsTrue(episodes.Where(unit => unit.WorkUnitTypeId == WorkUnitType.Episode).All(unit => unit.ParentWorkUnitId == seasons[1].Id && unit.IsMonitored));

            // Season 1 off: only season 2's aired episode is searched.
            using var off = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/wanted/600/units/" + seasons[1].Id, new UpdateWantedUnitDataV1(false));
            Assert.AreEqual(HttpStatusCode.OK, off.StatusCode, await off.Content.ReadAsStringAsync());
            Assert.AreEqual(0L, await host.ScalarAsync($"SELECT count(*) FROM \"WorkUnits\" WHERE \"ParentWorkUnitId\" = {seasons[1].Id} AND \"IsMonitored\""));
            await RunAsync<SearchDueWantedV1>(host);
            CollectionAssert.AreEqual(new[] { "https://indexer.example.test/getnzb/s2e1" }, usenet.Grabbed);
            Assert.AreEqual(false, await host.ScalarAsync("SELECT \"NextSearchAt\" IS NULL FROM \"WantedItems\" WHERE \"Id\" = 600"));

            // The target's page shows the same and switches an episode back on; each row searches on its own.
            var workId = (long)(await host.ScalarAsync("SELECT \"WorkId\" FROM \"WantedItems\" WHERE \"Id\" = 600"))!;
            using var tab = await host.SendAsync(HttpMethod.Get, "/Admin/Works/" + workId);
            var html = await tab.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, tab.StatusCode, html);
            StringAssert.Contains(html, "Season 1");
            StringAssert.Contains(html, "Not monitored");
            StringAssert.Contains(html, "Search monitored episodes of this season");
            StringAssert.Contains(html, "Interactive search");
            var episode = episodes.First(unit => unit.WorkUnitTypeId == WorkUnitType.Episode);
            var other = episodes.Last(unit => unit.WorkUnitTypeId == WorkUnitType.Episode);
            using var on = await host.SendAsync(HttpMethod.Post, "/Admin/Works/" + workId + "?handler=Unit&workUnitId=" + episode.Id,
                new Dictionary<string, string> { ["__RequestVerificationToken"] = LibraryTests.Token(html), ["IsMonitored"] = "True" });
            Assert.AreEqual(HttpStatusCode.Redirect, on.StatusCode, await on.Content.ReadAsStringAsync());
            StringAssert.Contains(on.Headers.Location!.OriginalString, "/Admin/Works/" + workId);
            Assert.AreEqual(true, await host.ScalarAsync($"SELECT \"IsMonitored\" FROM \"WorkUnits\" WHERE \"Id\" = {episode.Id}"));
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"NextSearchAt\" IS NULL FROM \"WantedItems\" WHERE \"Id\" = 600"), "Switching on searches in the next cycle.");
            using var partly = await host.SendAsync(HttpMethod.Get, "/Admin/Works/" + workId);
            StringAssert.Contains(await partly.Content.ReadAsStringAsync(), "Not monitored");

            // A row's actions are buttons of the page's one form, each with its own address: the page carries a handful of tokens, not three for every row, and the address alone
            // (no values of its own) switches the episode off again.
            StringAssert.Contains(html, "id=\"work-actions\"");
            StringAssert.Contains(html, "Deferred.entry", "The Files tab loads its list with this script; tabs swap in place, so every tab of the page carries it.");
            StringAssert.Contains(html, "formaction=\"/Admin/Works/" + workId + "?handler=Unit&amp;workUnitId=" + episode.Id + "&amp;isMonitored=");
            Assert.IsTrue(System.Text.RegularExpressions.Regex.Matches(html, "__RequestVerificationToken").Count < 12, "The page carries a token for every row.");
            using var viaButton = await host.SendAsync(HttpMethod.Post, "/Admin/Works/" + workId + "?handler=Unit&workUnitId=" + episode.Id + "&isMonitored=false",
                new Dictionary<string, string> { ["__RequestVerificationToken"] = LibraryTests.Token(html) });
            Assert.AreEqual(HttpStatusCode.Redirect, viaButton.StatusCode, await viaButton.Content.ReadAsStringAsync());
            Assert.AreEqual(false, await host.ScalarAsync($"SELECT \"IsMonitored\" FROM \"WorkUnits\" WHERE \"Id\" = {episode.Id}"));

            // A unit of another Work is not reachable through this target and stays untouched.
            var foreignId = (long)(await host.ScalarAsync($"""
                WITH other AS (INSERT INTO "Works" ("MediaTypeId", "CanonicalTitle") VALUES (2, 'Other') RETURNING "Id")
                INSERT INTO "WorkUnits" ("WorkId", "WorkUnitTypeId", "Number") SELECT "Id", 1, 1 FROM other RETURNING "Id";
                """))!;
            using var foreign = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/wanted/600/units/" + foreignId, new UpdateWantedUnitDataV1(false));
            Assert.AreEqual(HttpStatusCode.NotFound, foreign.StatusCode);
            Assert.AreEqual(true, await host.ScalarAsync($"SELECT \"IsMonitored\" FROM \"WorkUnits\" WHERE \"Id\" = {foreignId}"));

            // New units follow the target's choice: not monitored once it is switched off.
            var version = (long)(await host.ScalarAsync("SELECT \"Version\" FROM \"WantedItems\""))!;
            using var updated = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/wanted/600", new UpdateWantedDataV1(false, version, monitorsNewUnits: false));
            Assert.AreEqual(HttpStatusCode.OK, updated.StatusCode, await updated.Content.ReadAsStringAsync());
            using var detail = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/wanted/600");
            Assert.IsFalse((await detail.Content.ReadFromJsonAsync<WantedDetailsV1>())!.MonitorsNewUnits);
            await host.Fixture.RunSqlAsync($"DELETE FROM \"WorkUnits\" WHERE \"ParentWorkUnitId\" = {seasons[2].Id} AND \"Number\" = 2");
            using var refreshed = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works/metadata", new ImportMetadataWorkDataV1(MediaType.Series, "1399"));
            Assert.AreEqual(HttpStatusCode.OK, refreshed.StatusCode, await refreshed.Content.ReadAsStringAsync());
            Assert.AreEqual(false, await host.ScalarAsync($"SELECT \"IsMonitored\" FROM \"WorkUnits\" WHERE \"ParentWorkUnitId\" = {seasons[2].Id} AND \"Number\" = 2"));
            Assert.AreEqual(true, await host.ScalarAsync($"SELECT \"IsMonitored\" FROM \"WorkUnits\" WHERE \"ParentWorkUnitId\" = {seasons[2].Id} AND \"Number\" = 1"));
            Assert.AreEqual(false, await host.ScalarAsync($"SELECT \"IsMonitored\" FROM \"WorkUnits\" WHERE \"Id\" = {other.Id}"), "A refresh keeps the owner's choice.");
        }

        [TestMethod]
        public async Task Indexers_RateLimitedWithRetryAfter_RestForTheWaitTheyAskedFor()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet);
            using var created = await host.SendAsync(HttpMethod.Post, Connections,
                new SaveAcquisitionConnectionDataV1("Limited", AcquisitionConnectionType.Newznab, "https://limited.example.test/", FakeUsenet.IndexerKey, true, 20, [], null, null, null));
            Assert.AreEqual(HttpStatusCode.OK, created.StatusCode, await created.Content.ReadAsStringAsync());
            var wantedId = await CreateWantedMovieAsync(host);

            // The first search is refused with a Retry-After of two hours: the backoff lasts that long, not five minutes.
            using var searched = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/wanted/" + wantedId + "/search", new SearchWantedDataV1());
            Assert.AreEqual(HttpStatusCode.OK, searched.StatusCode, await searched.Content.ReadAsStringAsync());
            Assert.AreEqual(1, await host.ScalarAsync("SELECT \"FailureCount\" FROM \"AcquisitionConnections\" WHERE \"Name\" = 'Limited'"));
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"RetryAt\" > now() + interval '110 minutes' FROM \"AcquisitionConnections\" WHERE \"Name\" = 'Limited'"));

            // Automatic searches leave it alone until then.
            int Asked() { lock (usenet.IndexerHosts) return usenet.IndexerHosts.Count(asked => asked == "limited.example.test"); }
            var before = Asked();
            await RunAsync<SearchDueWantedV1>(host);
            Assert.AreEqual(before, Asked());
        }

        // The manual search asks one listed source at a time; what the sources found adds up, a rejected release is taken only on purpose, and Start now puts the download first.
        [TestMethod]
        public async Task ManualSearch_OneSourceAtATime_MergesOffersAndTakesRejectedReleasesOnlyWithOverride()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet);
            foreach (var data in new[]
            {
                new SaveAcquisitionConnectionDataV1("Open", AcquisitionConnectionType.Newznab, "https://open.example.test/", null, true, 20, [], null, null, null),
                new SaveAcquisitionConnectionDataV1("Books", AcquisitionConnectionType.Newznab, "https://books.example.test/", FakeUsenet.IndexerKey, true, 20, [7020], null, null, null,
                    mediaTypeIds: [(int)MediaType.Book])
            })
            {
                using var created = await host.SendAsync(HttpMethod.Post, Connections, data);
                Assert.AreEqual(HttpStatusCode.OK, created.StatusCode, await created.Content.ReadAsStringAsync());
            }

            int Asked(string name)
            {
                lock (usenet.IndexerHosts) return usenet.IndexerHosts.Count(asked => asked == name + ".example.test");
            }

            async Task<HttpResponseMessage> GrabAsync(long wantedId, WantedReleaseCandidateV1 candidate, bool startsNow = false, bool overridesRejection = false) =>
                await host.SendAsync(HttpMethod.Post, "/api/v1/admin/wanted/" + wantedId + "/grab", new GrabWantedReleaseDataV1(candidate.CandidateId, startsNow, overridesRejection));

            // The list names the sources that serve a film, not the one for books.
            var wantedId = await CreateWantedMovieAsync(host);
            using var listed = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/wanted/" + wantedId + "/search/sources", new SearchWantedDataV1());
            Assert.AreEqual(HttpStatusCode.OK, listed.StatusCode, await listed.Content.ReadAsStringAsync());
            var sources = (await listed.Content.ReadFromJsonAsync<BaseDataList<WantedSearchSourceV1>>())!;
            CollectionAssert.AreEquivalent(new[] { "Indexer", "Open" }, sources.Select(source => source.Name).ToArray());

            // One request asks one source: only its host is asked and only its releases come back. A source outside the list is refused.
            async Task<WantedReleaseCandidateV1[]> SearchAsync(WantedSearchSourceV1 source)
            {
                using var searched = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/wanted/" + wantedId + "/search", new SearchWantedDataV1(null, null, null, source.Id));
                Assert.AreEqual(HttpStatusCode.OK, searched.StatusCode, await searched.Content.ReadAsStringAsync());
                return (await searched.Content.ReadFromJsonAsync<BaseDataList<WantedReleaseCandidateV1>>())!.ToArray();
            }

            var indexer = sources.Single(source => source.Name == "Indexer");
            var open = sources.Single(source => source.Name == "Open");
            var fromIndexer = await SearchAsync(indexer);
            Assert.AreEqual((0, true), (Asked("open"), Asked("indexer") > 0));
            Assert.IsTrue(fromIndexer.All(candidate => candidate.ConnectionName == "Indexer"));
            Assert.IsTrue(fromIndexer.All(candidate => candidate.ReleaseProtocolId == ReleaseProtocol.Usenet), "The candidates name how they are fetched, for the filter.");
            var fromOpen = await SearchAsync(open);
            Assert.IsTrue(fromOpen.All(candidate => candidate.ConnectionName == "Open"));
            var books = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"AcquisitionConnections\" WHERE \"Name\" = 'Books'"))!;
            using var outside = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/wanted/" + wantedId + "/search", new SearchWantedDataV1(null, null, null, books));
            Assert.AreEqual(HttpStatusCode.BadRequest, outside.StatusCode);
            StringAssert.Contains(await outside.Content.ReadAsStringAsync(), "source_not_available");

            // A rejected release is taken only when the person overrides the rejection; without it the request says why.
            var rejected = fromIndexer.First(candidate => candidate.ReleaseDecisionTypeId == ReleaseDecisionType.Rejected);
            using var refused = await GrabAsync(wantedId, rejected);
            Assert.AreEqual(HttpStatusCode.BadRequest, refused.StatusCode);
            StringAssert.Contains(await refused.Content.ReadAsStringAsync(), "release_rejected");
            Assert.AreEqual(0, usenet.Grabbed.Count);
            using var overridden = await GrabAsync(wantedId, rejected, startsNow: true, overridesRejection: true);
            Assert.AreEqual(HttpStatusCode.OK, overridden.StatusCode, await overridden.Content.ReadAsStringAsync());
            Assert.IsTrue((await overridden.Content.ReadFromJsonAsync<GrabWantedReleaseResultV1>())!.IsPrioritized);
            Assert.AreEqual(1, usenet.Grabbed.Count);

            // Start now put the download first at its client; a normal grab would not have.
            CollectionAssert.Contains(usenet.Commands, "queue:priority:SABnzbd_nzo_1:2");
            Assert.AreEqual((short)4, await host.ScalarAsync("SELECT \"DownloadPriorityTypeId\" FROM \"Operations\" WHERE \"OperationTypeId\" = 2"));

            // The search of the second source did not replace the first one's releases: both are still known (a film already downloading answers in_use, not outdated).
            foreach (var candidate in new[] { fromIndexer.First(item => item.ReleaseDecisionTypeId != ReleaseDecisionType.Rejected), fromOpen.First(item => item.ReleaseDecisionTypeId != ReleaseDecisionType.Rejected) })
            {
                using var taken = await GrabAsync(wantedId, candidate);
                Assert.AreEqual(HttpStatusCode.BadRequest, taken.StatusCode);
                StringAssert.Contains(await taken.Content.ReadAsStringAsync(), "in_use");
            }
        }

        [TestMethod]
        public async Task Indexers_AFailingOneBacksOffWhileOthersSearch_ScopeManualOnlyLimitsAndKeylessHold()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet, razor: true);
            foreach (var data in new[]
            {
                new SaveAcquisitionConnectionDataV1("Open", AcquisitionConnectionType.Newznab, "https://open.example.test/", null, true, 20, [], null, null, null),
                new SaveAcquisitionConnectionDataV1("Broken", AcquisitionConnectionType.Newznab, "https://broken.example.test/", FakeUsenet.IndexerKey, true, 20, [], null, null, null),
                new SaveAcquisitionConnectionDataV1("Books", AcquisitionConnectionType.Newznab, "https://books.example.test/", FakeUsenet.IndexerKey, true, 20, [7020, 7000, 7020], null, null, null,
                    mediaTypeIds: [(int)MediaType.Book]),
                new SaveAcquisitionConnectionDataV1("Manual", AcquisitionConnectionType.Newznab, "https://manual.example.test/", FakeUsenet.IndexerKey, true, 20, [], null, null, null,
                    searchesAutomatically: false)
            })
            {
                using var created = await host.SendAsync(HttpMethod.Post, Connections, data);
                Assert.AreEqual(HttpStatusCode.OK, created.StatusCode, await created.Content.ReadAsStringAsync());
            }

            // Limits and media scope belong to indexers only.
            using var refused = await host.SendAsync(HttpMethod.Post, Connections, new SaveAcquisitionConnectionDataV1("SAB 2", AcquisitionConnectionType.Sabnzbd, "https://sab2.example.test",
                FakeUsenet.ClientKey, true, 10, [], null, null, null, queryLimit: 5));
            Assert.AreEqual(HttpStatusCode.BadRequest, refused.StatusCode);

            int Asked(string name)
            {
                lock (usenet.IndexerHosts) return usenet.IndexerHosts.Count(asked => asked == name + ".example.test");
            }

            async Task<object?> ColumnAsync(string name, string column) =>
                await host.ScalarAsync($"SELECT \"{column}\" FROM \"AcquisitionConnections\" WHERE \"Name\" = '{name}'");

            // Addresses and sets are stored one way: no closing slash, sorted, each value once.
            Assert.AreEqual("https://books.example.test", await ColumnAsync("Books", "BaseUrl"));
            CollectionAssert.AreEqual(new[] { 7000, 7020 }, (int[])(await ColumnAsync("Books", "Categories"))!);

            // A manual search asks every indexer serving films, also manual-only and failing ones; the failure starts a backoff.
            var wantedId = await CreateWantedMovieAsync(host);
            using var searched = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/wanted/" + wantedId + "/search", new SearchWantedDataV1());
            Assert.AreEqual(HttpStatusCode.OK, searched.StatusCode, await searched.Content.ReadAsStringAsync());
            Assert.IsTrue(Asked("open") > 0 && Asked("manual") > 0 && Asked("broken") > 0);
            Assert.AreEqual(0, Asked("books"));
            Assert.AreEqual(1, await ColumnAsync("Broken", "FailureCount"));
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"RetryAt\" > now() + interval '50 seconds' FROM \"AcquisitionConnections\" WHERE \"Name\" = 'Broken'"));
            Assert.AreEqual(0, await ColumnAsync("Open", "FailureCount"));
            Assert.IsTrue((int)(await ColumnAsync("Open", "QueryCount"))! > 0);

            // The automatic search leaves out the backed-off and the manual-only indexer and still grabs.
            var (broken, manual) = (Asked("broken"), Asked("manual"));
            await RunAsync<SearchDueWantedV1>(host);
            Assert.AreEqual(1, usenet.Grabbed.Count);
            Assert.AreEqual((broken, manual), (Asked("broken"), Asked("manual")));

            // An exhausted query limit stops an indexer; an exhausted grab limit refuses the grab (once the first download has failed).
            await host.Fixture.RunSqlAsync("""
                UPDATE "Operations" SET "OperationStatusTypeId" = 4, "FinishedAt" = now(), "AttentionKey" = NULL, "AttentionUrl" = NULL, "SourceLinkUrl" = NULL WHERE "OperationStatusTypeId" IN (1, 2);
                UPDATE "AcquisitionConnections" SET "QueryLimit" = "QueryCount" WHERE "Name" = 'Open';
                UPDATE "AcquisitionConnections" SET "GrabLimit" = 1, "GrabCount" = 1, "CountedOn" = current_date WHERE "AcquisitionConnectionTypeId" = 1;
                """);
            var open = Asked("open");
            using var again = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/wanted/" + wantedId + "/search", new SearchWantedDataV1());
            Assert.AreEqual(open, Asked("open"));
            var candidate = (await again.Content.ReadFromJsonAsync<BaseDataList<WantedReleaseCandidateV1>>())!.First();
            using var limited = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/wanted/" + wantedId + "/grab", new GrabWantedReleaseDataV1(candidate.CandidateId));
            Assert.AreEqual(HttpStatusCode.ServiceUnavailable, limited.StatusCode, await limited.Content.ReadAsStringAsync());
            StringAssert.Contains(await limited.Content.ReadAsStringAsync(), "acquisition_limit_reached");

            // The administration shows the backoff and today's use.
            using var page = await host.SendAsync(HttpMethod.Get, "/Admin/Acquisition");
            var html = await page.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, page.StatusCode, html);
            StringAssert.Contains(html, "Failing, paused until");
            StringAssert.Contains(html, "1 / 1 ");

            // Editing the indexer ends its backoff.
            var brokenId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"AcquisitionConnections\" WHERE \"Name\" = 'Broken'"))!;
            using var edited = await host.SendAsync(HttpMethod.Put, Connections + "/" + brokenId,
                new SaveAcquisitionConnectionDataV1("Broken", AcquisitionConnectionType.Newznab, "https://broken.example.test/", null, true, 20, [], null, null, null));
            Assert.AreEqual(HttpStatusCode.OK, edited.StatusCode, await edited.Content.ReadAsStringAsync());
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"RetryAt\" IS NULL AND \"FailureCount\" = 0 FROM \"AcquisitionConnections\" WHERE \"Name\" = 'Broken'"));

            // An open indexer becomes a download client only with a key; the form names the field.
            var openId = (long)(await ColumnAsync("Open", "Id"))!;
            using var withoutKey = await host.SendAsync(HttpMethod.Put, Connections + "/" + openId,
                new SaveAcquisitionConnectionDataV1("Open", AcquisitionConnectionType.Sabnzbd, "https://open.example.test", null, true, 20, [], null, null, null));
            Assert.AreEqual(HttpStatusCode.BadRequest, withoutKey.StatusCode, await withoutKey.Content.ReadAsStringAsync());
            StringAssert.Contains(await withoutKey.Content.ReadAsStringAsync(), "required");

            // The offer of a removed indexer is stale, not over a limit.
            await host.Fixture.RunSqlAsync("DELETE FROM \"AcquisitionConnections\" WHERE \"Name\" = '" + candidate.ConnectionName + "'");
            using var stale = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/wanted/" + wantedId + "/grab", new GrabWantedReleaseDataV1(candidate.CandidateId));
            Assert.AreEqual(HttpStatusCode.BadRequest, stale.StatusCode, await stale.Content.ReadAsStringAsync());
            StringAssert.Contains(await stale.Content.ReadAsStringAsync(), "indexer_removed");
        }

        [TestMethod]
        public async Task WantedViews_ListMissingAndCutoffUnmetAsTheUpgradePolicyDecides()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, new FakeUsenet(), razor: true);
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (701, 1, 'Missing Film'), (702, 1, 'Low Film'), (703, 1, 'Good Film'), (704, 1, 'Paused Film'), (705, 1, 'Unknown Film');
                INSERT INTO "WantedItems" ("Id", "WorkId", "IsPaused") SELECT "Id", "Id", "Id" = 704 FROM "Works" WHERE "Id" BETWEEN 701 AND 705;
                INSERT INTO "WorkEditions" ("Id", "WorkId") SELECT "Id", "Id" FROM "Works" WHERE "Id" BETWEEN 702 AND 705;
                INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") SELECT "Id", "Id", "Id" FROM "Works" WHERE "Id" BETWEEN 702 AND 705;
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId") SELECT "Id", "Id", "Id", 1 FROM "Works" WHERE "Id" BETWEEN 702 AND 705;
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MediaAssetId", "QualityKey")
                    SELECT root."Id", 'Film ' || item.id || '.mkv', 1, now(), now(), item.id, item.quality
                    FROM (SELECT "Id" FROM "LibraryRoots" ORDER BY "Id" LIMIT 1) AS root, (VALUES (702, 'HDTV-720p'), (703, 'webdl-1080p'), (704, 'WEBDL-720p'), (705, NULL)) AS item (id, quality);
                """);

            async Task<string[]> ListAsync(WantedViewType view)
            {
                using var listed = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/wanted?pageSize=50&wantedViewTypeId=" + (int)view);
                Assert.AreEqual(HttpStatusCode.OK, listed.StatusCode, await listed.Content.ReadAsStringAsync());
                return (await listed.Content.ReadFromJsonAsync<PageResult<WantedDetailsV1>>())!.Items.Select(item => item.CanonicalTitle).Order().ToArray();
            }

            // Missing and paused targets leave the lists; the cutoff list is what the policy calls upgradable.
            CollectionAssert.AreEqual(new[] { "Missing Film" }, await ListAsync(WantedViewType.Missing));
            var definition = System.Text.Json.JsonSerializer.Deserialize<AcquisitionProfileDefinition>(
                (string)(await host.ScalarAsync("SELECT profile.\"Definition\"::text FROM \"AcquisitionProfiles\" AS profile JOIN \"AcquisitionProfileDefaults\" AS standard ON standard.\"AcquisitionProfileId\" = profile.\"Id\" WHERE standard.\"AcquisitionMediaKindId\" = 1"))!, AcquisitionSelectionLogic.DefinitionOptions)!;
            var profile = new QualityProfile("1", "Movies", definition.AllowedQualities, definition.QualityOrder, definition.UpgradeAllowed, definition.UpgradeCutoffQuality, null, null);
            var expected = new[] { ("Low Film", "HDTV-720p"), ("Good Film", "webdl-1080p"), ("Unknown Film", (string?)null) }
                .Where(film => UpgradePolicy.Assess(profile, film.Item2).State == UpgradeState.Upgradable).Select(film => film.Item1).Order().ToArray();
            CollectionAssert.AreEqual(new[] { "Low Film" }, expected);
            CollectionAssert.AreEqual(expected, await ListAsync(WantedViewType.CutoffUnmet));
            Assert.AreEqual(5, (await ListAsync(WantedViewType.All)).Length);

            using var counted = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/wanted/summary");
            Assert.AreEqual(HttpStatusCode.OK, counted.StatusCode);
            var summary = (await counted.Content.ReadFromJsonAsync<WantedSummaryV1>())!;
            Assert.AreEqual(5, summary.TotalCount);
            Assert.AreEqual(1, summary.MissingCount);
            Assert.AreEqual(expected.Length, summary.CutoffUnmetCount);
            Assert.AreEqual(1, summary.PausedCount);

            // The page's read gives each view's entries and the numbers as the list and the summary do, in one statement; an empty page keeps the numbers.
            foreach (var (view, number) in new[] { (WantedViewType.All, 1), (WantedViewType.Missing, 1), (WantedViewType.CutoffUnmet, 1), (WantedViewType.All, 2), (WantedViewType.All, 3) })
            {
                var query = "?page=" + number + "&pageSize=4&wantedViewTypeId=" + (int)view;
                using var listed = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/wanted" + query);
                using var combined = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/wanted/page" + query);
                Assert.AreEqual(HttpStatusCode.OK, combined.StatusCode, await combined.Content.ReadAsStringAsync());
                using var both = System.Text.Json.JsonDocument.Parse(await combined.Content.ReadAsStringAsync());
                using var list = System.Text.Json.JsonDocument.Parse(await listed.Content.ReadAsStringAsync());
                Assert.AreEqual(list.RootElement.GetProperty("items").GetRawText(), both.RootElement.GetProperty("entries").GetProperty("items").GetRawText(), view + " page " + number);
                Assert.AreEqual(System.Text.Json.JsonSerializer.Serialize(summary), System.Text.Json.JsonSerializer.Serialize(System.Text.Json.JsonSerializer.Deserialize<WantedSummaryV1>(both.RootElement.GetProperty("summary").GetRawText(), System.Text.Json.JsonSerializerOptions.Web)), view + " page " + number);
            }

            // The page offers the lists and keeps the chosen one; it reads the wanted targets once.
            var timings = host.Services.GetRequiredService<Jularr.Backend.Service.Core.ServiceTimings>();
            long Calls(string service) => timings.Read(1000).SingleOrDefault(timing => timing.Service == service)?.Count ?? 0;
            var (lists, summaries, pages) = (Calls("Admin/ReadWantedV1"), Calls("Admin/ReadWantedSummaryV1"), Calls("Admin/ReadWantedPageV1"));
            using var page = await host.SendAsync(HttpMethod.Get, "/Admin/Wanted?PageNumber=1&View=CutoffUnmet");
            var html = await page.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, page.StatusCode, html);
            Assert.AreEqual((lists, summaries, pages + 1), (Calls("Admin/ReadWantedV1"), Calls("Admin/ReadWantedSummaryV1"), Calls("Admin/ReadWantedPageV1")));
            StringAssert.Contains(html, "Cutoff unmet");
            StringAssert.Contains(html, "Below cutoff");
            StringAssert.Contains(html, "href=\"/Admin/Wanted/702\"");
            StringAssert.Contains(html, "View=CutoffUnmet&amp;handler=Pause&amp;wantedItemId=702");
            Assert.IsFalse(html.Contains("Good Film"));
        }

        [TestMethod]
        public async Task WantedViews_UnitAvailability_CountsOnlyMissingMonitoredReleasedUnits()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, new FakeUsenet());
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "Works" ("Id", "MediaTypeId", "MediaSubtypeId", "CanonicalTitle") VALUES
                    (701, 2, NULL, 'Complete'), (702, 2, NULL, 'Missing episode'),
                    (703, 2, NULL, 'Future episode'), (704, 2, NULL, 'Unmonitored episode'),
                    (705, 2, NULL, 'Missing file'), (706, 3, 2, 'Unknown volume release');
                INSERT INTO "WantedItems" ("Id", "WorkId", "WantedPriorityTypeId")
                SELECT "Id", "Id", CASE WHEN "Id" = 702 THEN 2 ELSE 1 END FROM "Works" WHERE "Id" BETWEEN 701 AND 706;
                INSERT INTO "WorkEditions" ("Id", "WorkId") SELECT "Id", "Id" FROM "Works" WHERE "Id" BETWEEN 701 AND 706;
                INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") SELECT "Id", "Id", "Id" FROM "Works" WHERE "Id" BETWEEN 701 AND 706;
                INSERT INTO "WorkUnits" ("Id", "WorkId", "WorkUnitTypeId", "Number", "ReleasedOn", "IsMonitored")
                SELECT work."Id" * 10 + number, work."Id", CASE WHEN work."Id" = 706 THEN 3 ELSE 2 END, number,
                    CASE WHEN work."Id" = 706 AND number = 2 THEN NULL
                         WHEN work."Id" = 703 AND number = 2 THEN current_date + 1 ELSE current_date - 1 END,
                    NOT (work."Id" = 704 AND number = 2)
                FROM "Works" AS work CROSS JOIN generate_series(1, 2) AS number WHERE work."Id" BETWEEN 701 AND 706;
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "WorkUnitId", "MediaAssetTypeId")
                SELECT "Id", "WorkId", "WorkId", "Id", 1 FROM "WorkUnits" WHERE "WorkId" BETWEEN 701 AND 706;
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MediaAssetId", "MissingSince")
                SELECT root."Id", 'unit-' || asset."Id" || '.mkv', 1, now(), now(), asset."Id",
                    CASE WHEN asset."WorkId" = 705 THEN now() END
                FROM "MediaAssets" AS asset CROSS JOIN (SELECT "Id" FROM "LibraryRoots" ORDER BY "Id" LIMIT 1) AS root
                WHERE asset."WorkId" BETWEEN 701 AND 706 AND (asset."WorkUnitId" % 10 = 1 OR asset."WorkId" = 701);
                """);

            using var missing = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/wanted?pageSize=50&wantedViewTypeId=1");
            Assert.AreEqual(HttpStatusCode.OK, missing.StatusCode, await missing.Content.ReadAsStringAsync());
            var page = (await missing.Content.ReadFromJsonAsync<PageResult<WantedDetailsV1>>())!;
            CollectionAssert.AreEqual(new long[] { 702, 705, 706 }, page.Items.Select(item => item.WorkId).Order().ToArray());
            using var counted = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/wanted/summary");
            Assert.AreEqual(HttpStatusCode.OK, counted.StatusCode);
            var summary = (await counted.Content.ReadFromJsonAsync<WantedSummaryV1>())!;
            Assert.AreEqual(6, summary.TotalCount);
            Assert.AreEqual(3, summary.MissingCount);
            Assert.AreEqual(0, summary.CutoffUnmetCount);
            Assert.AreEqual(1, summary.HighCount);
            Assert.AreEqual(0, summary.PausedCount);
        }

        // The queue is one row of filters: running (paused ones too), waiting for a person, importing, failed unseen, and finished; the tiles count the same states.
        [TestMethod]
        public async Task Queue_FiltersAndTilesFollowTheStatesOfTheJobs()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, new FakeUsenet(), razor: true);
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (801, 1, 'Queue Film');
                INSERT INTO "WantedItems" ("Id", "WorkId") VALUES (801, 801);
                INSERT INTO "AcquisitionReleases" ("Id", "WantedItemId", "ReleaseIdentity", "Title", "AcquisitionReleaseStatusTypeId")
                    SELECT n, 801, 'queue-' || n, 'Release ' || n, 1 FROM generate_series(1, 7) AS n;
                INSERT INTO "Operations" ("Id", "OperationTypeId", "OperationStatusTypeId", "AcquisitionReleaseId", "SizeBytes", "RemainingBytes", "EtaSeconds", "DownloadStateTypeId", "AttentionKey", "ErrorKey", "DismissedAt", "FinishedAt")
                VALUES
                    (1, 2, 2, 1, 1000, 500, 10, 2, NULL, NULL, NULL, NULL),
                    (2, 2, 2, 2, 1000, 900, NULL, 3, NULL, NULL, NULL, NULL),
                    (3, 2, 2, 3, 1000, 0, NULL, 4, NULL, NULL, NULL, NULL),
                    (4, 2, 2, 4, NULL, NULL, NULL, NULL, 'import_storage_full', NULL, NULL, NULL),
                    (5, 2, 4, 5, NULL, NULL, NULL, NULL, NULL, 'download_failed', NULL, now()),
                    (6, 2, 4, 6, NULL, NULL, NULL, NULL, NULL, 'download_failed', now(), now()),
                    (7, 2, 3, 7, NULL, NULL, NULL, NULL, NULL, NULL, NULL, now());
                """);

            async Task<long[]> IdsAsync(ActivityFilterType filter) => [.. (await ReadActivityAsync(host, filter)).Select(item => item.Id)];
            CollectionAssert.AreEqual(new long[] { 5, 4, 3, 2, 1 }, await IdsAsync(ActivityFilterType.All), "What needs a person comes first, then the newest.");
            CollectionAssert.AreEqual(new long[] { 2, 1 }, await IdsAsync(ActivityFilterType.Active));
            CollectionAssert.AreEqual(new long[] { 4 }, await IdsAsync(ActivityFilterType.Waiting));
            CollectionAssert.AreEqual(new long[] { 3 }, await IdsAsync(ActivityFilterType.Import));
            CollectionAssert.AreEqual(new long[] { 5 }, await IdsAsync(ActivityFilterType.Errors));
            CollectionAssert.AreEqual(new long[] { 7, 6 }, await IdsAsync(ActivityFilterType.History));
            Assert.AreEqual(50L, (await ReadActivityAsync(host, ActivityFilterType.Active)).Single(item => item.Id == 1).BytesPerSecond);
            Assert.IsNull((await ReadActivityAsync(host, ActivityFilterType.Active)).Single(item => item.Id == 2).BytesPerSecond);

            // A failed background job is no download: the tiles do not count it and the queue does not show it (the Jobs page does).
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "WorkerJobs" ("Key", "LastResultTypeId", "LastFinishedAt") VALUES ('operations', 2, now()) ON CONFLICT ("Key") DO NOTHING;
                INSERT INTO "Operations" ("Id", "OperationTypeId", "OperationStatusTypeId", "WorkerJobKey", "ErrorKey", "FinishedAt") VALUES (8, 4, 4, 'operations', 'metadata_unavailable', now());
                """);

            // Tiles: what runs, the pace, what is downloaded but not yet imported, what failed.
            using var response = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/activity/summary");
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            var summary = (await response.Content.ReadFromJsonAsync<ActivitySummaryV1>())!;
            Assert.AreEqual((2, 50L, 2, 1), (summary.ActiveCount, summary.BytesPerSecond, summary.ImportCount, summary.ErrorCount));

            // A grab its indexer limited is no failure: it waits in the queue until the indexer's pause ends; its release has a quality the queue shows.
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "AcquisitionReleases" ("Id", "WantedItemId", "ReleaseIdentity", "Title", "AcquisitionReleaseStatusTypeId", "ProtectedDownloadUrl") VALUES (9, 801, 'queue-9', 'Release 9', 1, '\x01');
                INSERT INTO "Operations" ("Id", "OperationTypeId", "OperationStatusTypeId", "AcquisitionReleaseId", "DownloadWaitUntil") VALUES (9, 2, 1, 9, now() + interval '20 minutes');
                UPDATE "AcquisitionReleases" SET "QualityKey" = 'WEBDL-1080p' WHERE "Id" = 1;
                """);

            // The page, as Sonarr's: the type bar, the entry's views in one row, then one table, no tiles or groups; what needs a person first with its orange warning and reason,
            // the failed download not at all (it is the History's), the limited grab waiting for its indexer, the panel of one entry.
            using var page = await host.SendAsync(HttpMethod.Get, "/Admin/Queue");
            var html = await page.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, page.StatusCode, html);
            StringAssert.Contains(html, "class=\"capsule-bar");
            Assert.AreEqual(1, System.Text.RegularExpressions.Regex.Matches(html, "class=\"list-panel[ \"]").Count, "One table.");
            Assert.IsFalse(html.Contains("id=\"activity-group-", StringComparison.Ordinal) || html.Contains("kpi-tile", StringComparison.Ordinal), "No groups and no tiles.");
            foreach (var column in new[] { "Episode", "Episode title", "Quality", "Language", "Protocol", "Time left", "Progress" }) StringAssert.Contains(html, ">" + column + "<", column);
            Assert.IsFalse(html.Contains("operation=5\"", StringComparison.Ordinal), "A failed download is not in the queue.");
            StringAssert.Contains(html, "queue-reason queue-reason--warning");
            StringAssert.Contains(html, "Library space is insufficient or could not be checked");
            StringAssert.Contains(html, "list-row--warning");
            StringAssert.Contains(html, "Waiting until");
            Assert.IsTrue(html.IndexOf("operation=9\"", StringComparison.Ordinal) > 0, "The limited grab waits in the queue.");
            StringAssert.Contains(html, "WEBDL-1080p");
            Assert.IsTrue(html.IndexOf("operation=4\"", StringComparison.Ordinal) < html.IndexOf("operation=1\"", StringComparison.Ordinal), "What needs a person comes first.");
            Assert.IsFalse(html.Contains("operationId=8\"", StringComparison.Ordinal) || html.Contains("id=\"activity-8\"", StringComparison.Ordinal), "A background job is not part of the queue.");

            // The Jobs entry's Tasks hold it instead: under Needs help, leading to the schedule and put aside by Dismiss; it is the figure of the Jobs entry.
            using var tasks = await host.SendAsync(HttpMethod.Get, "/Admin/Jobs/Tasks");
            var tasksHtml = await tasks.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, tasks.StatusCode, tasksHtml);
            var help = tasksHtml[tasksHtml.IndexOf("id=\"tasks-group-Help\"", StringComparison.Ordinal)..];
            StringAssert.Contains(help, "handler=Dismiss&amp;operationId=8");
            Assert.IsFalse(tasksHtml.Contains("Release 1", StringComparison.Ordinal), "Downloads are the queue's.");
            Assert.AreEqual(1, summary.TaskHelpCount);
            StringAssert.Contains(html, "href=\"/Admin/Queue?operation=1\"");
            StringAssert.Contains(html, "href=\"/Admin/Queue/History\"");
            Assert.AreEqual(1, System.Text.RegularExpressions.Regex.Matches(html, "navigation-tabs\"|navigation-tabs ").Count, "One row of views only.");
            StringAssert.Contains(html, "class=\"view-switch\"");
            StringAssert.Contains(html, "href=\"/Admin/Queue?files=true\"");
            using var filesView = await host.SendAsync(HttpMethod.Get, "/Admin/Queue?files=true");
            var filesViewHtml = await filesView.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, filesView.StatusCode, filesViewHtml);
            StringAssert.Contains(filesViewHtml, "class=\"view-switch\"");
            Assert.IsFalse(System.Text.RegularExpressions.Regex.IsMatch(html, "<dialog[^>]* open=\"open\""), "Only the entry the address names is open.");
            using var panel = await host.SendAsync(HttpMethod.Get, "/Admin/Queue?operation=1");
            var panelHtml = await panel.Content.ReadAsStringAsync();
            StringAssert.Matches(panelHtml, new System.Text.RegularExpressions.Regex("<dialog[^>]* open=\"open\""));
            StringAssert.Contains(panelHtml, "data-queue-remove=\"1\"");

            // An entry that says why it waits has no bar, as the stream sets it: a bar here would vanish with the first snapshot and the rows below would jump.
            await host.Fixture.RunSqlAsync("UPDATE \"Operations\" SET \"ProgressPercent\" = 30 WHERE \"Id\" = 4");
            using var withProgress = await host.SendAsync(HttpMethod.Get, "/Admin/Queue");
            var progressHtml = await withProgress.Content.ReadAsStringAsync();
            var waitingRow = progressHtml[progressHtml.IndexOf("Library space is insufficient", StringComparison.Ordinal)..progressHtml.IndexOf("operation=4\"", StringComparison.Ordinal)];
            Assert.IsFalse(System.Text.RegularExpressions.Regex.IsMatch(waitingRow, "<progress(?![^>]*hidden)[^>]*>"), "A waiting entry shows no bar.");

            // The type bar narrows the queue: the films' downloads stay for movies, none is left for books, and the choice stays in the views' addresses.
            using var movies = await host.SendAsync(HttpMethod.Get, "/Admin/Queue?type=movies");
            var moviesHtml = await movies.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, movies.StatusCode, moviesHtml);
            StringAssert.Contains(moviesHtml, "Release 1");
            StringAssert.Contains(moviesHtml, "href=\"/Admin/Queue/History?type=movies\"");
            using var books = await host.SendAsync(HttpMethod.Get, "/Admin/Queue?type=books");
            var booksHtml = await books.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, books.StatusCode, booksHtml);
            Assert.IsFalse(booksHtml.Contains("Release 1", StringComparison.Ordinal));
        }

        // As Sonarr's: a failed download needs no person. Failures from before (or left by an interrupted batch) are settled once by the monitor's pass as new ones are:
        // out of the queue, the target of a release fault due again, one History event each. A download that waits for a person stays with its reason, and a grab the indexer
        // limited waits open in the queue until the pause ends, without a failure in the History.
        [TestMethod]
        public async Task FailedDownloads_LeaveTheQueueOnce_IntoTheHistory_WhileADoubtAndALimitedGrabWait()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, new FakeUsenet());
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (811, 1, 'Broken Film'), (812, 1, 'Interrupted Film'), (813, 1, 'Doubtful Film');
                INSERT INTO "WantedItems" ("Id", "WorkId", "NextSearchAt") VALUES (811, 811, now() + interval '1 day'), (812, 812, now() + interval '1 day'), (813, 813, NULL);
                INSERT INTO "AcquisitionReleases" ("Id", "WantedItemId", "ReleaseIdentity", "Title", "AcquisitionReleaseStatusTypeId", "ReasonKey")
                VALUES (11, 811, 'broken', 'Broken.Film.2020.1080p', 3, 'usenet_incomplete'), (12, 812, 'interrupted', 'Interrupted.Film.2020.1080p', 3, 'download_interrupted'),
                    (13, 813, 'doubtful', 'Doubtful.Film.2020.1080p', 1, NULL), (14, 812, 'limited', 'Interrupted.Film.2020.720p', 1, NULL);
                UPDATE "AcquisitionReleases" SET "ProtectedDownloadUrl" = '\x01' WHERE "Id" = 14;
                INSERT INTO "Operations" ("Id", "OperationTypeId", "OperationStatusTypeId", "AcquisitionReleaseId", "ErrorKey", "AttentionKey", "FinishedAt")
                VALUES (11, 2, 4, 11, 'usenet_incomplete', NULL, now()), (12, 2, 4, 12, 'download_interrupted', NULL, now()), (13, 2, 2, 13, NULL, 'import_ambiguous_title', NULL),
                    (14, 2, 1, 14, NULL, NULL, NULL);
                UPDATE "Operations" SET "DownloadWaitUntil" = now() + interval '20 minutes' WHERE "Id" = 14;
                """);

            async Task<long[]> QueueAsync()
            {
                using var response = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/activity?queueOnly=true&pageSize=100");
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
                return [.. (await response.Content.ReadFromJsonAsync<PageResult<ActivityItemV1>>())!.Items.Select(item => item.Id).Order()];
            }

            await RunAsync<MonitorDownloadsV1>(host);
            CollectionAssert.AreEqual(new long[] { 13, 14 }, await QueueAsync(), "The doubt and the limited grab wait; the failures are gone.");
            Assert.AreEqual(2L, await host.ScalarAsync("SELECT count(*) FROM \"Operations\" WHERE \"Id\" IN (11, 12, 14) AND \"DismissedAt\" IS NOT NULL"));
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"NextSearchAt\" <= now() FROM \"WantedItems\" WHERE \"Id\" = 811"), "A release fault searches its target again.");
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"NextSearchAt\" > now() FROM \"WantedItems\" WHERE \"Id\" = 812"), "An interruption keeps its later try.");
            Assert.AreEqual("download_interrupted,usenet_incomplete", await host.ScalarAsync("SELECT string_agg(\"ReasonKey\", ',' ORDER BY \"ReasonKey\") FROM \"ActivityEvents\" WHERE \"ActivityEventTypeId\" = 2"));
            using (var queue = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/activity?queueOnly=true&pageSize=100"))
            {
                var items = (await queue.Content.ReadFromJsonAsync<PageResult<ActivityItemV1>>())!.Items;
                Assert.IsNotNull(items.Single(item => item.Id == 14).WaitUntil, "The limited grab says until when it waits.");
                Assert.IsNull(items.Single(item => item.Id == 13).WaitUntil);
            }

            // The pass settles each failure once.
            await RunAsync<MonitorDownloadsV1>(host);
            Assert.AreEqual(2L, await host.ScalarAsync("SELECT count(*) FROM \"ActivityEvents\" WHERE \"ActivityEventTypeId\" = 2"));

            // The limited grab stays open until it is fetched again after the pause (UsenetTests.Usenet_NzbRateLimited_*); no search takes it over.
            Assert.AreEqual((short)1, await host.ScalarAsync("SELECT \"OperationStatusTypeId\" FROM \"Operations\" WHERE \"Id\" = 14"));
        }

        // As Sonarr's Remove, a fault of the release takes the job with its files in every client: qBittorrent removes the torrent with its data, Jularr's own Usenet and
        // torrent downloaders clear the job's folders (SABnzbd by its job, as before). A failure that is not the release's (an interruption) keeps the job and its files.
        [TestMethod]
        public async Task ReleaseFaults_RemoveTheJobAndItsFiles_InEveryClient_WhileAnInterruptionKeepsThem()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            using var usenetArea = new TemporaryDirectory();
            using var torrentArea = new TemporaryDirectory();
            var usenetRoot = usenetArea.Path;
            var torrentRoot = torrentArea.Path;
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet, downloadAreas: [usenetRoot, torrentRoot]);
            await DownloadStorageTests.ConfigureAsync(host, usenetRoot, Data.Enums.Storage.DownloadStorageArea.Usenet);
            await DownloadStorageTests.ConfigureAsync(host, torrentRoot, Data.Enums.Storage.DownloadStorageArea.Torrent);
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "AcquisitionConnections" ("Id", "Name", "AcquisitionConnectionTypeId", "BaseUrl", "ProtectedApiKey") VALUES (951, 'qBit', 9, 'https://qbit.example.test', '\x00'::bytea);
                INSERT INTO "AcquisitionConnections" ("Id", "Name", "AcquisitionConnectionTypeId", "Host", "Port", "UseSsl", "MaxConnections") VALUES (952, 'News', 6, 'news.example.test', 563, TRUE, 20);
                INSERT INTO "AcquisitionConnections" ("Id", "Name", "AcquisitionConnectionTypeId") VALUES (953, 'Torrents', 12);
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") SELECT 820 + n, 1, 'Film ' || n FROM generate_series(1, 5) AS n;
                INSERT INTO "WantedItems" ("Id", "WorkId", "NextSearchAt") SELECT 820 + n, 820 + n, now() + interval '1 day' FROM generate_series(1, 5) AS n;
                INSERT INTO "AcquisitionReleases" ("Id", "WantedItemId", "ReleaseIdentity", "Title", "AcquisitionReleaseStatusTypeId") SELECT 20 + n, 820 + n, 'release-' || n, 'Film.' || n || '.1080p', 1 FROM generate_series(1, 5) AS n;
                INSERT INTO "Operations" ("Id", "OperationTypeId", "OperationStatusTypeId", "AcquisitionReleaseId", "AcquisitionConnectionId", "ExternalId", "StartedAt")
                VALUES (21, 2, 2, 21, 951, 'hashfault', now()), (22, 2, 2, 22, 951, 'hashkept', now()), (23, 2, 2, 23, 952, NULL, now()), (24, 2, 2, 24, 952, NULL, now()), (25, 2, 2, 25, 953, NULL, now());
                """);

            // The jobs' folders of Jularr's own downloaders.
            string JobFolder(string root, int area, int id) => Path.Combine(root, "Incomplete", ".jularr-" + ((Guid)host.ScalarAsync($"SELECT \"WorkspaceId\" FROM \"DownloadStorageSettings\" WHERE \"DownloadStorageAreaId\" = {area}").GetAwaiter().GetResult()!).ToString("N"), "movie", "j-" + id.ToString(System.Globalization.CultureInfo.InvariantCulture));
            foreach (var folder in new[] { JobFolder(usenetRoot, 1, 23), JobFolder(usenetRoot, 1, 24), JobFolder(torrentRoot, 3, 25) })
            {
                Directory.CreateDirectory(folder);
                await File.WriteAllTextAsync(Path.Combine(folder, "part.bin"), "data");
            }

            // The failures, as the clients and the import report them: three release faults and two interruptions.
            var import = host.Services.GetRequiredService<Service.System.Acquisition.V1.DownloadImport>();
            await using var sql = new Jularr.Backend.Infrastructure.Sql.SqlContext(host.Fixture.Database);
            var context = new Jularr.Backend.Infrastructure.Sql.LogicContext(sql);
            context.SetTransactionalAccessCheck((_, _, _) => Task.CompletedTask);
            foreach (var (id, reason) in new[] { (21L, "download_failed"), (22L, "download_interrupted"), (23L, "usenet_incomplete"), (24L, "download_interrupted"), (25L, "import_no_media") })
            {
                await import.FailAsync(context, id, reason, DateTime.UtcNow, CancellationToken.None);
            }

            await RunAsync<MonitorDownloadsV1>(host);
            Assert.AreEqual(1, usenet.TorrentsRemoved.Count, string.Join(" | ", usenet.TorrentsRemoved));
            StringAssert.Contains(usenet.TorrentsRemoved.Single(), "hashes=hashfault");
            StringAssert.Contains(usenet.TorrentsRemoved.Single(), "deleteFiles=true");
            var ledger = await host.ScalarAsync("SELECT string_agg(\"OperationId\" || ':' || \"ExternalId\" || ':' || coalesce(\"LastError\", '-') || ':' || (\"CompletedAt\" IS NOT NULL), ' | ') FROM \"DownloadClientCleanups\"");
            Assert.IsFalse(Directory.Exists(JobFolder(usenetRoot, 1, 23)), "Jularr's Usenet clears a faulty release's job. Ledger: " + ledger);
            Assert.IsFalse(Directory.Exists(JobFolder(torrentRoot, 3, 25)), "Jularr's torrent downloader clears a faulty release's job.");
            Assert.IsTrue(File.Exists(Path.Combine(JobFolder(usenetRoot, 1, 24), "part.bin")), "An interruption keeps the files.");
            Assert.AreEqual(3L, await host.ScalarAsync("SELECT count(*) FROM \"DownloadClientCleanups\" WHERE \"CompletedAt\" IS NOT NULL"));
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"DownloadClientCleanups\" WHERE \"OperationId\" IN (22, 24)"));
        }

        // Jularr's own downloaders name every job "usenet" or "torrent": each faulty release is still cleared, also a second one and a retry of the same download.
        [TestMethod]
        public async Task NativeReleaseFaults_AreClearedEveryTime_OnTheSameConnection_AndAfterARetry()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            using var usenetArea = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet, downloadAreas: [usenetArea.Path]);
            await DownloadStorageTests.ConfigureAsync(host, usenetArea.Path, Data.Enums.Storage.DownloadStorageArea.Usenet);
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "AcquisitionConnections" ("Id", "Name", "AcquisitionConnectionTypeId", "Host", "Port", "UseSsl", "MaxConnections") VALUES (952, 'News', 6, 'news.example.test', 563, TRUE, 20);
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") SELECT 820 + n, 1, 'Film ' || n FROM generate_series(1, 2) AS n;
                INSERT INTO "WantedItems" ("Id", "WorkId", "NextSearchAt") SELECT 820 + n, 820 + n, now() + interval '1 day' FROM generate_series(1, 2) AS n;
                INSERT INTO "AcquisitionReleases" ("Id", "WantedItemId", "ReleaseIdentity", "Title", "AcquisitionReleaseStatusTypeId") SELECT 20 + n, 820 + n, 'release-' || n, 'Film.' || n || '.1080p', 1 FROM generate_series(1, 2) AS n;
                INSERT INTO "Operations" ("Id", "OperationTypeId", "OperationStatusTypeId", "AcquisitionReleaseId", "AcquisitionConnectionId", "ExternalId", "StartedAt")
                VALUES (21, 2, 2, 21, 952, 'usenet', now()), (22, 2, 2, 22, 952, 'usenet', now());
                """);
            var area = Path.Combine(usenetArea.Path, "Incomplete", ".jularr-" + ((Guid)(await host.ScalarAsync("SELECT \"WorkspaceId\" FROM \"DownloadStorageSettings\" WHERE \"DownloadStorageAreaId\" = 1"))!).ToString("N"), "movie");
            string Job(int id)
            {
                var folder = Path.Combine(area, "j-" + id.ToString(System.Globalization.CultureInfo.InvariantCulture));
                Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder, "part.bin"), "data");
                return folder;
            }

            var import = host.Services.GetRequiredService<Service.System.Acquisition.V1.DownloadImport>();
            await using var sql = new Jularr.Backend.Infrastructure.Sql.SqlContext(host.Fixture.Database);
            var context = new Jularr.Backend.Infrastructure.Sql.LogicContext(sql);
            context.SetTransactionalAccessCheck((_, _, _) => Task.CompletedTask);
            foreach (var id in new[] { 21, 22, 21 })
            {
                await host.Fixture.RunSqlAsync($"UPDATE \"Operations\" SET \"OperationStatusTypeId\" = 2, \"ErrorKey\" = NULL, \"FinishedAt\" = NULL, \"DismissedAt\" = NULL, \"ExternalId\" = 'usenet' WHERE \"Id\" = {id}");
                var folder = Job(id);
                await import.FailAsync(context, id, "usenet_incomplete", DateTime.UtcNow, CancellationToken.None);
                await RunAsync<MonitorDownloadsV1>(host);
                Assert.IsFalse(Directory.Exists(folder), $"The faulty release of download {id} is cleared.");
            }

            // A cleanup that is still open leaves a download alone that runs again.
            var running = Job(22);
            await host.Fixture.RunSqlAsync("""
                UPDATE "DownloadClientCleanups" SET "CompletedAt" = NULL, "RetryAt" = now() - interval '1 minute', "LeaseUntil" = NULL WHERE "OperationId" = 22;
                UPDATE "Operations" SET "OperationStatusTypeId" = 2, "ErrorKey" = NULL, "FinishedAt" = NULL, "DismissedAt" = NULL WHERE "Id" = 22;
                """);
            await RunAsync<MonitorDownloadsV1>(host);
            Assert.IsTrue(Directory.Exists(running));
        }

        // A reservation of Jularr's own torrent downloader that never got its magnet or .torrent is let go, so its target can be taken again.
        [TestMethod]
        public async Task Torrent_AReservationThatNeverGotItsFile_IsLetGo()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet);
            await host.Fixture.RunSqlAsync("""
                UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" IN ('Acquisition', 'Torrent');
                INSERT INTO "AcquisitionConnections" ("Id", "Name", "AcquisitionConnectionTypeId") VALUES (953, 'Torrents', 12);
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") SELECT 820 + n, 1, 'Film ' || n FROM generate_series(1, 2) AS n;
                INSERT INTO "WantedItems" ("Id", "WorkId") SELECT 820 + n, 820 + n FROM generate_series(1, 2) AS n;
                INSERT INTO "AcquisitionReleases" ("Id", "WantedItemId", "ReleaseIdentity", "Title", "AcquisitionReleaseStatusTypeId") SELECT 20 + n, 820 + n, 'release-' || n, 'Film.' || n || '.1080p', 1 FROM generate_series(1, 2) AS n;
                INSERT INTO "Operations" ("Id", "OperationTypeId", "OperationStatusTypeId", "AcquisitionReleaseId", "AcquisitionConnectionId", "StartedAt")
                VALUES (21, 2, 1, 21, 953, now() - interval '1 hour'), (22, 2, 1, 22, 953, now());
                """);

            await using (var scope = host.Services.CreateAsyncScope())
            {
                await scope.ServiceProvider.GetRequiredService<DownloadTorrentsV1>().ExecuteAsync<TorrentCycleResultV1>(new AcquisitionCycleParametersV1(), default);
            }

            Assert.AreEqual("4:download_interrupted,1:-", await host.ScalarAsync("SELECT string_agg(\"OperationStatusTypeId\" || ':' || coalesce(\"ErrorKey\", '-'), ',' ORDER BY \"Id\") FROM \"Operations\""));
        }

        // The Activity entry's other views follow the type bar too: History lists the events of the chosen types, Blocked the blocked releases (by hand or by a fault) with the button that allows one again.
        [TestMethod]
        public async Task ActivityViews_HistoryAndBlocked_FollowTheTypeBar_AndBlockedUnblocks()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, new FakeUsenet(), razor: true);
            await host.Fixture.RunSqlAsync("""
                UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" IN ('Acquisition', 'Requests');
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (901, 1, 'Blocked Film'), (902, 3, 'Blocked Book');
                INSERT INTO "WantedItems" ("Id", "WorkId") VALUES (901, 901), (902, 902);
                INSERT INTO "AcquisitionReleases" ("Id", "WantedItemId", "ReleaseIdentity", "Title", "AcquisitionReleaseStatusTypeId", "ReasonKey") VALUES
                    (901, 901, 'blocked-film', 'Film Release Blocked', 4, NULL),
                    (902, 902, 'blocked-book', 'Book Release Blocked', 4, NULL),
                    (903, 901, 'faulty-film', 'Film Release Faulty', 3, 'download_failed'),
                    (904, 901, 'allowed-film', 'Film Release Allowed', 5, NULL);
                INSERT INTO "ActivityEvents" ("ActivityEventTypeId", "WorkId", "WorkTitle") VALUES (1, 901, 'Blocked Film'), (1, 902, 'Blocked Book');
                """);

            async Task<string> GetAsync(string address)
            {
                using var response = await host.SendAsync(HttpMethod.Get, address);
                var html = await response.Content.ReadAsStringAsync();
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, html);
                return html;
            }

            // Blocked: every blocked release of every target, none of the allowed ones; the type bar narrows it and the views keep the choice.
            var blocked = await GetAsync("/Admin/Queue/Blocked");
            foreach (var title in new[] { "Film Release Blocked", "Book Release Blocked", "Film Release Faulty" })
            {
                StringAssert.Contains(blocked, title);
            }

            Assert.IsFalse(blocked.Contains("Film Release Allowed", StringComparison.Ordinal));
            StringAssert.Contains(blocked, "class=\"capsule-bar");
            StringAssert.Contains(blocked, "handler=Unblock&amp;wantedItemId=901&amp;acquisitionReleaseId=901");
            var books = await GetAsync("/Admin/Queue/Blocked?type=books");
            StringAssert.Contains(books, "Book Release Blocked");
            Assert.IsFalse(books.Contains("Film Release", StringComparison.Ordinal));
            StringAssert.Contains(books, "href=\"/Admin/Queue/History?type=books\"");
            StringAssert.Contains(books, "href=\"/Admin/Queue?type=books\"");

            // Unblocking allows the release again, so it leaves the list.
            using (var unblocked = await host.SendAsync(HttpMethod.Post, "/Admin/Queue/Blocked?handler=Unblock&wantedItemId=901&acquisitionReleaseId=901",
                new Dictionary<string, string> { ["__RequestVerificationToken"] = LibraryTests.Token(blocked) }))
            {
                Assert.AreEqual(HttpStatusCode.Redirect, unblocked.StatusCode, await unblocked.Content.ReadAsStringAsync());
            }

            Assert.AreEqual((short)5, await host.ScalarAsync("SELECT \"AcquisitionReleaseStatusTypeId\" FROM \"AcquisitionReleases\" WHERE \"Id\" = 901"));
            Assert.IsFalse((await GetAsync("/Admin/Queue/Blocked")).Contains("Film Release Blocked", StringComparison.Ordinal));

            // History: the events of the chosen types only, and the chip counts follow.
            var history = await GetAsync("/Admin/Queue/History?type=movies");
            StringAssert.Contains(history, "Blocked Film");
            Assert.IsFalse(history.Contains("Blocked Book", StringComparison.Ordinal));
            StringAssert.Contains(history, "class=\"capsule-bar");
            var everything = await GetAsync("/Admin/Queue/History");
            StringAssert.Contains(everything, "Blocked Film");
            StringAssert.Contains(everything, "Blocked Book");
        }

        // The search of all targets follows the media types of the Wanted page's bar: only those types' targets that are not paused are due now; without types nothing is forced.
        [TestMethod]
        public async Task WantedSearchAll_FollowsTheChosenMediaTypes()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, new FakeUsenet(), razor: true);
            var ids = new Dictionary<string, long>();
            foreach (var (title, type) in new[] { ("Search Film", MediaType.Movie), ("Search Book", MediaType.Book), ("Paused Book", MediaType.Book) })
            {
                using var created = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works", new CreateWorkDataV1(type, title, 2020));
                Assert.AreEqual(HttpStatusCode.OK, created.StatusCode, await created.Content.ReadAsStringAsync());
                var work = (await created.Content.ReadFromJsonAsync<WorkDetailsV1>())!;
                ids[title] = work.Id + 1000;
                await host.Fixture.RunSqlAsync($"INSERT INTO \"WantedItems\" (\"Id\", \"WorkId\") VALUES ({work.Id + 1000}, {work.Id})");
            }

            async Task Reset() => await host.Fixture.RunSqlAsync($"UPDATE \"WantedItems\" SET \"NextSearchAt\" = now() + interval '1 day', \"IsPaused\" = (\"Id\" = {ids["Paused Book"]})");
            async Task<bool> IsDue(string title) => (bool)(await host.ScalarAsync($"SELECT \"NextSearchAt\" IS NULL FROM \"WantedItems\" WHERE \"Id\" = {ids[title]}"))!;
            var signal = host.Services.GetRequiredService<Jularr.Backend.Service.Core.AcquisitionSearchSignal>();

            // The chosen type: its targets are due now, a paused one and the other types are not.
            await Reset();
            using var books = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/wanted/search", new StartWantedSearchDataV1([], [MediaType.Book]));
            Assert.AreEqual(HttpStatusCode.OK, books.StatusCode, await books.Content.ReadAsStringAsync());
            Assert.IsTrue(signal.TakeRequest());
            Assert.IsTrue(await IsDue("Search Book"));
            Assert.IsFalse(await IsDue("Paused Book"));
            Assert.IsFalse(await IsDue("Search Film"));

            // No type forces nothing, as before (the search only wakes up).
            await Reset();
            using var all = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/wanted/search", new StartWantedSearchDataV1([]));
            Assert.AreEqual(HttpStatusCode.OK, all.StatusCode, await all.Content.ReadAsStringAsync());
            Assert.IsTrue(signal.TakeRequest());
            Assert.IsFalse(await IsDue("Search Book") || await IsDue("Search Film"));

            // The page: the bar's types in the address reach the search, the chosen rows still win.
            using var page = await host.SendAsync(HttpMethod.Get, "/Admin/Wanted?type=movies");
            var html = await page.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, page.StatusCode, html);
            StringAssert.Contains(html, "&amp;type=movies&amp;handler=Bulk");
            using var posted = await host.SendAsync(HttpMethod.Post, "/Admin/Wanted?PageNumber=1&type=movies&handler=Bulk",
                new Dictionary<string, string> { ["__RequestVerificationToken"] = LibraryTests.Token(html), ["bulk"] = "Search" });
            Assert.AreEqual(HttpStatusCode.Redirect, posted.StatusCode, await posted.Content.ReadAsStringAsync());
            Assert.IsTrue(await IsDue("Search Film"));
            Assert.IsFalse(await IsDue("Search Book"));
            Assert.AreEqual("/Admin/Wanted?PageNumber=1&type=movies", posted.Headers.Location!.OriginalString);
        }

        // Priority only changes which targets are searched first, never when; the bulk services and the page set it for chosen rows.
        [TestMethod]
        public async Task WantedPriority_HighTargetsAreSearchedFirst_AndBulkActionsSetAndStart()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, new FakeUsenet(), razor: true);
            foreach (var title in new[] { "Alpha Film", "Beta Film", "Gamma Film" })
            {
                using var created = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works", new CreateWorkDataV1(MediaType.Movie, title, 2020));
                Assert.AreEqual(HttpStatusCode.OK, created.StatusCode, await created.Content.ReadAsStringAsync());
                var work = (await created.Content.ReadFromJsonAsync<WorkDetailsV1>())!;
                await host.Fixture.RunSqlAsync($"INSERT INTO \"WantedItems\" (\"Id\", \"WorkId\") VALUES ({work.Id + 1000}, {work.Id})");
            }

            var ids = (await host.ScalarAsync("SELECT array_agg(\"Id\" ORDER BY \"Id\") FROM \"WantedItems\"") as long[])!;
            Assert.AreEqual(3, ids.Length);
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"WantedItems\" WHERE \"WantedPriorityTypeId\" <> 1"), "Every target starts Normal.");

            // Without a choice the oldest schedule and the lowest id go first; the high target jumps the line.
            using var high = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/wanted/priority", new UpdateWantedPriorityDataV1([ids[2]], WantedPriorityType.High));
            Assert.AreEqual(HttpStatusCode.OK, high.StatusCode, await high.Content.ReadAsStringAsync());
            await RunAsync<SearchDueWantedV1>(host);
            CollectionAssert.AreEqual(new[] { ids[2], ids[0], ids[1] }, ((long[])(await host.ScalarAsync("SELECT array_agg(\"Id\" ORDER BY \"LastSearchedAt\") FROM \"WantedItems\""))!));

            // The list names the priority and, after a bulk change, the new one; an unknown target changes nothing.
            using var listed = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/wanted?pageSize=50");
            var items = (await listed.Content.ReadFromJsonAsync<PageResult<WantedDetailsV1>>())!.Items;
            CollectionAssert.AreEqual(new[] { WantedPriorityType.High }, items.Where(item => item.Id == ids[2]).Select(item => item.WantedPriorityTypeId).ToArray());
            using var unknown = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/wanted/priority", new UpdateWantedPriorityDataV1([ids[0], 999999], WantedPriorityType.High));
            Assert.AreEqual(HttpStatusCode.NotFound, unknown.StatusCode);
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"WantedItems\" WHERE \"WantedPriorityTypeId\" = 2"));
            using var invalid = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/wanted/priority", new UpdateWantedPriorityDataV1([ids[0]], (WantedPriorityType)9));
            Assert.AreEqual(HttpStatusCode.BadRequest, invalid.StatusCode);

            // Start search: the chosen targets are due now (paused ones are not), and the search wakes up; none chosen only wakes it.
            await host.Fixture.RunSqlAsync($"UPDATE \"WantedItems\" SET \"NextSearchAt\" = now() + interval '1 day'; UPDATE \"WantedItems\" SET \"IsPaused\" = TRUE WHERE \"Id\" = {ids[1]}");
            var signal = host.Services.GetRequiredService<Jularr.Backend.Service.Core.AcquisitionSearchSignal>();
            Assert.IsFalse(signal.TakeRequest());
            using var started = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/wanted/search", new StartWantedSearchDataV1([ids[0], ids[1]]));
            Assert.AreEqual(HttpStatusCode.OK, started.StatusCode, await started.Content.ReadAsStringAsync());
            Assert.IsTrue(signal.TakeRequest());
            Assert.AreEqual(true, await host.ScalarAsync($"SELECT \"NextSearchAt\" IS NULL FROM \"WantedItems\" WHERE \"Id\" = {ids[0]}"));
            Assert.AreEqual(true, await host.ScalarAsync($"SELECT \"NextSearchAt\" > now() FROM \"WantedItems\" WHERE \"Id\" = {ids[1]}"));
            Assert.AreEqual(true, await host.ScalarAsync($"SELECT \"NextSearchAt\" > now() FROM \"WantedItems\" WHERE \"Id\" = {ids[2]}"));
            using var all = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/wanted/search", new StartWantedSearchDataV1([]));
            Assert.AreEqual(HttpStatusCode.OK, all.StatusCode, await all.Content.ReadAsStringAsync());
            Assert.IsTrue(signal.TakeRequest());

            // The page: a priority column, rows with boxes that join the one bulk form, and the form posts priority for the chosen row.
            using var page = await host.SendAsync(HttpMethod.Get, "/Admin/Wanted");
            var html = await page.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, page.StatusCode, html);
            StringAssert.Contains(html, "id=\"wanted-bulk\"");
            StringAssert.Contains(html, "name=\"wantedItemIds\"");
            StringAssert.Contains(html, "form=\"wanted-bulk\"");
            StringAssert.Contains(html, "Priority");
            StringAssert.Contains(html, "href=\"/Admin/Wanted/" + ids[0] + "/Search\"");
            using var posted = await host.SendAsync(HttpMethod.Post, "/Admin/Wanted?PageNumber=1&handler=Bulk",
                new Dictionary<string, string> { ["__RequestVerificationToken"] = LibraryTests.Token(html), ["wantedItemIds"] = ids[0].ToString(System.Globalization.CultureInfo.InvariantCulture), ["bulk"] = "High" });
            Assert.AreEqual(HttpStatusCode.Redirect, posted.StatusCode, await posted.Content.ReadAsStringAsync());
            Assert.AreEqual(2L, await host.ScalarAsync("SELECT count(*) FROM \"WantedItems\" WHERE \"WantedPriorityTypeId\" = 2"));

            // A person without the right to change targets cannot set a priority.
            await host.Fixture.RunSqlAsync("UPDATE \"Accounts\" SET \"AccountRoleTypeId\" = 2 WHERE \"Id\" = 41");
            using var denied = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/wanted/priority", new UpdateWantedPriorityDataV1([ids[1]], WantedPriorityType.High));
            Assert.IsTrue(denied.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized, denied.StatusCode.ToString());
            Assert.AreEqual(2L, await host.ScalarAsync("SELECT count(*) FROM \"WantedItems\" WHERE \"WantedPriorityTypeId\" = 2"));
        }

        [TestMethod]
        public async Task NewRelease_TheDailyRefreshAddsTheEpisode_AndTheNextCycleGrabsIt()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet { Results = FakeUsenet.SeriesResults };
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet);
            await host.Fixture.RunSqlAsync("UPDATE \"LibraryRoots\" SET \"MediaTypeId\" = 2");
            var tmdb = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"Providers\" WHERE \"Key\" = 'tmdb'"))!;
            using var saved = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/providers/" + tmdb + "/secret", new SaveProviderSecretDataV1(FakeUsenet.TmdbToken));
            await SaveTvdbKeyAsync(host);
            using var imported = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works/metadata", new ImportMetadataWorkDataV1(MediaType.Series, "1399"));
            var work = (await imported.Content.ReadFromJsonAsync<WorkDetailsV1>())!;

            // Season 2 episode 1 is not known yet and season 1 is not wanted: nothing to search.
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "WantedItems" ("Id", "WorkId") VALUES (600, {work.Id});
                UPDATE "WorkUnits" AS episode SET "IsMonitored" = FALSE FROM "WorkUnits" AS season
                    WHERE season."Id" = episode."ParentWorkUnitId" AND season."WorkId" = {work.Id} AND season."Number" = 1;
                DELETE FROM "WorkUnits" AS episode USING "WorkUnits" AS season
                    WHERE season."Id" = episode."ParentWorkUnitId" AND season."WorkId" = {work.Id} AND season."Number" = 2 AND episode."Number" = 1;
                """);
            await RunAsync<SearchDueWantedV1>(host);
            Assert.AreEqual(0, usenet.Grabbed.Count);

            // A day later the refresh learns of it; it follows the target and is grabbed in the next cycle.
            await host.Fixture.RunSqlAsync($"""
                UPDATE "WorkExternalIdentities" SET "UpdatedAt" = now() - interval '2 days' WHERE "WorkId" = {work.Id};
                UPDATE "WantedItems" SET "NextSearchAt" = NULL;
                """);
            await RunAsync<RefreshWantedMetadataV1>(host);
            Assert.AreEqual(true, await host.ScalarAsync($"""
                SELECT episode."IsMonitored" FROM "WorkUnits" AS episode JOIN "WorkUnits" AS season ON season."Id" = episode."ParentWorkUnitId"
                WHERE season."WorkId" = {work.Id} AND season."Number" = 2 AND episode."Number" = 1
                """));
            await RunAsync<SearchDueWantedV1>(host);
            CollectionAssert.AreEqual(new[] { "https://indexer.example.test/getnzb/s2e1" }, usenet.Grabbed);
        }

        [TestMethod]
        public async Task DailyRefresh_ATitleWhoseIdentityConflicts_IsSkippedAndTheOthersStillRefresh()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, new FakeUsenet { Results = FakeUsenet.SeriesResults });
            await host.Fixture.RunSqlAsync("UPDATE \"LibraryRoots\" SET \"MediaTypeId\" = 2");
            var tmdb = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"Providers\" WHERE \"Key\" = 'tmdb'"))!;
            using var saved = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/providers/" + tmdb + "/secret", new SaveProviderSecretDataV1(FakeUsenet.TmdbToken));
            await SaveTvdbKeyAsync(host);
            using var imported = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works/metadata", new ImportMetadataWorkDataV1(MediaType.Series, "1399"));
            var work = (await imported.Content.ReadFromJsonAsync<WorkDetailsV1>())!;

            // Another Work of the library holds the series' TheTVDB id, so the Work, refreshed by its TMDB id, cannot be imported again.
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "WantedItems" ("Id", "WorkId") VALUES (600, {work.Id});
                INSERT INTO "Works" ("Id", "CanonicalTitle", "MediaTypeId") VALUES (601, 'Other', 2);
                INSERT INTO "WantedItems" ("Id", "WorkId", "IsPaused") VALUES (602, 601, TRUE);
                UPDATE "WorkExternalIdentities" SET "WorkId" = 601 WHERE "WorkId" = {work.Id} AND "Namespace" = 'tvdb';
                UPDATE "WorkExternalIdentities" SET "UpdatedAt" = now() - interval '2 days' WHERE "WorkId" = {work.Id} AND "Namespace" = 'tmdb_tv';
                """);
            await RunAsync<RefreshWantedMetadataV1>(host);

            // It waits for the next day instead of heading the queue every cycle.
            Assert.AreEqual(true, await host.ScalarAsync($"SELECT \"UpdatedAt\" > now() - interval '1 day' FROM \"WorkExternalIdentities\" WHERE \"WorkId\" = {work.Id} AND \"Namespace\" = 'tmdb_tv'"));
            Assert.AreEqual(work.Id + ":601", await host.ScalarAsync("SELECT string_agg(\"WorkId\"::text, ':' ORDER BY \"Namespace\") FROM \"WorkExternalIdentities\" WHERE \"Namespace\" IN ('tvdb', 'tmdb_tv') AND \"WorkId\" IN (601, " + work.Id + ")"));
        }

        [TestMethod]
        public async Task Unmonitoring_TheLastMissingEpisode_CompletesTheRequest()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, new FakeUsenet { Results = FakeUsenet.SeriesResults });
            var tmdb = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"Providers\" WHERE \"Key\" = 'tmdb'"))!;
            using var saved = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/providers/" + tmdb + "/secret", new SaveProviderSecretDataV1(FakeUsenet.TmdbToken));
            await SaveTvdbKeyAsync(host);
            using var imported = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works/metadata", new ImportMetadataWorkDataV1(MediaType.Series, "1399"));
            var work = (await imported.Content.ReadFromJsonAsync<WorkDetailsV1>())!;
            var present = (long)(await host.ScalarAsync($"SELECT min(\"Id\") FROM \"WorkUnits\" WHERE \"WorkId\" = {work.Id} AND \"WorkUnitTypeId\" = 2 AND \"IsMonitored\""))!;
            var last = (long)(await host.ScalarAsync($"SELECT max(\"Id\") FROM \"WorkUnits\" WHERE \"WorkId\" = {work.Id} AND \"WorkUnitTypeId\" = 2 AND \"IsMonitored\" AND \"ReleasedOn\" <= current_date"))!;
            Assert.AreNotEqual(present, last);
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "AcquisitionRequests" ("Id", "WorkId", "RequestedByProfileId", "RequestedByAccountId", "UiLocaleId", "AcquisitionRequestStatusTypeId", "DecidedByAccountId", "DecidedAt")
                VALUES (500, {work.Id}, 202, 42, 1, 2, 41, now());
                INSERT INTO "WantedItems" ("Id", "WorkId") VALUES (600, {work.Id});
                INSERT INTO "RequestTargets" ("AcquisitionRequestId", "WantedItemId") VALUES (500, 600);
                UPDATE "WorkUnits" SET "IsMonitored" = FALSE WHERE "WorkId" = {work.Id} AND "WorkUnitTypeId" = 2 AND "Id" NOT IN ({present}, {last});
                INSERT INTO "WorkEditions" ("Id", "WorkId") VALUES (900, {work.Id});
                INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (900, {work.Id}, 900);
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "WorkUnitId", "MediaAssetTypeId") VALUES (900, {work.Id}, 900, {present}, 1);
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MediaAssetId")
                    SELECT "Id", 'Show/S01E01.mkv', 1, now(), now(), 900 FROM "LibraryRoots" ORDER BY "Id" LIMIT 1;
                """);

            // Switching another missing episode on keeps the request open; switching the last one off completes it.
            using var on = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/wanted/600/units/" + last, new UpdateWantedUnitDataV1(true));
            Assert.AreEqual(HttpStatusCode.OK, on.StatusCode, await on.Content.ReadAsStringAsync());
            Assert.AreEqual((short)2, await host.ScalarAsync("SELECT \"AcquisitionRequestStatusTypeId\" FROM \"AcquisitionRequests\" WHERE \"Id\" = 500"));
            using var off = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/wanted/600/units/" + last, new UpdateWantedUnitDataV1(false));
            Assert.AreEqual(HttpStatusCode.OK, off.StatusCode, await off.Content.ReadAsStringAsync());
            Assert.AreEqual((short)6, await host.ScalarAsync("SELECT \"AcquisitionRequestStatusTypeId\" FROM \"AcquisitionRequests\" WHERE \"Id\" = 500"));
        }

        [TestMethod]
        public async Task FormatsAndReleaseProfiles_DriveSearchThroughTheCanonicalContracts()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, new FakeUsenet(), razor: true);
            var wantedId = await CreateWantedMovieAsync(host);
            var profile = (await ReadProfilesAsync(host)).Single(item => item.DefaultFor.Contains(AcquisitionMediaKind.Movie));
            using var created = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/acquisition/custom-formats",
                new SaveCustomFormatDataV1(null, "GRP bonus", false,
                    new([new FormatConditionV1("Group", FormatConditionKind.ReleaseGroup, false, true, "^GRP$", false, null, null, null)]), null));
            Assert.AreEqual(HttpStatusCode.OK, created.StatusCode, await created.Content.ReadAsStringAsync());
            var format = (await created.Content.ReadFromJsonAsync<SavedCustomFormatV1>())!;
            using var updated = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/acquisition/profiles/" + profile.Id,
                new SaveAcquisitionProfileDataV1(profile.Name, profile.MediaKinds, profile.DefaultFor, profile.AllowedQualities, profile.UpgradeAllowed,
                    profile.UpgradeCutoffQuality, null, null, profile.Version, formatScores: new([new CustomFormatScoreV1(format.Id, 500)]), minimumFormatScore: 500));
            Assert.AreEqual(HttpStatusCode.OK, updated.StatusCode, await updated.Content.ReadAsStringAsync());
            using var terms = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/acquisition/release-profiles",
                new SaveReleaseProfileDataV1(null, MediaType.Movie, "Ignore 720p", true, [], ["720p"], null, [], null));
            Assert.AreEqual(HttpStatusCode.OK, terms.StatusCode, await terms.Content.ReadAsStringAsync());

            using var searched = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/wanted/" + wantedId + "/search", new SearchWantedDataV1());
            Assert.AreEqual(HttpStatusCode.OK, searched.StatusCode, await searched.Content.ReadAsStringAsync());
            var candidates = (await searched.Content.ReadFromJsonAsync<BaseDataList<WantedReleaseCandidateV1>>())!;
            Assert.AreEqual(ReleaseDecisionType.Eligible, candidates.Single(candidate => candidate.Title == Feature).ReleaseDecisionTypeId);
            var lower = candidates.Single(candidate => candidate.Title == Lower);
            Assert.AreEqual(ReleaseDecisionType.Rejected, lower.ReleaseDecisionTypeId);
            Assert.AreEqual("ContainsRejectedTerm", lower.ReasonCode);
            using var page = await host.SendAsync(HttpMethod.Get, "/Admin/Acquisition/Profiles/" + profile.Id);
            Assert.AreEqual(HttpStatusCode.OK, page.StatusCode, await page.Content.ReadAsStringAsync());
            StringAssert.Contains(await page.Content.ReadAsStringAsync(), "GRP bonus");
        }

        [TestMethod]
        public async Task Profiles_GrabFreshAllowedReleaseImmediately_AndNeverAddDisallowedQualities()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet { Published = DateTimeOffset.UtcNow.AddMinutes(-10) };
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet, razor: true);
            var wantedId = await CreateWantedMovieAsync(host);
            var profileId = (long)(await host.ScalarAsync("SELECT \"AcquisitionProfileId\" FROM \"AcquisitionProfileDefaults\" WHERE \"AcquisitionMediaKindId\" = 1"))!;

            async Task<HttpResponseMessage> SaveAsync(string[] allowed)
            {
                var version = (long)(await host.ScalarAsync($"SELECT \"Version\" FROM \"AcquisitionProfiles\" WHERE \"Id\" = {profileId}"))!;
                return await host.SendAsync(HttpMethod.Put, "/api/v1/admin/acquisition/profiles/" + profileId, new SaveAcquisitionProfileDataV1("Movies", [AcquisitionMediaKind.Movie, AcquisitionMediaKind.Series, AcquisitionMediaKind.Anime],
                    [AcquisitionMediaKind.Movie, AcquisitionMediaKind.Series, AcquisitionMediaKind.Anime], allowed,
                    false, null, null, null, version));
            }

            // A newly published release is taken immediately, even when a better allowed quality may appear later.
            using (var saved = await SaveAsync(["Bluray-1080p", "WEBDL-1080p"])) Assert.AreEqual(HttpStatusCode.OK, saved.StatusCode, await saved.Content.ReadAsStringAsync());
            await RunAsync<SearchDueWantedV1>(host);
            Assert.AreEqual(1, usenet.Grabbed.Count);
            Assert.AreEqual("grabbed", await host.ScalarAsync($"SELECT \"LastOutcomeKey\" FROM \"WantedItems\" WHERE \"Id\" = {wantedId}"));

            // A release remains disallowed regardless of the target's age.
            using (var saved = await SaveAsync(["Bluray-1080p"])) Assert.AreEqual(HttpStatusCode.OK, saved.StatusCode, await saved.Content.ReadAsStringAsync());
            await host.Fixture.RunSqlAsync("UPDATE \"WantedItems\" SET \"NextSearchAt\" = NULL, \"CreatedAt\" = now() - interval '2 days'");
            using var searched = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/wanted/" + wantedId + "/search", new SearchWantedDataV1());
            var candidates = (await searched.Content.ReadFromJsonAsync<BaseDataList<WantedReleaseCandidateV1>>())!;
            Assert.IsTrue(candidates.All(candidate => candidate.ReleaseDecisionTypeId == ReleaseDecisionType.Rejected));
            await RunAsync<SearchDueWantedV1>(host);
            Assert.AreEqual(1, usenet.Grabbed.Count);
        }

        [TestMethod]
        public async Task AutomaticGrab_PausedAfterSearch_DoesNotReserveButManualGrabStillWorks()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet);
            var wantedId = await CreateWantedMovieAsync(host);
            using var searched = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/wanted/" + wantedId + "/search", new SearchWantedDataV1());
            var candidate = (await searched.Content.ReadFromJsonAsync<BaseDataList<WantedReleaseCandidateV1>>())!
                .First(item => item.ReleaseDecisionTypeId == ReleaseDecisionType.Eligible);

            // Simulate a pause while an automatic indexer request is in flight.
            await host.Fixture.RunSqlAsync("UPDATE \"WantedItems\" SET \"IsPaused\" = TRUE WHERE \"Id\" = " + wantedId);
            await using (var sql = new SqlContext(host.Fixture.Database))
            {
                await sql.BeginAsync(SqlAccessMode.ReadWrite);
                await Assert.ThrowsAsync<ServiceUnavailableException>(async () =>
                    await new LogicContext(sql).ReserveDownloadAsync(new AcquisitionGrabData(wantedId, 1, "late-auto", "Late automatic grab", null, 2, null, null, null)
                    {
                        RequiresActiveMonitoring = true
                    }, default));
            }

            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"Operations\" WHERE \"OperationTypeId\" = 2"));
            using var manuallyGrabbed = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/wanted/" + wantedId + "/grab", new GrabWantedReleaseDataV1(candidate.CandidateId));
            Assert.AreEqual(HttpStatusCode.OK, manuallyGrabbed.StatusCode, await manuallyGrabbed.Content.ReadAsStringAsync());
            Assert.AreEqual(1, usenet.Grabbed.Count);
        }

        [TestMethod]
        public async Task Grab_ConcurrentCallsStartOneDownload_AndArrPlusSwitchesOffSeparately()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet);
            var wantedId = await CreateWantedMovieAsync(host);
            using var searched = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/wanted/" + wantedId + "/search", new SearchWantedDataV1());
            var eligible = (await searched.Content.ReadFromJsonAsync<BaseDataList<WantedReleaseCandidateV1>>())!.Where(candidate => candidate.ReleaseDecisionTypeId == ReleaseDecisionType.Eligible).ToArray();
            Assert.AreEqual(2, eligible.Length);

            // The reservation lets exactly one grab reach the client.
            var responses = await Task.WhenAll(eligible.Select(candidate => host.SendAsync(HttpMethod.Post, "/api/v1/admin/wanted/" + wantedId + "/grab", new GrabWantedReleaseDataV1(candidate.CandidateId))));
            CollectionAssert.AreEquivalent(new[] { HttpStatusCode.OK, HttpStatusCode.BadRequest }, responses.Select(response => response.StatusCode).ToArray());
            Assert.AreEqual(1, usenet.Grabbed.Count);
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"Operations\" WHERE \"OperationTypeId\" = 2"));

            // Requests keep working without Arr+.
            await host.Fixture.RunSqlAsync("UPDATE \"InstanceModules\" SET \"IsEnabled\" = FALSE WHERE \"Key\" = 'Acquisition'");
            using var blocked = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/wanted/" + wantedId + "/search", new SearchWantedDataV1());
            Assert.AreEqual(HttpStatusCode.Forbidden, blocked.StatusCode);
            using var list = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/wanted");
            Assert.AreEqual(HttpStatusCode.OK, list.StatusCode);
        }

        [TestMethod]
        public async Task Sabnzbd_MissingOrOfflineImportFolder_PreventsGrabBeforeSendingToClient()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var sab = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, sab);
            var wantedId = await CreateWantedMovieAsync(host);

            await host.Fixture.RunSqlAsync("UPDATE \"AcquisitionConnections\" SET \"RemotePath\" = NULL, \"LocalPath\" = NULL, \"DownloadStorageMountId\" = NULL WHERE \"AcquisitionConnectionTypeId\" = 2");
            await RunAsync<SearchDueWantedV1>(host);
            Assert.AreEqual(0, sab.Grabbed.Count);
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"Operations\" WHERE \"OperationTypeId\" = 2"));

            using var searched = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/wanted/" + wantedId + "/search", new SearchWantedDataV1());
            var candidate = (await searched.Content.ReadFromJsonAsync<BaseDataList<WantedReleaseCandidateV1>>())!
                .First(item => item.ReleaseDecisionTypeId == ReleaseDecisionType.Eligible);
            using var refused = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/wanted/" + wantedId + "/grab", new GrabWantedReleaseDataV1(candidate.CandidateId));
            Assert.AreEqual(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
            Assert.AreEqual(0, sab.Grabbed.Count);

            await host.Fixture.RunSqlAsync("UPDATE \"AcquisitionConnections\" SET \"RemotePath\" = '/downloads', \"LocalPath\" = '" + downloads.Path.Replace("'", "''", StringComparison.Ordinal) + "' WHERE \"AcquisitionConnectionTypeId\" = 2");
            Directory.Delete(downloads.Path, true);
            using var offline = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/wanted/" + wantedId + "/grab", new GrabWantedReleaseDataV1(candidate.CandidateId));
            Assert.AreEqual(HttpStatusCode.ServiceUnavailable, offline.StatusCode);
            Assert.AreEqual(0, sab.Grabbed.Count);
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"Operations\" WHERE \"OperationTypeId\" = 2"));
            // The fixture owns this folder and still needs to dispose it.
            Directory.CreateDirectory(downloads.Path);
        }

        [TestMethod]
        public async Task Sabnzbd_UsesHighestPriorityCompatibleMediaClient()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var sab = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, sab, razor: true);

            // The series-only connection is ineligible for Movie acquisitions.
            // The movie SAB connection has the best numerical priority among compatible clients.
            foreach (var data in new[]
            {
                new SaveAcquisitionConnectionDataV1("Native news", AcquisitionConnectionType.Usenet, null,
                    null, true, 10, [], null, null, null, maxConnections: 1, host: "news.example.test", useSsl: false),
                new SaveAcquisitionConnectionDataV1("Series SAB", AcquisitionConnectionType.Sabnzbd, "https://sab.example.test",
                    FakeUsenet.ClientKey, true, 1, [], "tv", "/downloads", downloads.Path, mediaTypeIds: [(int)MediaType.Series]),
                new SaveAcquisitionConnectionDataV1("Movie SAB", AcquisitionConnectionType.Sabnzbd, "https://sab.example.test",
                    FakeUsenet.ClientKey, true, 1, [], "films", "/downloads", downloads.Path, mediaTypeIds: [(int)MediaType.Movie])
            })
            {
                using var added = await host.SendAsync(HttpMethod.Post, Connections, data);
                Assert.AreEqual(HttpStatusCode.OK, added.StatusCode, await added.Content.ReadAsStringAsync());
            }

            await CreateWantedMovieAsync(host);
            await RunAsync<SearchDueWantedV1>(host);
            CollectionAssert.AreEqual(new[] { "films" }, sab.GrabbedCategories.ToArray());
        }

        [TestMethod]
        public async Task Sabnzbd_IgnoresOtherMediaTypeConnectionAndFallsBackToGeneric()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var sab = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, sab);

            using var added = await host.SendAsync(HttpMethod.Post, Connections,
                new SaveAcquisitionConnectionDataV1("Series SAB", AcquisitionConnectionType.Sabnzbd, "https://sab.example.test",
                    FakeUsenet.ClientKey, true, 1, [], "tv", "/downloads", downloads.Path, mediaTypeIds: [(int)MediaType.Series]));
            Assert.AreEqual(HttpStatusCode.OK, added.StatusCode, await added.Content.ReadAsStringAsync());

            await CreateWantedMovieAsync(host);
            await RunAsync<SearchDueWantedV1>(host);
            CollectionAssert.AreEqual(new[] { "movies" }, sab.GrabbedCategories.ToArray());
        }

        [TestMethod]
        public async Task Sabnzbd_OnlyOtherMediaTypeDoesNotStartADownload()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var sab = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, sab);
            await host.Fixture.RunSqlAsync("UPDATE \"AcquisitionConnections\" SET \"IsEnabled\" = FALSE WHERE \"AcquisitionConnectionTypeId\" = 2");
            using var added = await host.SendAsync(HttpMethod.Post, Connections,
                new SaveAcquisitionConnectionDataV1("Series SAB", AcquisitionConnectionType.Sabnzbd, "https://sab.example.test",
                    FakeUsenet.ClientKey, true, 1, [], "tv", "/downloads", downloads.Path, mediaTypeIds: [(int)MediaType.Series]));
            Assert.AreEqual(HttpStatusCode.OK, added.StatusCode, await added.Content.ReadAsStringAsync());
            await CreateWantedMovieAsync(host);
            await RunAsync<SearchDueWantedV1>(host);
            Assert.AreEqual(0, sab.GrabbedCategories.Count);
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"Operations\" WHERE \"OperationTypeId\" = 2"));
        }

        [TestMethod]
        public void Selection_RequestedLanguageWinsAmongEqualQuality()
        {
            var profile = new QualityProfile("1", "Test", ["WEBDL-1080p"], ["WEBDL-1080p"], true, "WEBDL-1080p", null, null) { LanguageOrder = ["de"] };
            var offers = new[] { Offer("Example.Movie.2020.1080p.WEB-DL.H264-AAA", "english"), Offer("Example.Movie.2020.German.DL.1080p.WEB-DL.H264-ZZZ", "german") };
            var result = ReleaseSelectionEngine.Select(profile, offers.Select(offer =>
            {
                var judgement = VideoReleaseJudge.Judge(AcquisitionKind.Movie, ["Example Movie"], 2020, null, offer);
                return new SelectionCandidate(offer.Identity, judgement.Parsed, offer.SizeBytes, offer.ConnectionName, offer.ConnectionPriority, offer.PublishedAt, judgement.Evidence,
                    judgement.Coverage) { Languages = judgement.Languages ?? [] };
            }).ToArray());

            Assert.AreEqual("1:german", result.Winner!.Candidate.Id);
        }

        [TestMethod]
        public void Import_PathsStayBelowTheMappingAndUrlsStaySafe()
        {
            Assert.AreEqual("Movie/file.mkv", ImportPlacementLogic.MapRemotePath("/downloads/Movie/file.mkv", "/downloads/"));
            Assert.AreEqual("movies/Some.Release/film.mkv", ImportPlacementLogic.MapRemotePath("/downloads/movies/Some.Release/film.mkv", "/downloads"));
            Assert.IsNull(ImportPlacementLogic.MapRemotePath("/downloads/../etc/passwd", "/downloads"));
            Assert.IsNull(ImportPlacementLogic.MapRemotePath("/downloadsX/file", "/downloads"));
            Assert.IsNull(ImportPlacementLogic.MapRemotePath("/elsewhere/file", "/downloads"));
            if (OperatingSystem.IsLinux())
            {
                Assert.IsTrue(StorageFileSystem.IsMountPoint("/"));
                Assert.IsFalse(StorageFileSystem.IsMountPoint(Path.GetTempPath()));
            }

            using (var temporary = new TemporaryDirectory())
            {
                Assert.IsTrue(StorageFileSystem.AvailableFreeSpace(temporary.Path) is > 0,
                    "The temporary directory should have a real filesystem with measurable free space.");
                Assert.IsNull(StorageFileSystem.AvailableFreeSpace(Path.Combine(temporary.Path, "missing")),
                    "Unknown destinations must never borrow the VM root's free-space reading.");
            }

            Assert.Throws<ArgumentException>(() => new A().Attribute("href", "\u0001javascript:alert(1)"));
            Assert.Throws<ArgumentException>(() => new A().Attribute("href", "java\tscript:alert(1)"));
            new A().Attribute("href", "/Admin/Wanted?Tab=search");
            new A().Attribute("href", "https://www.themoviedb.org/");
        }

        [TestMethod]
        public async Task Connections_ValidateInputAndStayOwnerOnly()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(storage.Path);

            // Indexers may be keyless, download clients may not.
            using var missingKey = await host.SendAsync(HttpMethod.Post, Connections,
                new SaveAcquisitionConnectionDataV1("SAB", AcquisitionConnectionType.Sabnzbd, "https://sab.example.test", null, true, 10, [], null, null, null));
            Assert.AreEqual(HttpStatusCode.BadRequest, missingKey.StatusCode);
            using var badUrl = await host.SendAsync(HttpMethod.Post, Connections,
                new SaveAcquisitionConnectionDataV1("Indexer", AcquisitionConnectionType.Newznab, "ftp://indexer", "key", true, 10, [], null, null, null));
            StringAssert.Contains(await badUrl.Content.ReadAsStringAsync(), "invalid_url");
            using var clientFields = await host.SendAsync(HttpMethod.Post, Connections,
                new SaveAcquisitionConnectionDataV1("Indexer", AcquisitionConnectionType.Newznab, "https://indexer.example.test", "key", true, 10, [], "movies", null, null));
            Assert.AreEqual(HttpStatusCode.BadRequest, clientFields.StatusCode);
            using var halfMapping = await host.SendAsync(HttpMethod.Post, Connections,
                new SaveAcquisitionConnectionDataV1("SAB", AcquisitionConnectionType.Sabnzbd, "https://sab.example.test", "key", true, 10, [], null, "/downloads", null));
            Assert.AreEqual(HttpStatusCode.BadRequest, halfMapping.StatusCode);

            await host.Fixture.RunSqlAsync("UPDATE \"Accounts\" SET \"AccountRoleTypeId\" = 3 WHERE \"Id\" = 41");
            using var denied = await host.SendAsync(HttpMethod.Get, Connections);
            Assert.AreEqual(HttpStatusCode.Forbidden, denied.StatusCode);
        }

        [TestMethod]
        public void Numbering_AbsoluteAndDatedReleases_TakeTheEpisodeTheyMapTo()
        {
            TargetUnit Episode(int season, int number, int absolute, string date) => new(season * 10 + number, season, number, false, absolute, DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture));
            var episodes = new[] { Episode(1, 1, 1, "2020-04-01"), Episode(1, 2, 2, "2020-04-08"), Episode(1, 3, 3, "2020-04-15"), Episode(2, 1, 4, "2021-04-01") };
            (int, int, int)? Resolve(string title) => ReleaseParser.TryParse(title, out var parsed) ? EpisodeNumbering.Resolve(parsed, episodes) : null;

            // The absolute count continues across seasons, a date names its episode, a range across seasons maps to none.
            Assert.AreEqual((2, 1, 1), Resolve("[Grp] Example Show - 04 [1080p]"));
            Assert.AreEqual((1, 2, 2), Resolve("Example.Show.2020.04.08.1080p.WEB-DL-GRP"));
            Assert.IsNull(Resolve("[Grp] Example Show - 03-04 [1080p]"));
            Assert.AreEqual((1, 2, 3), Resolve("Example.Show.S01E02-E03.1080p.WEB-DL-GRP"));

            // The search for the season-two episode takes the absolute release, not another number.
            var season = episodes.Where(episode => episode.ParentNumber == 2).ToArray();
            VideoIdentityMatch Judge(string title) => VideoReleaseJudge.Judge(AcquisitionKind.Anime, ["Example Show"], null, new UnitScope(2, 1, season[0], new UnitSet(season, season)), Offer(title, "x")).Match;
            Assert.AreEqual(VideoIdentityMatch.Matches, Judge("[Grp] Example Show - 04 [1080p]"));
            Assert.AreNotEqual(VideoIdentityMatch.Matches, Judge("[Grp] Example Show - 02 [1080p]"));

            // The import places an absolute file as its episode.
            var placed = ImportPlacementLogic.Plan(MediaType.Series, MediaSubtype.Anime, "Example Show", 2020, "WEBDL-1080p", [new StorageFile("[Grp] Example Show - 04 [1080p].mkv", 1000, DateTime.UtcNow)],
                NamingPatternTests.Defaults, null, episodes: episodes).Single();
            Assert.AreEqual(((decimal?)2, (decimal?)1), (placed.ParentUnitNumber, placed.UnitNumber));

            // The name may carry the absolute number and the air date of the episode it took.
            var named = new Dictionary<MediaType, string>(NamingPatternTests.Defaults)
            {
                [MediaType.Series] = "{Series Title}/Season {season:00}/{Series Title} - S{season:00}E{episode:00} - {absolute:000} - {Air-Date}"
            };
            Assert.AreEqual("Example Show/Season 02/Example Show - S02E01 - 004 - 2021-04-01", ImportPlacementLogic.Plan(MediaType.Series, MediaSubtype.Anime, "Example Show", 2020, "WEBDL-1080p",
                [new StorageFile("[Grp] Example Show - 04 [1080p].mkv", 1000, DateTime.UtcNow)], named, null, episodes: episodes).Single().TargetStem);
        }

        [TestMethod]
        public void Judge_SeasonSearch_TakesPacksAndEveryWantedEpisode_EpisodeSearchOnlyItsOwn()
        {
            // Season 6: episode 1 is on disk, 2 to 4 are missing; season 5 is complete.
            UnitStateData[] states = [new(51, 5, 1, true, true, false), new(61, 6, 1, true, true, false), new(62, 6, 2, true, false, false), new(63, 6, 3, true, false, false), new(64, 6, 4, true, false, false)];
            VideoIdentityMatch Judge(int? episode, string title) =>
                VideoReleaseJudge.Judge(AcquisitionKind.Tv, ["Example Show"], null, AcquisitionSelectionLogic.ReadUnitScope(states, 6, episode), Offer(title, "x"), automatic: false).Match;

            // The whole season: its pack and each missing episode, not one that is there already nor another season.
            Assert.AreEqual(VideoIdentityMatch.ContainsTarget, Judge(null, "Example.Show.S06.1080p.WEB-DL-GRP"));
            Assert.AreEqual(VideoIdentityMatch.Matches, Judge(null, "Example.Show.S06E03.1080p.WEB-DL-GRP"));
            Assert.AreEqual(VideoIdentityMatch.Matches, Judge(null, "Example.Show.S06E01-E02.1080p.WEB-DL-GRP"));
            Assert.AreEqual(VideoIdentityMatch.WrongEpisode, Judge(null, "Example.Show.S06E01.1080p.WEB-DL-GRP"));
            Assert.AreEqual(VideoIdentityMatch.WrongSeason, Judge(null, "Example.Show.S05E02.1080p.WEB-DL-GRP"));

            // One episode: only releases holding it.
            Assert.AreEqual(VideoIdentityMatch.Matches, Judge(3, "Example.Show.S06E03.1080p.WEB-DL-GRP"));
            Assert.AreEqual(VideoIdentityMatch.WrongEpisode, Judge(3, "Example.Show.S06E02.1080p.WEB-DL-GRP"));

            // The automatic season pass takes the pack or the first missing episode; the others follow episode by episode.
            Assert.AreEqual(VideoIdentityMatch.WrongEpisode, VideoReleaseJudge.Judge(AcquisitionKind.Tv, ["Example Show"], null, AcquisitionSelectionLogic.ReadUnitScope(states, 6, null),
                Offer("Example.Show.S06E03.1080p.WEB-DL-GRP", "x")).Match);

            // A Manga searched as a whole takes any release holding a wanted volume; a volume search only its own.
            TargetUnit[] volumes = [new(1, null, 1, false), new(2, null, 2, false), new(3, null, 3, false)];
            MangaIdentityMatch Manga(int? volume, string title) => MangaReleaseJudge.Judge(["Example Manga"],
                new UnitScope(null, volume, volumes[(volume ?? 1) - 1], new UnitSet(volumes, volumes)), Offer(title, "m"), automatic: false).Match;
            Assert.AreEqual(MangaIdentityMatch.Matches, Manga(null, "Example Manga v02 (Digital)"));
            Assert.AreEqual(MangaIdentityMatch.WrongVolume, Manga(null, "Example Manga v07 (Digital)"));
            Assert.AreEqual(MangaIdentityMatch.WrongVolume, Manga(1, "Example Manga v02 (Digital)"));
        }

        [TestMethod]
        public void Selection_NeverLetsAPreferenceRepairAWrongIdentity()
        {
            var profile = new QualityProfile("1", "Test", ["WEBDL-1080p", "WEBDL-720p"], ["WEBDL-1080p", "WEBDL-720p"], true, "WEBDL-1080p", null, null)
            {
                Formats = [(new CustomFormat(1, "Group", false, [new FormatCondition("Group", FormatConditionKind.ReleaseGroup, false, true) { Value = "^GRP$" }]), 500)]
            };
            var offers = new[]
            {
                Offer("Other.Movie.2020.1080p.WEB-DL.H264-GRP", "wrong"),
                Offer("Example.Movie.2020.720p.WEB-DL.H264-OTHER", "right")
            };
            var result = ReleaseSelectionEngine.Select(profile, offers.Select(offer =>
            {
                var judgement = VideoReleaseJudge.Judge(AcquisitionKind.Movie, ["Example Movie"], 2020, null, offer);
                return new SelectionCandidate(offer.Identity, judgement.Parsed, offer.SizeBytes, offer.ConnectionName, offer.ConnectionPriority, offer.PublishedAt, judgement.Evidence,
                    judgement.Coverage);
            }).ToArray());

            Assert.AreEqual("1:right", result.Winner!.Candidate.Id);
            Assert.AreEqual(SelectionOutcome.Usable, result.Outcome);
        }

        [TestMethod]
        public void Newznab_ParsesCapabilitiesAndKeepsUsenetLinksOnly()
        {
            var caps = NewznabClient.ParseCapabilities(XDocument.Parse(FakeUsenet.Capabilities), DateTimeOffset.UnixEpoch);
            Assert.IsTrue(caps.Supports(NewznabSearchMode.Movie, "imdbid"));
            Assert.IsTrue(caps.Offers(2040));
            Assert.IsFalse(caps.Offers(5000));

            var items = NewznabClient.ParseItems("https://indexer.example.test", XDocument.Parse("""
                <rss><channel>
                  <item><title>A.Release</title><guid>a</guid><enclosure url="/getnzb/a" length="10" /></item>
                  <item><title>B.Release</title><guid>b</guid><link>magnet:?xt=urn:btih:abc</link></item>
                </channel></rss>
                """));
            Assert.AreEqual("https://indexer.example.test/getnzb/a", items[0].DownloadUri!.ToString());
            Assert.IsNull(items[1].DownloadUri);
        }

        [TestMethod]
        public void Newznab_ReadsWhatAFreeSearchShows()
        {
            // Every category, grabs, files and, for a torrent, seeders and peers, as extended attributes name them.
            var item = NewznabClient.ParseItems("https://indexer.example.test", XDocument.Parse("""
                <rss xmlns:newznab="http://www.newznab.com/DTD/2010/feeds/attributes/"><channel>
                  <item><title>A.Release</title><guid>a</guid><enclosure url="/getnzb/a" length="10" />
                    <newznab:attr name="category" value="5000" /><newznab:attr name="category" value="5070" /><newznab:attr name="grabs" value="312" />
                    <newznab:attr name="files" value="41" /><newznab:attr name="seeders" value="12" /><newznab:attr name="peers" value="15" />
                    <newznab:attr name="tvmazeid" value="44" /><newznab:attr name="grabs" value="-1" /></item>
                </channel></rss>
                """))[0];
            CollectionAssert.AreEqual(new[] { 5000, 5070 }, item.Categories.ToArray());
            Assert.AreEqual((312, 41, 12, 15, "44"), (item.Grabs, item.Files, item.Seeders, item.Peers, item.TvMazeId));
        }

        [TestMethod]
        public void IndexerSearchQuery_SendsTheTokensAnIndexerTakes_AndWordsForTheRest()
        {
            var query = IndexerSearchQuery.Parse(IndexerSearchType.Tv, " Frieren {Season:1} {Episode:05} {ImdbId:tt0111161} {Author:Nobody} ");
            Assert.AreEqual("Frieren", query.Text);
            Assert.AreEqual("0111161", query.Parameters["imdbid"]);
            Assert.IsFalse(query.Parameters.ContainsKey("author"), "A token of another type is dropped.");

            // An indexer with its TV search gets season and episode as parameters; one without it the words, never an id.
            var tv = new NewznabCapabilities(DateTimeOffset.UnixEpoch, new Dictionary<NewznabSearchMode, string[]>
                { [NewznabSearchMode.Search] = ["q"], [NewznabSearchMode.TvSearch] = ["q", "season", "ep"] });
            var (mode, text, parameters) = query.For(tv);
            Assert.AreEqual(NewznabSearchMode.TvSearch, mode);
            Assert.AreEqual("Frieren", text);
            CollectionAssert.AreEquivalent(new[] { "season=1", "ep=5" }, parameters.Select(pair => pair.Key + "=" + pair.Value).ToArray());
            (mode, text, parameters) = query.For(NewznabCapabilities.TextOnly(DateTimeOffset.UnixEpoch));
            Assert.AreEqual(NewznabSearchMode.Search, mode);
            Assert.AreEqual("Frieren S01E05", text);
            Assert.AreEqual(0, parameters.Count);

            // A film's year; a game's tokens only add words; a free search has no tokens.
            Assert.AreEqual("year=1999", string.Join(',', IndexerSearchQuery.Parse(IndexerSearchType.Movie, "Matrix {Year:1999}").Parameters.Select(pair => pair.Key + "=" + pair.Value)));
            Assert.AreEqual("GTA 6 PS5 2026", IndexerSearchQuery.Parse(IndexerSearchType.Game, "GTA 6 {Platform:PS5} {Year:2026}").For(tv).Text);
            Assert.AreEqual("x", IndexerSearchQuery.Parse(IndexerSearchType.Search, "x {Season:1}").Words());
            Assert.IsTrue(IndexerSearchQuery.Parse(IndexerSearchType.Movie, "{ImdbId:nope}").IsEmpty);
        }

        [TestMethod]
        public void Sabnzbd_FailuresOnlyBlameTheReleaseForReleaseFaults()
        {
            var history = SabnzbdClient.ParseHistoryResponse("""
                {"history":{"slots":[
                  {"nzo_id":"a","status":"Failed","fail_message":"Not enough articles"},
                  {"nzo_id":"b","status":"Failed","fail_message":"Disk full"},
                  {"nzo_id":"c","status":"Extracting"},
                  {"nzo_id":"d","status":"Completed","storage":"/downloads/d"}]}}
                """);
            Assert.IsTrue(SabnzbdFailureKinds.IsReleaseFault(history.Jobs[0].FailureKind));
            Assert.IsTrue(history.Jobs[1].IsFailed);
            Assert.IsFalse(SabnzbdFailureKinds.IsReleaseFault(history.Jobs[1].FailureKind));
            Assert.IsFalse(history.Jobs[2].IsFailed || history.Jobs[2].IsCompleted);
            Assert.AreEqual("/downloads/d", history.Jobs[3].StoragePath);
        }

        [TestMethod]
        public async Task IndexerSearch_AsksEveryIndexer_NamesEachAnswer_AndSavesTheFileWithoutTheLink()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet);
            using (var created = await host.SendAsync(HttpMethod.Post, Connections,
                new SaveAcquisitionConnectionDataV1("Broken", AcquisitionConnectionType.Newznab, "https://broken.example.test/", FakeUsenet.IndexerKey, true, 20, [], null, null, null)))
            {
                Assert.AreEqual(HttpStatusCode.OK, created.StatusCode, await created.Content.ReadAsStringAsync());
            }

            // The indexer's links carry its key, as real ones do; its extended attributes name category, grabs, files and peers.
            usenet.Results = $"""
                <rss xmlns:newznab="http://www.newznab.com/DTD/2010/feeds/attributes/"><channel>
                  <item><title>Example.Movie.1999.German.DL.1080p.WEB-DL.H264-GRP</title><guid>new</guid><pubDate>Tue, 06 Oct 2026 10:00:00 +0000</pubDate>
                    <enclosure url="https://indexer.example.test/getnzb/new?apikey={FakeUsenet.IndexerKey}" length="2000000000" />
                    <newznab:attr name="category" value="2000" /><newznab:attr name="category" value="2040" /><newznab:attr name="grabs" value="312" />
                    <newznab:attr name="files" value="41" /><newznab:attr name="imdb" value="0133093" /></item>
                  <item><title>Example.Movie.1999.2160p.BluRay.x265-GRP</title><guid>torrent</guid><pubDate>Mon, 05 Oct 2026 10:00:00 +0000</pubDate>
                    <enclosure url="https://indexer.example.test/download/torrent.torrent?apikey={FakeUsenet.IndexerKey}" length="9000000000" />
                    <newznab:attr name="seeders" value="12" /><newznab:attr name="peers" value="15" /></item>
                </channel></rss>
                """;
            var capabilities = System.Text.Json.JsonSerializer.Serialize(NewznabClient.ParseCapabilities(XDocument.Parse(FakeUsenet.Capabilities), DateTimeOffset.UnixEpoch));
            await host.Fixture.RunSqlAsync("UPDATE \"AcquisitionConnections\" SET \"Capabilities\" = '" + capabilities + "'::jsonb WHERE \"Name\" = 'Indexer'");
            using var sources = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/indexer-search/indexers");
            var indexers = (await sources.Content.ReadFromJsonAsync<BaseDataList<IndexerSearchSourceV1>>())!;
            CollectionAssert.AreEqual(new[] { "Broken", "Indexer" }, indexers.Select(indexer => indexer.Name).Order().ToArray());
            CollectionAssert.AreEqual(new[] { 2000, 2040 }, indexers.Single(indexer => indexer.Name == "Indexer").Categories);

            // Every indexer answers on its own: the one with releases, the broken one with its reason; the releases come newest first.
            using var searched = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/indexer-search", new IndexerSearchDataV1("Example {ImdbId:tt0133093}", IndexerSearchType.Movie));
            var json = await searched.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, searched.StatusCode, json);
            Assert.IsFalse(json.Contains(FakeUsenet.IndexerKey, StringComparison.Ordinal) || json.Contains("getnzb", StringComparison.Ordinal), "No release link reaches the browser.");
            var result = (await searched.Content.ReadFromJsonAsync<IndexerSearchResultV1>())!;
            Assert.AreEqual(2, result.Releases.Count);
            var (nzb, torrent) = (result.Releases[0], result.Releases[1]);
            Assert.IsTrue(result.Releases.All(release => release.IndexerName == "Indexer" && release.ReleaseId.Length == 32));
            Assert.AreEqual(ReleaseProtocol.Usenet, nzb.ReleaseProtocolId);
            CollectionAssert.AreEqual(new[] { 2000, 2040 }, nzb.Categories);
            Assert.AreEqual((312, 41, "tt0133093"), (nzb.Grabs, nzb.Files, nzb.ImdbId));
            Assert.IsNull(nzb.Seeders);
            CollectionAssert.Contains(nzb.Languages, "de");
            Assert.IsNotNull(nzb.QualityKey);
            Assert.AreEqual((ReleaseProtocol.Torrent, 12, 3), (torrent.ReleaseProtocolId, torrent.Seeders, torrent.Leechers));
            var broken = result.Indexers.Single(indexer => indexer.Name == "Broken");
            Assert.AreEqual("acquisition_unavailable", broken.ErrorKey);
            Assert.IsNull(broken.Count);
            Assert.AreEqual(2, result.Indexers.Single(indexer => indexer.Name == "Indexer").Count);
            var sent = usenet.IndexerHosts.Count;

            // Chosen indexers only, and a category none of them offers asks nobody.
            using var chosen = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/indexer-search", new IndexerSearchDataV1("Example", indexerIds: [broken.Id]));
            Assert.AreEqual(1, (await chosen.Content.ReadFromJsonAsync<IndexerSearchResultV1>())!.Indexers.Count);
            using var other = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/indexer-search", new IndexerSearchDataV1("Example", categories: [5000], indexerIds: [result.Indexers.Single(indexer => indexer.Name == "Indexer").Id]));
            Assert.AreEqual("category_not_offered", (await other.Content.ReadFromJsonAsync<IndexerSearchResultV1>())!.Indexers.Single().ErrorKey);
            Assert.AreEqual(sent + 1, usenet.IndexerHosts.Count);

            // The NZB is fetched by Jularr and handed over as a file; an unknown release is refused.
            using var file = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/indexer-search/releases/" + nzb.ReleaseId + "/file");
            Assert.AreEqual(HttpStatusCode.OK, file.StatusCode, await file.Content.ReadAsStringAsync());
            var saved = file.Content.Headers.ContentDisposition;
            Assert.AreEqual("Example.Movie.1999.German.DL.1080p.WEB-DL.H264-GRP.nzb", saved?.FileNameStar ?? saved?.FileName?.Trim('"'), saved?.ToString());
            using var unknown = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/indexer-search/releases/" + new string('0', 32) + "/file");
            Assert.AreEqual(HttpStatusCode.BadRequest, unknown.StatusCode);
        }

        private static ReleaseOffer Offer(string title, string guid) =>
            new(title, 1, "Indexer", 25, guid, new Uri("https://indexer.example.test/" + guid), null, 2_000_000_000, DateTimeOffset.UtcNow, ["title"]);

        // A series takes its seasons and episodes from TheTVDB only.
        private static async Task SaveTvdbKeyAsync(Host host)
        {
            var tvdb = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"Providers\" WHERE \"Key\" = 'tvdb'"))!;
            using var saved = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/providers/" + tvdb + "/secret", new SaveProviderSecretDataV1(FakeUsenet.TvdbKey));
            Assert.AreEqual(HttpStatusCode.OK, saved.StatusCode, await saved.Content.ReadAsStringAsync());
        }

        // The overview's numbers: the worker's pass writes each client's pace into 5-minute buckets (old rows leave), a week of finished downloads is counted by day,
        // and the storages and VPN profiles come with their space and tunnel.
        [TestMethod]
        public async Task DownloadStatistics_SpeedBuckets_DaysStorageAndTunnels_AreRecordedAndRead()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, new FakeUsenet());
            var sab = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"AcquisitionConnections\" WHERE \"Name\" = 'SAB'"))!;
            var mount = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"StorageMounts\" ORDER BY \"Id\" LIMIT 1"))!;
            const string today = "(date_trunc('day', timezone('UTC', now())) AT TIME ZONE 'UTC') + interval '1 second'";
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (801, 1, 'Stat Film');
                INSERT INTO "WantedItems" ("Id", "WorkId") VALUES (801, 801);
                INSERT INTO "AcquisitionReleases" ("Id", "WantedItemId", "ReleaseIdentity", "Title", "AcquisitionReleaseStatusTypeId")
                VALUES (1, 801, 's-1', 'R1', 1), (2, 801, 's-2', 'R2', 2), (3, 801, 's-3', 'R3', 2), (4, 801, 's-4', 'R4', 2), (5, 801, 's-5', 'R5', 2), (6, 801, 's-6', 'R6', 2);
                INSERT INTO "Operations" ("Id", "OperationTypeId", "OperationStatusTypeId", "AcquisitionReleaseId", "AcquisitionConnectionId", "SizeBytes", "RemainingBytes", "EtaSeconds",
                    "DownloadStateTypeId", "ErrorKey", "FinishedAt")
                VALUES
                    (1, 2, 2, 1, {sab}, 1000, 500, 10, 2, NULL, NULL),
                    (2, 2, 3, 2, {sab}, 300, NULL, NULL, NULL, NULL, {today}),
                    (3, 2, 3, 3, {sab}, 100, NULL, NULL, NULL, NULL, {today}),
                    (4, 2, 4, 4, {sab}, NULL, NULL, NULL, NULL, 'download_failed', {today}),
                    (5, 2, 3, 5, {sab}, 40, NULL, NULL, NULL, NULL, {today} - interval '2 days'),
                    (6, 2, 3, 6, {sab}, 999, NULL, NULL, NULL, NULL, {today} - interval '10 days');
                UPDATE "DownloadStorageSettings" SET "IncompleteStorageMountId" = {mount}, "IncompletePath" = 'Incomplete', "IncompleteFilesystemIdentity" = 'fs',
                    "CompleteStorageMountId" = {mount}, "CompletePath" = 'Complete', "CompleteFilesystemIdentity" = 'fs', "FreeSpaceReserveBytes" = 1000 WHERE "DownloadStorageAreaId" = 1;
                INSERT INTO "StorageMountStates" ("StorageMountId", "StorageAvailabilityTypeId", "CheckedAt", "FreeBytes", "TotalBytes") VALUES ({mount}, 1, now(), 4000, 10000)
                ON CONFLICT ("StorageMountId") DO UPDATE SET "StorageAvailabilityTypeId" = 1, "CheckedAt" = now(), "FreeBytes" = 4000, "TotalBytes" = 10000;
                UPDATE "InstanceModules" SET "IsEnabled" = TRUE WHERE "Key" = 'Vpn';
                INSERT INTO "VpnProfiles" ("Id", "Name", "ProtectedConfiguration", "EndpointHost", "EndpointPort", "TunnelAddresses", "DnsServers", "HasIpv6Route")
                VALUES (1, 'Tunnel A', '\x00', 'vpn.example.test', 51820, ARRAY['10.0.0.2/32'], ARRAY['10.0.0.1'], FALSE);
                INSERT INTO "DownloadSpeedSamples" ("ClientKey", "BucketStart", "ByteSum", "SampleCount")
                VALUES ('Sabnzbd-{sab}', to_timestamp(floor(extract(epoch FROM now()) / 300) * 300) - interval '2 hours', 1000, 4),
                    ('Sabnzbd-{sab}', now() - interval '9 days', 5, 1);
                """);

            // Two passes of the worker in the same bucket average to the pace (500 left in 10 seconds is 50 a second); the row of 9 days ago leaves.
            await using (var scope = host.Services.CreateAsyncScope())
            {
                var record = scope.ServiceProvider.GetRequiredService<Jularr.Backend.Service.Admin.Activity.V1.RecordDownloadSpeedsV1>();
                Assert.IsTrue((await record.ExecuteAsync<UpdateResult>(new AcquisitionCycleParametersV1(), default)).Success);
                Assert.IsTrue((await record.ExecuteAsync<UpdateResult>(new AcquisitionCycleParametersV1(), default)).Success);
            }

            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"DownloadSpeedSamples\" WHERE \"BucketStart\" < now() - interval '8 days'"));
            using var response = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/activity/download-statistics");
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            var statistics = (await response.Content.ReadFromJsonAsync<DownloadStatisticsV1>())!;
            Assert.AreEqual(5, statistics.BucketMinutes);
            var line = statistics.Speeds.Single(speed => speed.Key == "Sabnzbd-" + sab);
            Assert.AreEqual(288, line.BytesPerSecond.Length);
            Assert.AreEqual(50L, line.BytesPerSecond[^1], "Two passes of 50 a second.");
            Assert.AreEqual(250L, line.BytesPerSecond.Single(value => value == 250), "The earlier bucket's average.");
            Assert.AreEqual(250L, line.PeakBytesPerSecond);
            Assert.AreEqual(1, line.BytesPerSecond.Count(value => value == 250));

            Assert.AreEqual(7, statistics.Days.Count);
            var last = statistics.Days[^1];
            Assert.AreEqual((2, 400L, 1, 66.7m), (last.CompletedCount, last.CompletedBytes, last.FailedCount, last.SuccessPercent));
            Assert.AreEqual((1, 40L, 0, 100m), (statistics.Days[4].CompletedCount, statistics.Days[4].CompletedBytes, statistics.Days[4].FailedCount, statistics.Days[4].SuccessPercent));
            Assert.AreEqual((0, 0L, 0), (statistics.Days[5].CompletedCount, statistics.Days[5].CompletedBytes, statistics.Days[5].FailedCount));
            Assert.IsNull(statistics.Days[5].SuccessPercent, "A day without finished downloads has no rate.");
            Assert.AreEqual(7, statistics.Days.Select(day => day.Day).Distinct().Count());

            var spaces = statistics.Storages;
            CollectionAssert.AreEqual(new[] { false, true }, spaces.Select(space => space.IsComplete).ToArray());
            Assert.IsTrue(spaces.All(space => space is { DownloadStorageAreaId: DownloadStorageArea.Usenet, FreeBytes: 4000, TotalBytes: 10000, ReserveBytes: 1000 } && space.StorageMountId == mount));
            var tunnel = statistics.Tunnels.Single();
            Assert.AreEqual(("Tunnel A", Jularr.Backend.Data.Admin.Network.V1.VpnTunnelPhase.Stopped, null, 0L, 0L), (tunnel.Name, tunnel.Phase, tunnel.UptimeSeconds, tunnel.ReceivedBytes, tunnel.SentBytes));

            // A media manager may read media but not the settings: speeds and days stay, mount and VPN profile names do not.
            await host.Fixture.RunSqlAsync("UPDATE \"Accounts\" SET \"AccountRoleTypeId\" = 3 WHERE \"Id\" = 41");
            using var limited = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/activity/download-statistics");
            Assert.AreEqual(HttpStatusCode.OK, limited.StatusCode, await limited.Content.ReadAsStringAsync());
            var reduced = (await limited.Content.ReadFromJsonAsync<DownloadStatisticsV1>())!;
            Assert.AreEqual((0, 0), (reduced.Tunnels.Count, reduced.Storages.Count));
            Assert.AreEqual((7, true), (reduced.Days.Count, reduced.Speeds.Count > 0));
        }

        private static async Task<Host> CreateHostAsync(string storage, string downloads, FakeUsenet usenet, bool razor = false, IReadOnlyList<string>? downloadAreas = null)
        {
            // Jularr's own downloaders write into areas of their own, each a local path the host allows.
            var settings = (downloadAreas ?? []).Select((path, index) => (Key: "Storage:LocalPaths:" + (index + 2).ToString(System.Globalization.CultureInfo.InvariantCulture), Value: path))
                .ToDictionary(entry => entry.Key, entry => entry.Value);
            var host = await LibraryTests.CreateHostAsync(storage, razor, settings: settings, services: services =>
            {
                services.AddHttpClient<NewznabClient>().ConfigurePrimaryHttpMessageHandler(() => usenet);
                services.AddHttpClient<SabnzbdClient>().ConfigurePrimaryHttpMessageHandler(() => usenet);
                services.AddHttpClient<Jularr.Integrations.Logic.Qbittorrent.QbittorrentClient>().ConfigurePrimaryHttpMessageHandler(() => usenet);
                services.AddHttpClient<TmdbClient>().ConfigurePrimaryHttpMessageHandler(() => usenet);
                services.AddHttpClient<Jularr.Integrations.Logic.Tvdb.TvdbClient>().ConfigurePrimaryHttpMessageHandler(() => usenet);
                services.AddHttpClient<Jularr.Integrations.Logic.Plex.PlexServerClient>().ConfigurePrimaryHttpMessageHandler(() => usenet);
            });

            // A writable movie library and one indexer plus one client.
            var mountId = await LibraryTests.CreateMountAsync(host);
            await host.Fixture.RunSqlAsync("UPDATE \"StorageMounts\" SET \"IsReadOnly\" = FALSE");
            Directory.CreateDirectory(Path.Combine(storage, mountId.ToString(System.Globalization.CultureInfo.InvariantCulture), "Movies"));
            await LibraryTests.CreateRootAsync(host, mountId, "Movies", MediaType.Movie);
            foreach (var data in new[]
            {
                new SaveAcquisitionConnectionDataV1("Indexer", AcquisitionConnectionType.Newznab, "https://indexer.example.test/", FakeUsenet.IndexerKey, true, 10, [], null, null, null),
                new SaveAcquisitionConnectionDataV1("SAB", AcquisitionConnectionType.Sabnzbd, "https://sab.example.test", FakeUsenet.ClientKey, true, 10, [], "movies", "/downloads", downloads)
            })
            {
                using var created = await host.SendAsync(HttpMethod.Post, Connections, data);
                Assert.AreEqual(HttpStatusCode.OK, created.StatusCode, await created.Content.ReadAsStringAsync());
            }

            return host;
        }

        // The editor's fields of a profile's media types and defaults, as the page posts them.
        private static IEnumerable<KeyValuePair<string, string>> KindFields(AcquisitionProfileDetailsV1 profile) =>
            profile.MediaKinds.Select(kind => new KeyValuePair<string, string>("MediaKinds", kind.ToString()))
                .Concat(profile.DefaultFor.Select(kind => new KeyValuePair<string, string>("DefaultFor", kind.ToString())));

        private static async Task<IReadOnlyList<AcquisitionProfileDetailsV1>> ReadProfilesAsync(Host host)
        {
            using var response = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/acquisition/profiles");
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<BaseDataList<AcquisitionProfileDetailsV1>>())!;
        }

        [TestMethod]
        public async Task AutomaticSearch_OnDemand_TakesTheBestReleaseAtOnce()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet, razor: true);
            var wantedId = await CreateWantedMovieAsync(host);

            // The button on the target's page starts a search run and returns at once; the run searches like the schedule and grabs the winner without waiting for the next cycle.
            var workId = (long)(await host.ScalarAsync("SELECT \"WorkId\" FROM \"WantedItems\" WHERE \"Id\" = " + wantedId))!;
            using var page = await host.SendAsync(HttpMethod.Get, "/Admin/Works/" + workId);
            var html = await page.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, page.StatusCode, html);
            using var searched = await host.SendAsync(HttpMethod.Post, "/Admin/Works/" + workId + "?handler=Automatic",
                new Dictionary<string, string> { ["__RequestVerificationToken"] = LibraryTests.Token(html) });
            Assert.AreEqual(HttpStatusCode.Redirect, searched.StatusCode, await searched.Content.ReadAsStringAsync());
            StringAssert.StartsWith(searched.Headers.Location!.OriginalString, "/Admin/Works?searchJob=");
            Assert.AreEqual(0, usenet.Grabbed.Count);
            await using (var scope = host.Services.CreateAsyncScope())
            {
                await OperationWorker.RunNextAsync(scope.ServiceProvider, NullLogger.Instance, OperationType.AcquisitionSearch, CancellationToken.None, CancellationToken.None);
            }

            Assert.AreEqual(1, usenet.Grabbed.Count);
            Assert.AreEqual("grabbed", await host.ScalarAsync($"SELECT \"OutcomeKey\" FROM \"AcquisitionSearchTargets\" WHERE \"WantedItemId\" = {wantedId}"));

            // While it downloads, the film is not searched again.
            using var again = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/wanted/" + wantedId + "/search/automatic", new SearchWantedDataV1());
            Assert.AreEqual(HttpStatusCode.BadRequest, again.StatusCode);
            StringAssert.Contains(await again.Content.ReadAsStringAsync(), "in_use");
        }

        [TestMethod]
        public async Task Connections_ListByRole_AndATestSearchCountsAsAQuery()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet, razor: true);

            // A role keeps one kind of connection, in the list and on its tab.
            using var clients = await host.SendAsync(HttpMethod.Get, Connections + "?acquisitionConnectionRoleId=2");
            var listed = (await clients.Content.ReadFromJsonAsync<PageResult<AcquisitionConnectionDetailsV1>>())!.Items;
            Assert.IsTrue(listed.Count > 0 && listed.All(item => item.AcquisitionConnectionTypeId == AcquisitionConnectionType.Sabnzbd));
            using var tab = await host.SendAsync(HttpMethod.Get, "/Admin/Downloads/Clients");
            var html = await tab.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, tab.StatusCode, html);
            StringAssert.Contains(html, "Add client");
            StringAssert.Contains(html, "Type=Qbittorrent");
            Assert.IsFalse(html.Contains("Configure download storage", StringComparison.Ordinal), "An external client keeps its own folders.");
            using var storagePolicy = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/storage/downloads/1");
            Assert.AreEqual(HttpStatusCode.OK, storagePolicy.StatusCode, await storagePolicy.Content.ReadAsStringAsync());
            var downloadStorage = await storagePolicy.Content.ReadFromJsonAsync<Jularr.Backend.Data.Admin.Storage.V1.DownloadStorageSettingsV1>();
            Assert.IsNull(downloadStorage!.IncompleteStorageMountId);
            Assert.IsNull(downloadStorage.CompleteStorageMountId);
            Assert.IsNull(downloadStorage.MaxJobBytes);
            Assert.IsNull(downloadStorage.FreeSpaceReserveBytes);
            Assert.IsFalse(html.Contains("Add indexer", StringComparison.Ordinal));

            // A news server is entered as server, port and SSL; the fields show their form and explain themselves behind the (i).
            using var newsForm = await host.SendAsync(HttpMethod.Get, "/Admin/Downloads/Servers?Type=Usenet");
            var page = await newsForm.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, newsForm.StatusCode, page);
            StringAssert.Contains(page, "Configure download storage");
            // The new server lives in its dialog.
            var dialogStart = page.IndexOf("id=\"connection-editor\"", StringComparison.Ordinal);
            Assert.IsTrue(dialogStart >= 0, "The add dialog is open.");
            var news = page[dialogStart..page.IndexOf("</dialog>", dialogStart, StringComparison.Ordinal)];
            StringAssert.Contains(news, "placeholder=\"news.newshosting.com\"");
            StringAssert.Contains(news, "placeholder=\"563 with SSL, 119 without\"");
            StringAssert.Contains(news, "role=\"tooltip\"");
            StringAssert.Contains(news, "Empty uses 563 with SSL and 119 without.");
            Assert.IsFalse(news.Contains("name=\"BaseUrl\"", StringComparison.Ordinal));
            Assert.IsFalse(news.Contains("placeholder=\"\"", StringComparison.Ordinal));

            // A test search lists what the indexer returns and uses one of its daily queries.
            var indexerId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"AcquisitionConnections\" WHERE \"AcquisitionConnectionTypeId\" = 1 ORDER BY \"Id\" LIMIT 1"))!;
            using var searched = await host.SendAsync(HttpMethod.Post, Connections + "/" + indexerId + "/search", new SearchAcquisitionConnectionDataV1("Example"));
            Assert.AreEqual(HttpStatusCode.OK, searched.StatusCode, await searched.Content.ReadAsStringAsync());
            var releases = (await searched.Content.ReadFromJsonAsync<BaseDataList<IndexerReleaseV1>>())!;
            Assert.IsTrue(releases.Any(release => release.Title == "Example.Movie.1999.1080p.WEB-DL.H264-GRP"));
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"QueryCount\" = 1 FROM \"AcquisitionConnections\" WHERE \"Id\" = " + indexerId));

            // At the daily limit the indexer is not asked.
            await host.Fixture.RunSqlAsync("UPDATE \"AcquisitionConnections\" SET \"QueryLimit\" = 1 WHERE \"Id\" = " + indexerId);
            using var limited = await host.SendAsync(HttpMethod.Post, Connections + "/" + indexerId + "/search", new SearchAcquisitionConnectionDataV1("Example"));
            Assert.AreEqual(HttpStatusCode.ServiceUnavailable, limited.StatusCode);
            StringAssert.Contains(await limited.Content.ReadAsStringAsync(), "acquisition_query_limit_reached");
        }

        // As Sonarr's RSS sync: a new release of the feed about a wanted title is judged by its selection and grabbed at once; no search follows.
        [TestMethod]
        public async Task Feed_NewReleaseOfAWantedMovie_IsGrabbedFromTheFeed_WithoutASearch_AndASeenReleaseIsNotReprocessed()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet);
            var wantedId = await CreateWantedMovieAsync(host);
            await host.Fixture.RunSqlAsync("UPDATE \"WantedItems\" SET \"NextSearchAt\" = 'infinity'");
            Task<object?> QueriesAsync() => host.ScalarAsync("SELECT \"QueryCount\" FROM \"AcquisitionConnections\" WHERE \"Name\" = 'Indexer'");

            // The first read of an indexer only learns what is there: its releases are seen, nothing is grabbed.
            usenet.Results = FeedOf(("Example.Movie.2020.720p.WEB-DL.H264-OLD", "old"));
            await RunAsync<SyncFeedsV1>(host);
            Assert.AreEqual(0, usenet.Grabbed.Count);
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"FeedReleases\""));
            Assert.AreEqual(1, await QueriesAsync());

            // A new release of another title leaves the target alone; one of its own is grabbed from the feed, and the indexer was asked only for its feed.
            usenet.Results = FeedOf(("Example.Movie.2020.720p.WEB-DL.H264-OLD", "old"), ("Unrelated.Film.2021.1080p.WEB-DL.H264-GRP", "other"));
            await RunAsync<SyncFeedsV1>(host);
            Assert.AreEqual(0, usenet.Grabbed.Count);
            usenet.Results = FeedOf(("Example.Movie.2020.720p.WEB-DL.H264-OLD", "old"), ("Unrelated.Film.2021.1080p.WEB-DL.H264-GRP", "other"), (Feature, "feature"));
            await RunAsync<SyncFeedsV1>(host);
            CollectionAssert.AreEqual(new[] { "https://indexer.example.test/getnzb/feature" }, usenet.Grabbed);
            Assert.AreEqual(3, await QueriesAsync());
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"NextSearchAt\" = 'infinity' AND \"LastOutcomeKey\" = 'grabbed' FROM \"WantedItems\" WHERE \"Id\" = " + wantedId));
            Assert.AreEqual(3L, await host.ScalarAsync("SELECT count(*) FROM \"FeedReleases\""));

            // A restart does not reprocess what was seen, and no search follows the grab.
            await RunAsync<SyncFeedsV1>(host);
            await RunAsync<SearchDueWantedV1>(host);
            Assert.AreEqual(1, usenet.Grabbed.Count);
            Assert.AreEqual(4, await QueriesAsync());

            // Seen releases leave after 14 days.
            await host.Fixture.RunSqlAsync("UPDATE \"FeedReleases\" SET \"SeenAt\" = now() - interval '15 days' WHERE \"ReleaseKey\" = 'old'");
            usenet.Results = FeedOf(("Unrelated.Film.2021.1080p.WEB-DL.H264-GRP", "other"), (Feature, "feature"));
            await RunAsync<SyncFeedsV1>(host);
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"FeedReleases\" WHERE \"ReleaseKey\" = 'old'"));
        }

        // The language of a file counts as a quality does: a film whose file is in the original language, while the requester's first language is another, is wanted below its cutoff
        // for that reason, and only the feed offers the release that replaces it; a release in the original language again does not.
        [TestMethod]
        public async Task Feed_ReleaseInTheFirstLanguage_ReplacesAFileInTheOriginalLanguage_ShownInWantedAsALanguage()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet);
            await CreateWantedMovieAsync(host);
            await host.Fixture.RunSqlAsync("""
                UPDATE "Works" SET "OriginalLanguage" = 'ja';
                UPDATE "WantedItems" SET "NextSearchAt" = 'infinity';
                INSERT INTO "WorkEditions" ("Id", "WorkId") SELECT 900, "Id" FROM "Works";
                INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") SELECT 900, "Id", 900 FROM "Works";
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "MediaAssetTypeId") SELECT 900, "Id", 900, 1 FROM "Works";
                INSERT INTO "StoredFiles" ("Id", "LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MediaAssetId", "QualityKey", "ReleaseName", "ReleaseLanguages")
                    SELECT 900, "Id", 'Example Movie (2020)/Example Movie (2020).mkv', 7, now(), now(), 900, 'WEBDL-1080p', 'Example.Movie.2020.1080p.WEB-DL.H264-OLD', '{ja}' FROM "LibraryRoots" WHERE "RelativePath" = 'Movies';
                """);

            // Its audio is Japanese and the requester asked in German: the film is below its cutoff for its language, and says so.
            using var listed = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/wanted?pageSize=50&wantedViewTypeId=" + (int)WantedViewType.CutoffUnmet);
            var item = (await listed.Content.ReadFromJsonAsync<PageResult<WantedDetailsV1>>())!.Items.Single();
            Assert.IsTrue(item.IsLanguageOpen);

            // The first read learns the feed; a release in the original language again changes nothing, one in German replaces the file.
            usenet.Results = FeedOf(("Example.Movie.2020.720p.WEB-DL.H264-SEEN", "seen"));
            await RunAsync<SyncFeedsV1>(host);
            usenet.Results = FeedOf(("Example.Movie.2020.720p.WEB-DL.H264-SEEN", "seen"), ("Example.Movie.2020.1080p.WEB-DL.H264-AGAIN", "again"));
            await RunAsync<SyncFeedsV1>(host);
            Assert.AreEqual(0, usenet.Grabbed.Count);
            usenet.Results = FeedOf(("Example.Movie.2020.720p.WEB-DL.H264-SEEN", "seen"), ("Example.Movie.2020.1080p.WEB-DL.H264-AGAIN", "again"), ("Example.Movie.2020.German.1080p.WEB-DL.H264-DUB", "dub"));
            await RunAsync<SyncFeedsV1>(host);
            CollectionAssert.AreEqual(new[] { "https://indexer.example.test/getnzb/dub" }, usenet.Grabbed);
        }

        // A feed is read for every media type the indexer serves, by the indexer's own flag apart from its automatic searches; limits and backoff hold as for a search.
        [TestMethod]
        public async Task Feed_IsReadForEveryTypeAnIndexerServes_ByItsOwnFlag_FailureBacksOff_AndTheLimitHolds()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet);
            await host.Fixture.RunSqlAsync("UPDATE \"AcquisitionConnections\" SET \"IsEnabled\" = FALSE WHERE \"Name\" = 'Indexer'");
            foreach (var data in new[]
            {
                new SaveAcquisitionConnectionDataV1("Broken", AcquisitionConnectionType.Newznab, "https://broken.example.test/", FakeUsenet.IndexerKey, true, 20, [], null, null, null),
                new SaveAcquisitionConnectionDataV1("Books", AcquisitionConnectionType.Newznab, "https://books.example.test/", FakeUsenet.IndexerKey, true, 20, [7020], null, null, null,
                    mediaTypeIds: [(int)MediaType.Book]),
                new SaveAcquisitionConnectionDataV1("Manual", AcquisitionConnectionType.Newznab, "https://manual.example.test/", FakeUsenet.IndexerKey, true, 20, [], null, null, null,
                    searchesAutomatically: false),
                new SaveAcquisitionConnectionDataV1("Limited", AcquisitionConnectionType.Newznab, "https://limited.example.test/", FakeUsenet.IndexerKey, true, 20, [], null, null, null,
                    readsFeed: false),
                new SaveAcquisitionConnectionDataV1("Open", AcquisitionConnectionType.Newznab, "https://open.example.test/", null, true, 20, [], null, null, null, queryLimit: 1)
            })
            {
                using var created = await host.SendAsync(HttpMethod.Post, Connections, data);
                Assert.AreEqual(HttpStatusCode.OK, created.StatusCode, await created.Content.ReadAsStringAsync());
            }

            int Asked(string name)
            {
                lock (usenet.IndexerHosts) return usenet.IndexerHosts.Count(asked => asked == name + ".example.test");
            }

            async Task<object?> ColumnAsync(string name, string column) =>
                await host.ScalarAsync($"SELECT \"{column}\" FROM \"AcquisitionConnections\" WHERE \"Name\" = '{name}'");

            // The books indexer's feed is read too; a manual-only indexer keeps its feed (Sonarr's flags are apart), one with its feed off is not read.
            usenet.Results = FeedOf((Feature, "feature"));
            await RunAsync<SyncFeedsV1>(host);
            Assert.AreEqual((1, 1, 0, 1, 1), (Asked("manual"), Asked("books"), Asked("limited"), Asked("open"), Asked("broken")));

            // The failing indexer backs off and is not asked again; the one at its daily limit is not either.
            Assert.AreEqual(1, await ColumnAsync("Broken", "FailureCount"));
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"RetryAt\" > now() + interval '50 seconds' FROM \"AcquisitionConnections\" WHERE \"Name\" = 'Broken'"));
            Assert.AreEqual(1, await ColumnAsync("Open", "QueryCount"));
            await RunAsync<SyncFeedsV1>(host);
            Assert.AreEqual((1, 1, 2), (Asked("broken"), Asked("open"), Asked("books")));
        }

        // A season pack in the feed goes before its episodes; an episode the pack brings is not grabbed as well.
        [TestMethod]
        public async Task Feed_SeriesTakesTheSeasonPacksBeforeTheirEpisodes()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet();
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet);
            await host.Fixture.RunSqlAsync("UPDATE \"LibraryRoots\" SET \"MediaTypeId\" = 2");
            using var created = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works", new CreateWorkDataV1(MediaType.Series, "Example Show"));
            var series = (await created.Content.ReadFromJsonAsync<WorkDetailsV1>())!.Id;
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "WorkUnits" ("WorkId", "WorkUnitTypeId", "Number") VALUES ({series}, 1, 1), ({series}, 1, 2);
                INSERT INTO "WorkUnits" ("WorkId", "ParentWorkUnitId", "WorkUnitTypeId", "Number", "ReleasedOn")
                SELECT {series}, season."Id", 2, episode."Number", current_date - 100
                FROM "WorkUnits" AS season CROSS JOIN generate_series(1, 3) AS episode ("Number")
                WHERE season."WorkId" = {series} AND season."WorkUnitTypeId" = 1 AND (season."Number" = 1 OR episode."Number" = 1);
                INSERT INTO "WantedItems" ("Id", "WorkId", "NextSearchAt") VALUES (730, {series}, 'infinity');
                """);

            usenet.Results = FeedOf(("Another.Show.S01E01.1080p.WEB-DL.H264-GRP", "x"));
            await RunAsync<SyncFeedsV1>(host);
            usenet.Results = FakeUsenet.SeriesResults;
            await RunAsync<SyncFeedsV1>(host);
            CollectionAssert.AreEquivalent(new[] { "https://indexer.example.test/getnzb/s1", "https://indexer.example.test/getnzb/s2" }, usenet.Grabbed);
            Assert.AreEqual(2, await host.ScalarAsync("SELECT \"QueryCount\" FROM \"AcquisitionConnections\" WHERE \"Name\" = 'Indexer'"));
        }

        // After the search an event asks for, a title the feed covers is left to the feed; without a feed it is searched on its source's rhythm (Sonarr has no rhythm at all).
        [TestMethod]
        public async Task Search_AfterItsEventSearch_AFeedCoveredTitleIsLeftToTheFeed_AndWithoutAFeedItSearchesOnTheSourcesRhythm()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet { Results = "<rss><channel></channel></rss>" };
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet);
            var wantedId = await CreateWantedMovieAsync(host);
            int Asked() { lock (usenet.IndexerHosts) return usenet.IndexerHosts.Count; }
            Task<object?> StateAsync(string condition) => host.ScalarAsync($"SELECT {condition} FROM \"WantedItems\" WHERE \"Id\" = {wantedId}");

            // The new title is searched once; then it waits for an event, and the cycles every two minutes ask nothing.
            await RunAsync<SearchDueWantedV1>(host);
            var asked = Asked();
            Assert.IsTrue(asked > 0);
            Assert.AreEqual(true, await StateAsync("\"NextSearchAt\" = 'infinity' AND \"PeriodicSearchAt\" IS NULL"));
            for (var cycle = 0; cycle < 5; cycle++) await RunAsync<SearchDueWantedV1>(host);
            Assert.AreEqual(asked, Asked());

            // A button makes it due again for every source.
            using var started = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/wanted/search", new StartWantedSearchDataV1([wantedId]));
            Assert.AreEqual(HttpStatusCode.OK, started.StatusCode, await started.Content.ReadAsStringAsync());
            await RunAsync<SearchDueWantedV1>(host);
            Assert.IsTrue(Asked() > asked);
            asked = Asked();

            // With its feed off the indexer searches the title on its rhythm: once a week, at a moment the title's number places in the week.
            await host.Fixture.RunSqlAsync("UPDATE \"AcquisitionConnections\" SET \"ReadsFeed\" = FALSE WHERE \"Name\" = 'Indexer'; UPDATE \"WantedItems\" SET \"NextSearchAt\" = NULL");
            await RunAsync<SearchDueWantedV1>(host);
            Assert.AreEqual(true, await StateAsync("\"NextSearchAt\" = 'infinity' AND \"PeriodicSearchAt\" BETWEEN now() AND now() + interval '7 days'"));
            asked = Asked();
            for (var cycle = 0; cycle < 3; cycle++) await RunAsync<SearchDueWantedV1>(host);
            Assert.AreEqual(asked, Asked());
            await host.Fixture.RunSqlAsync("UPDATE \"WantedItems\" SET \"PeriodicSearchAt\" = now() - interval '1 minute', \"LastSearchedAt\" = now() - interval '8 days'");
            await RunAsync<SearchDueWantedV1>(host);
            Assert.IsTrue(Asked() > asked);
            Assert.AreEqual(true, await StateAsync("\"NextSearchAt\" = 'infinity' AND \"PeriodicSearchAt\" > now()"));
        }

        // Which sources a due title asks, and when its rhythm comes round.
        [TestMethod]
        public void Plan_AFeedCoversItsTitles_SourcesWithoutOneSearchOncePerInterval_SpreadOverIt()
        {
            var now = new DateTime(2026, 11, 5, 19, 0, 0, DateTimeKind.Utc);
            var feed = Indexer(1, AcquisitionConnectionType.Newznab, []);
            var noFeed = Indexer(2, AcquisitionConnectionType.Newznab, [], readsFeed: false, searchIntervalHours: 72);
            var manualOnly = Indexer(3, AcquisitionConnectionType.Newznab, [], searchesAutomatically: false, readsFeed: false);
            var gutenberg = Indexer(4, AcquisitionConnectionType.Gutenberg, []);
            var annas = Indexer(5, AcquisitionConnectionType.AnnasArchive, [], searchIntervalHours: 336);
            WantedTargetData Target(long id, MediaType type, int year) => new(id, id, type, null, "Title", year, [], 1, "Profile", "{}", [], false, false, false, 1, [], [], null, null, null);
            SearchDueWantedV1.SearchPlan Plan(WantedTargetData target, bool searchesAll, DateTime? last, params AcquisitionConnectionData[] sources) =>
                SearchDueWantedV1.Plan(target, new WantedDueItemData(target.WantedItemId, searchesAll, last), sources, now);

            // A film the feed covers has no rhythm; an event asks every source.
            var film = Target(10, MediaType.Movie, 2020);
            Assert.IsNull(Plan(film, false, now.AddDays(-30), feed, manualOnly).NextPeriodic);
            Assert.AreEqual(0, Plan(film, false, now.AddDays(-30), feed, manualOnly).Only!.Count);
            Assert.IsNull(Plan(film, true, now.AddDays(-30), feed).Only);

            // Without a feed the indexer searches on its own rhythm, within its interval; a source that does not search automatically has none.
            var rhythm = Plan(film, false, now.AddDays(-4), feed, noFeed);
            CollectionAssert.AreEquivalent(new long[] { 2 }, rhythm.Only!.ToArray());
            Assert.IsTrue(rhythm.NextPeriodic > now && rhythm.NextPeriodic <= now.AddHours(72));
            Assert.AreEqual(0, Plan(film, false, now.AddMinutes(-1), noFeed).Only!.Count);

            // A book: the indexer's feed covers it, Anna's Archive searches every two weeks, Project Gutenberg only an old book (public domain).
            var classic = Target(11, MediaType.Book, 1813);
            CollectionAssert.AreEquivalent(new long[] { 4, 5 }, Plan(classic, false, null, feed, gutenberg, annas).Only!.ToArray());
            CollectionAssert.AreEquivalent(new long[] { 5 }, Plan(Target(12, MediaType.Book, 2020), false, null, feed, gutenberg, annas).Only!.ToArray());

            // The moments spread the titles over the interval, and each comes round once in every interval.
            var moments = Enumerable.Range(1, 700).Select(id => AcquisitionConnectionLogic.NextPeriodicSearch(gutenberg, id, now)).ToArray();
            Assert.IsTrue(moments.All(moment => moment > now && moment <= now.AddDays(7)));
            Assert.IsTrue(Enumerable.Range(0, 7).All(day => moments.Count(moment => moment > now.AddDays(day) && moment <= now.AddDays(day + 1)) is > 70 and < 130));
            var next = AcquisitionConnectionLogic.NextPeriodicSearch(gutenberg, 42, now);
            Assert.AreEqual(next.AddDays(7), AcquisitionConnectionLogic.NextPeriodicSearch(gutenberg, 42, next));
            Assert.IsTrue(AcquisitionConnectionLogic.IsPeriodicDue(gutenberg, 42, next.AddMinutes(-1), next));
            Assert.IsFalse(AcquisitionConnectionLogic.IsPeriodicDue(gutenberg, 42, next, next.AddDays(6)));
        }

        // A grab that a running download already holds ends the search of that season: the target moves on, the refused grab is not counted, and the next cycles ask the indexer nothing.
        [TestMethod]
        public async Task SearchDue_AGrabARunningDownloadHolds_MovesTheTargetOn_AndLaterCyclesAskTheIndexerNothing()
        {
            using var storage = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            var usenet = new FakeUsenet { Results = FakeUsenet.SeriesResults };
            await using var host = await CreateHostAsync(storage.Path, downloads.Path, usenet);
            await host.Fixture.RunSqlAsync("UPDATE \"LibraryRoots\" SET \"MediaTypeId\" = 2");
            using var created = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works", new CreateWorkDataV1(MediaType.Series, "Example Show"));
            var series = (await created.Content.ReadFromJsonAsync<WorkDetailsV1>())!.Id;

            // Two aired seasons; episode 1 of season 1 is downloading, and the season pack, the best release for episode 2, overlaps it.
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "WorkUnits" ("WorkId", "WorkUnitTypeId", "Number") VALUES ({series}, 1, 1), ({series}, 1, 2);
                INSERT INTO "WorkUnits" ("WorkId", "ParentWorkUnitId", "WorkUnitTypeId", "Number", "ReleasedOn")
                SELECT {series}, season."Id", 2, episode."Number", current_date - 100
                FROM "WorkUnits" AS season CROSS JOIN generate_series(1, 3) AS episode ("Number")
                WHERE season."WorkId" = {series} AND season."WorkUnitTypeId" = 1 AND (season."Number" = 1 OR episode."Number" = 1);
                INSERT INTO "WantedItems" ("Id", "WorkId") VALUES (720, {series});
                INSERT INTO "AcquisitionReleases" ("Id", "WantedItemId", "AcquisitionConnectionId", "ReleaseIdentity", "Title", "ParentUnitNumber", "UnitStart", "UnitEnd", "AcquisitionReleaseStatusTypeId")
                SELECT 900, 720, connection."Id", 'running', 'Example.Show.S01E01.720p.WEB-DL.H264-GRP', 1, 1, 1, 1 FROM "AcquisitionConnections" AS connection WHERE connection."Name" = 'Indexer';
                INSERT INTO "Operations" ("OperationTypeId", "OperationStatusTypeId", "AcquisitionReleaseId", "AcquisitionConnectionId")
                SELECT 2, 2, 900, connection."Id" FROM "AcquisitionConnections" AS connection WHERE connection."Name" = 'SAB';
                """);
            int Asked() { lock (usenet.IndexerHosts) return usenet.IndexerHosts.Count(asked => asked == "indexer.example.test"); }
            Task<object?> GrabCount() => host.ScalarAsync("SELECT \"GrabCount\" FROM \"AcquisitionConnections\" WHERE \"Name\" = 'Indexer'");

            // Season 2 is taken; season 1 waits for its running download, and only the real grab counts against the indexer.
            await RunAsync<SearchDueWantedV1>(host);
            Assert.IsFalse(usenet.Grabbed.Contains("https://indexer.example.test/getnzb/s1"), string.Join(", ", usenet.Grabbed));
            Assert.AreEqual(1, usenet.Grabbed.Count, string.Join(", ", usenet.Grabbed));
            Assert.AreEqual(1, await GrabCount());
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"NextSearchAt\" > now() FROM \"WantedItems\" WHERE \"Id\" = 720"));

            // The cycles every two minutes leave the target alone until its next search.
            var asked = Asked();
            for (var cycle = 0; cycle < 5; cycle++) await RunAsync<SearchDueWantedV1>(host);
            Assert.AreEqual(asked, Asked());

            // A running download whose release names no season holds the whole series, so the target is not searched while it runs.
            await host.Fixture.RunSqlAsync("UPDATE \"AcquisitionReleases\" SET \"ParentUnitNumber\" = NULL, \"UnitStart\" = NULL, \"UnitEnd\" = NULL WHERE \"Id\" = 900; UPDATE \"WantedItems\" SET \"NextSearchAt\" = NULL");
            for (var cycle = 0; cycle < 5; cycle++) await RunAsync<SearchDueWantedV1>(host);
            Assert.AreEqual(asked, Asked());
            Assert.AreEqual(1, await GrabCount());
        }

        [TestMethod]
        public void FeedMatcher_MapsReleasesToTargetsByProviderIdsThenByTitle()
        {
            FeedTargetData Target(long id, MediaType type, string title, params string[] identities) => new(id, type, title, [], identities);
            var show = Target(1, MediaType.Series, "Example Show", "tvdb:81189", "imdb:tt0903747");
            var otherShow = Target(2, MediaType.Series, "Another Show", "tvdb:555");
            var anime = new FeedTargetData(3, MediaType.Series, "Hello, I am a Witch", ["Majo to Watashi"], []);
            var film = Target(4, MediaType.Movie, "Example Movie", "tmdb_movie:603", "imdb:tt0133093");
            var untouched = Target(5, MediaType.Movie, "Unrelated Film");
            var book = new FeedTargetData(6, MediaType.Book, "Pride and Prejudice", [], [], "Jane Austen");
            var manga = new FeedTargetData(7, MediaType.Book, "One Piece", [], []);
            IReadOnlyList<FeedTargetData> targets = [show, otherShow, anime, film, untouched, book, manga];
            long[] Ids(FeedEntry entry) => [.. FeedMatcher.Match(entry, targets).Select(match => match.Target.WantedItemId)];

            // The ids the indexer names decide, with or without "tt" and leading zeros; a different id is no match even when the title fits.
            CollectionAssert.AreEqual(new long[] { 1 }, Ids(new FeedEntry("Some.Other.Name.S01E01.1080p.WEB-DL.H264-GRP", 5040, "81189", null, null)));
            CollectionAssert.AreEqual(new long[] { 1 }, Ids(new FeedEntry("Some.Other.Name.S01E01.1080p.WEB-DL.H264-GRP", 5040, null, null, "0903747")));
            CollectionAssert.AreEqual(Array.Empty<long>(), Ids(new FeedEntry("Example.Show.S01E01.1080p.WEB-DL.H264-GRP", 5040, "999", null, null)));
            CollectionAssert.AreEqual(new long[] { 4 }, Ids(new FeedEntry("Whatever.1999.1080p.BluRay.x264-GRP", 2040, null, "603", null)));
            Assert.IsTrue(FeedMatcher.Match(new FeedEntry("Whatever.1999.1080p.BluRay.x264-GRP", 2040, null, "603", null), targets).Single().ViaId);

            // Without ids the series title of the parsed release name decides; the type comes from the category, or from the name without one.
            CollectionAssert.AreEqual(new long[] { 1 }, Ids(new FeedEntry("Example.Show.S02E05.1080p.WEB-DL.H264-GRP", 5030, null, null, null)));
            CollectionAssert.AreEqual(new long[] { 1 }, Ids(new FeedEntry("Example.Show.S02E05.1080p.WEB-DL.H264-GRP", null, null, null, null)));
            CollectionAssert.AreEqual(new long[] { 4 }, Ids(new FeedEntry("Example.Movie.1999.1080p.BluRay.x264-GRP", null, null, null, null)));
            CollectionAssert.AreEqual(Array.Empty<long>(), Ids(new FeedEntry("Example.Movie.1999.1080p.BluRay.x264-GRP", 5000, null, null, null)));

            // Anime names: a group in front, the number behind the title, a known second title.
            CollectionAssert.AreEqual(new long[] { 3 }, Ids(new FeedEntry("[SubGroup] Hello, I am a Witch - 02 [1080p]", null, null, null, null)));
            CollectionAssert.AreEqual(new long[] { 3 }, Ids(new FeedEntry("[SubGroup] Majo to Watashi - 02 [1080p]", 5070, null, null, null)));
            CollectionAssert.AreEqual(Array.Empty<long>(), Ids(new FeedEntry("[SubGroup] Something Else Entirely - 02 [1080p]", 5070, null, null, null)));

            // A book names its title and its author; a manga only its title (its author is seldom named).
            CollectionAssert.AreEqual(new long[] { 6 }, Ids(new FeedEntry("Jane.Austen.Pride.and.Prejudice.1813.EPUB", 7020, null, null, null)));
            CollectionAssert.AreEqual(Array.Empty<long>(), Ids(new FeedEntry("Pride.and.Prejudice.and.Zombies.Seth.Grahame-Smith.EPUB", 7020, null, null, null)));
            CollectionAssert.AreEqual(new long[] { 7 }, Ids(new FeedEntry("One Piece v101 (2022) (Digital) (group)", 7030, null, null, null)));
        }

        private static string FeedOf(params (string Title, string Guid)[] releases) =>
            "<rss xmlns:newznab=\"http://www.newznab.com/DTD/2010/feeds/attributes/\"><channel>"
            + string.Concat(releases.Select(release => $"<item><title>{release.Title}</title><guid>{release.Guid}</guid><pubDate>Mon, 05 Oct 2026 10:00:00 +0000</pubDate><enclosure url=\"/getnzb/{release.Guid}\" length=\"2000000000\" /></item>"))
            + "</channel></rss>";

        private static AcquisitionConnectionData Indexer(long id, AcquisitionConnectionType type, int[] mediaTypeIds, bool searchesAutomatically = true, bool readsFeed = true,
            int searchIntervalHours = 168) =>
            new(id, "Indexer " + id, type, "https://indexer.example.test", null, true, 10, [], null, null, null, null, 1, null, null, null, mediaTypeIds, searchesAutomatically, null, null, 0, 0, null, null,
                null, null, readsFeed: readsFeed, searchIntervalHours: searchIntervalHours);

        private static async Task<IReadOnlyList<WantedReleaseV1>> ReadReleasesAsync(Host host, long wantedId)
        {
            using var response = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/wanted/" + wantedId + "/releases");
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<BaseDataList<WantedReleaseV1>>())!;
        }

        private static async Task<IReadOnlyList<ActivityItemV1>> ReadActivityAsync(Host host, ActivityFilterType tab)
        {
            using var response = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/activity?activityFilterTypeId=" + tab);
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<PageResult<ActivityItemV1>>())!.Items;
        }

        private static Task<long> CreateWantedMovieAsync(Host host) => CreateWantedMovieAsync(host, "Example Movie", 2020, 500, 600);

        private static async Task<long> CreateWantedMovieAsync(Host host, string title, int year, long requestId, long wantedId)
        {
            using var created = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/works", new CreateWorkDataV1(MediaType.Movie, title, year));
            Assert.AreEqual(HttpStatusCode.OK, created.StatusCode, await created.Content.ReadAsStringAsync());
            var work = (await created.Content.ReadFromJsonAsync<WorkDetailsV1>())!;
            Assert.AreEqual(year, work.ReleaseYear);
            await host.Fixture.RunSqlAsync($"""
                UPDATE "Works" SET "OriginalLanguage" = 'en' WHERE "Id" = {work.Id};
                INSERT INTO "AcquisitionRequests" ("Id", "WorkId", "RequestedByProfileId", "RequestedByAccountId", "UiLocaleId", "AcquisitionRequestStatusTypeId", "DecidedByAccountId", "DecidedAt")
                VALUES ({requestId}, {work.Id}, 202, 42, 1, 2, 41, now());
                INSERT INTO "WantedItems" ("Id", "WorkId") VALUES ({wantedId}, {work.Id});
                INSERT INTO "RequestTargets" ("AcquisitionRequestId", "WantedItemId") VALUES ({requestId}, {wantedId});
                """);
            return wantedId;
        }

        // Stands in for the probe of files that are no real videos: every assigned video has German sound. The scan the import queued then compares what waits.
        private static async Task ReadGermanTracksAndScanAsync(Host host, string library)
        {
            // A whole second, so the scan reads the stored time again and keeps what is written here.
            foreach (var file in Directory.GetFiles(library))
            {
                File.SetLastWriteTimeUtc(file, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            }

            await host.Fixture.RunSqlAsync("""
                UPDATE "StoredFiles" SET "ModifiedAt" = '2020-01-01Z', "ProbedAt" = now(), "DurationMs" = 7200000 WHERE "MediaAssetId" IS NOT NULL;
                INSERT INTO "MediaTracks" ("StoredFileId", "StreamIndex", "MediaTrackTypeId", "Language", "IsDefault", "IsForced")
                    SELECT "Id", 1, 2, 'ger', TRUE, FALSE FROM "StoredFiles" WHERE "MediaAssetId" IS NOT NULL AND NOT "IsSubtitle";
                """);
            await using var scope = host.Services.CreateAsyncScope();
            Assert.IsTrue(await OperationWorker.RunNextAsync(scope.ServiceProvider, NullLogger.Instance, OperationType.LibraryScan, CancellationToken.None, CancellationToken.None));
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"PendingReplacements\""));
        }

        private static async Task RunAsync<TService>(Host host) where TService : Service.Core.SystemService<AcquisitionCycleParametersV1, NoData>
        {
            await using var scope = host.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<TService>().ExecuteAsync<UpdateResult>(new AcquisitionCycleParametersV1(), default);
        }

        private sealed class FakeUsenet : HttpMessageHandler
        {
            public const string IndexerKey = "indexer-secret-key";
            public const string ClientKey = "client-secret-key";
            public const string EmptyQueue = """{"queue":{"paused":false,"slots":[]}}""";
            public const string Capabilities = """
                <caps>
                  <server title="Fake" version="1.0" />
                  <limits max="100" default="100" />
                  <searching>
                    <search available="yes" supportedParams="q" />
                    <movie-search available="yes" supportedParams="q,imdbid" />
                  </searching>
                  <categories><category id="2000" name="Movies"><subcat id="2040" name="HD" /></category></categories>
                </caps>
                """;

            public List<string> Grabbed { get; } = [];
            public List<string> TorrentsRemoved { get; } = [];
            public List<string?> GrabbedCategories { get; } = [];

            // What a person told SABnzbd: "queue:delete:id:1".
            public List<string> Commands { get; } = [];
            public bool FailCommands { get; set; }
            public string SpeedLimit { get; set; } = "";
            public List<string> IndexerHosts { get; } = [];
            public DateTimeOffset? Published { get; set; }
            public string Queue { get; set; } = EmptyQueue;
            public string History { get; set; } = """{"history":{"slots":[]}}""";
            public string Status { get; set; } = """{"status":{"completedir":"/downloads/complete"}}""";
            public string CategoryConfig { get; set; } = """{"config":{"categories":[{"name":"*","dir":""},{"name":"movies","dir":"movies"},{"name":"tv","dir":"tv"}]}}""";

            // Runs while SABnzbd is asked for its categories, as a slow SABnzbd would keep the caller waiting.
            public Func<Task>? WhileAskedForCategories { get; set; }

            public const string PlexToken = "plex-server-token";
            public List<string> PlexRequests { get; } = [];
            public bool PlexShowsFail { get; set; }
            public string PlexMovies { get; set; } = """{"MediaContainer":{"totalSize":3,"Metadata":[{"ratingKey":"11","title":"Example Movie","year":2020,"Guid":[{"id":"tmdb://603"}]},{"ratingKey":"12","title":"Plex Only","year":2021,"Guid":[{"id":"imdb://tt0000012"}]},{"ratingKey":"13","title":"Home Video"}]}}""";

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                // qBittorrent: a login and the removal of a torrent (which is recorded with whether its data goes too).
                if (request.RequestUri!.Host == "qbit.example.test")
                {
                    if (request.RequestUri.AbsolutePath == "/api/v2/auth/login")
                    {
                        var login = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("Ok.") };
                        login.Headers.Add("Set-Cookie", "SID=session; path=/; HttpOnly");
                        return login;
                    }

                    if (request.RequestUri.AbsolutePath == "/api/v2/torrents/delete")
                    {
                        TorrentsRemoved.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
                        return new HttpResponseMessage(HttpStatusCode.OK);
                    }

                    return new HttpResponseMessage(HttpStatusCode.NotFound);
                }

                if (request.RequestUri!.Host == "plex.example.test")
                {
                    PlexRequests.Add(request.RequestUri.PathAndQuery);
                    if (!request.Headers.TryGetValues("X-Plex-Token", out var tokens) || tokens.Single() != PlexToken) return new HttpResponseMessage(HttpStatusCode.Unauthorized);
                    return request.RequestUri.AbsolutePath switch
                    {
                        "/identity" => Json("""{"MediaContainer":{"machineIdentifier":"plexmachine1","version":"1.41.0"}}"""),
                        "/library/sections" => Json("""{"MediaContainer":{"Directory":[{"key":"1","type":"movie","title":"Movies"},{"key":"2","type":"show","title":"Shows"},{"key":"3","type":"artist","title":"Music"}]}}"""),
                        "/library/sections/1/all" => Json(PlexMovies),
                        "/library/sections/2/all" when PlexShowsFail => new HttpResponseMessage(HttpStatusCode.InternalServerError),
                        "/library/sections/2/all" => Json("""{"MediaContainer":{"totalSize":1,"Metadata":[{"ratingKey":"21","title":"Example Show","year":2020,"Guid":[{"id":"tvdb://81189"},{"id":"tmdb://1399"}]}]}}"""),
                        _ => Json("{}")
                    };
                }

                if (request.RequestUri!.Host == "api.themoviedb.org")
                {
                    return Tmdb(request);
                }

                if (request.RequestUri!.Host == "api4.thetvdb.com")
                {
                    return Tvdb(request);
                }

                // The open indexer takes no key, the broken one always fails.
                if (request.RequestUri!.Host is "indexer.example.test" or "open.example.test" or "broken.example.test" or "books.example.test" or "manual.example.test" or "limited.example.test")
                {
                    lock (IndexerHosts) IndexerHosts.Add(request.RequestUri.Host);
                    if (request.RequestUri.Host == "broken.example.test") return new HttpResponseMessage(HttpStatusCode.InternalServerError);
                    if (request.RequestUri.Host == "limited.example.test") return new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Headers = { RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromHours(2)) } };
                    var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query);
                    if (query["apikey"] != (request.RequestUri.Host == "open.example.test" ? null : IndexerKey)) return new HttpResponseMessage(HttpStatusCode.Unauthorized);
                    var found = query["t"] == "caps" ? Capabilities : Results ?? MovieResults;
                    return Xml(Published is { } published ? found.Replace("Mon, 05 Oct 2026 10:00:00 +0000", published.ToString("r")) : found);
                }

                // SABnzbd receives form posts.
                var form = System.Web.HttpUtility.ParseQueryString(await request.Content!.ReadAsStringAsync(cancellationToken));
                if (form["apikey"] != ClientKey) return Json("""{"status":false,"error":"API Key Incorrect"}""");
                switch (form["mode"])
                {
                    case "addurl":
                        Grabbed.Add(form["name"]!);
                        GrabbedCategories.Add(form["cat"]);
                        return Json($$"""{"status":true,"nzo_ids":["SABnzbd_nzo_{{Grabbed.Count}}"]}""");
                    case "queue" or "history" when form["name"] is "delete" or "pause" or "resume":
                        if (FailCommands) return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
                        Commands.Add($"{form["mode"]}:{form["name"]}:{form["value"]}:{form["del_files"]}");
                        return Json("""{"status":true}""");
                    case "queue" when form["name"] is "priority":
                    case "switch":
                    case "config" when form["name"] is "speedlimit":
                        Commands.Add($"{form["mode"]}:{form["name"]}:{form["value"]}:{form["value2"]}");
                        if (form["name"] is "speedlimit") SpeedLimit = form["value"] is "0" ? "" : (long.Parse(form["value"]!.TrimEnd('K'), System.Globalization.CultureInfo.InvariantCulture) * 1024).ToString(System.Globalization.CultureInfo.InvariantCulture);
                        return Json(form["mode"] == "config" ? """{"status":true}""" : """{"result":{"priority":0,"position":0}}""");
                    case "queue" when form["limit"] == "1" && form["nzo_ids"] is null:
                        return Json("{\"queue\":{\"speedlimit_abs\":\"" + SpeedLimit + "\",\"slots\":[]}}");
                    case "queue":
                        return Json(Queue);
                    case "history":
                        return Json(History);
                    case "status":
                        return Json(Status);
                    case "get_config":
                        if (WhileAskedForCategories is { } waiting) await waiting();
                        return Json(CategoryConfig);
                    default:
                        return Json("""{"version":"4.5.0"}""");
                }
            }

            public string? Results { get; set; }

            private static string MovieResults => $"""
                <rss><channel>
                  {Item(Lower, "lower", 1_000_000_000)}
                  {Item(Feature, "feature", 2_000_000_000)}
                  {Item("Other.Movie.2020.1080p.WEB-DL.H264-GRP", "other", 2_000_000_000)}
                  {Item("Example.Movie.1999.1080p.WEB-DL.H264-GRP", "old", 2_000_000_000)}
                </channel></rss>
                """;

            // One series: a special and two seasons; TheTVDB names their episodes.
            private static HttpResponseMessage Tmdb(HttpRequestMessage request)
            {
                if (request.Headers.Authorization?.Parameter != TmdbToken) return new HttpResponseMessage(HttpStatusCode.Unauthorized);
                var path = request.RequestUri!.AbsolutePath;
                return path switch
                {
                    "/3/search/tv" => Json("""{"results":[{"id":1399,"name":"Example Show","original_name":"Beispiel Serie","first_air_date":"2020-04-01","overview":"A show."}]}"""),
                    "/3/tv/1399" => Json("""{"id":1399,"name":"Example Show","original_name":"Beispiel Serie","first_air_date":"2020-04-01","external_ids":{"tvdb_id":81189,"imdb_id":"tt0903747"},"seasons":[{"season_number":0,"name":"Specials","episode_count":1},{"season_number":1,"name":"Season 1","air_date":"2020-04-01","episode_count":3,"poster_path":"/s1.jpg"},{"season_number":2,"name":"Season 2","air_date":"2021-04-01","episode_count":2}]}"""),
                    _ => new HttpResponseMessage(HttpStatusCode.NotFound)
                };
            }

            public const string TmdbToken = "eyJ-test-read-token";
            public const string TvdbKey = "tvdb-test-project-key";

            // The same series on TheTVDB, which names its structure: a special and two seasons, the last episode still unaired.
            private static HttpResponseMessage Tvdb(HttpRequestMessage request)
            {
                var path = request.RequestUri!.AbsolutePath;
                var future = DateTime.UtcNow.AddDays(30).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
                return path switch
                {
                    "/v4/login" => Json("""{"data":{"token":"tvdb-test-token"}}"""),
                    "/v4/series/81189/extended" => Json("""
                        {"data":{"id":81189,"name":"Beispiel Serie","originalLanguage":"deu","firstAired":"2020-04-01","remoteIds":[{"sourceName":"IMDb","id":"tt0903747"},{"sourceName":"TheMovieDB.com","id":"1399"}],
                        "translations":{"nameTranslations":[{"name":"Example Show","language":"eng"}]}}}
                        """),
                    "/v4/search/remoteid/tt0903747" => Json("""{"data":[{"series":{"id":81189}}]}"""),
                    "/v4/search" => Json("""{"data":[{"tvdb_id":"81189","name":"Beispiel Serie","year":"2020","type":"series","primary_language":"deu","translations":{"deu":"Beispiel Serie","eng":"Example Show"}}]}"""),
                    "/v4/series/81189/episodes/default" or "/v4/series/81189/episodes/default/eng" => Json($$$"""{"data":{"episodes":[{"id":1,"seasonNumber":0,"number":1,"name":"Pilot extra","aired":"2020-01-01"},{"id":2,"seasonNumber":1,"number":1,"name":"One","aired":"2020-04-01","runtime":42},{"id":3,"seasonNumber":1,"number":2,"name":"Two","aired":"2020-04-08"},{"id":4,"seasonNumber":1,"number":3,"name":"Three","aired":"2020-04-15"},{"id":5,"seasonNumber":2,"number":1,"name":"Four","aired":"2021-04-01"},{"id":6,"seasonNumber":2,"number":2,"name":"Five","aired":"{{{future}}}"}]},"links":{"next":null}}"""),
                    _ => new HttpResponseMessage(HttpStatusCode.NotFound)
                };
            }

            public const string SeriesResults = """
                <rss><channel>
                  <item><title>Example.Show.S01.1080p.WEB-DL.H264-GRP</title><guid>s1</guid><enclosure url="/getnzb/s1" length="6000000000" /></item>
                  <item><title>Example.Show.S01E01.1080p.WEB-DL.H264-GRP</title><guid>s1e1</guid><enclosure url="/getnzb/s1e1" length="2000000000" /></item>
                  <item><title>Example.Show.S02E01.1080p.WEB-DL.H264-GRP</title><guid>s2e1</guid><enclosure url="/getnzb/s2e1" length="2000000000" /></item>
                  <item><title>Example.Show.S02.1080p.WEB-DL.H264-GRP</title><guid>s2</guid><enclosure url="/getnzb/s2" length="4000000000" /></item>
                </channel></rss>
                """;

            private static string Item(string title, string guid, long size) =>
                $"""<item><title>{title}</title><guid>{guid}</guid><pubDate>Mon, 05 Oct 2026 10:00:00 +0000</pubDate><enclosure url="/getnzb/{guid}" length="{size}" /></item>""";

            private static HttpResponseMessage Xml(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/xml") };

            private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }
}
