using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Activity.V1;
using Jularr.Backend.Data.Admin.Library.V1;
using Jularr.Backend.Data.Admin.Provider.V1;
using Jularr.Backend.Data.Admin.Storage.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Enums.Operation;
using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Data.Enums.Storage;
using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Data.Public.Authentication.V1;
using Jularr.Backend.Data.System.Library.V1;
using Jularr.Backend.Data.System.Operation.V1;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Library;
using Jularr.Backend.Service.System.Library.V1;
using Jularr.Backend.Service.System.Operation.V1;
using Jularr.Integrations.Logic.Media;
using Jularr.Integrations.Logic.Tmdb;
using Jularr.Workers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class LibraryTests
    {
        private const string Roots = "/api/v1/admin/library/roots";

        [TestMethod]
        public async Task Roots_CreateRenameDelete_RejectOverlapsStaleVersionsAndNonOwners()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path);
            var mountId = await CreateMountAsync(host);

            var rootId = await CreateRootAsync(host, mountId, "Series", MediaType.Series);
            using var nested = await host.SendAsync(HttpMethod.Post, Roots, new CreateLibraryRootDataV1("Nested", MediaType.Series, mountId, "Series/Anime"));
            Assert.AreEqual(HttpStatusCode.BadRequest, nested.StatusCode);
            StringAssert.Contains(await nested.Content.ReadAsStringAsync(), "overlapping_path");
            using var traversal = await host.SendAsync(HttpMethod.Post, Roots, new CreateLibraryRootDataV1("Escape", MediaType.Movie, mountId, "../Movies"));
            Assert.AreEqual(HttpStatusCode.BadRequest, traversal.StatusCode);
            await CreateRootAsync(host, mountId, "Movies", MediaType.Movie);

            // Renaming is version protected.
            using var renamed = await host.SendAsync(HttpMethod.Put, Roots + "/" + rootId, new RenameLibraryRootDataV1("Shows", 1));
            Assert.AreEqual(HttpStatusCode.OK, renamed.StatusCode, await renamed.Content.ReadAsStringAsync());
            using var stale = await host.SendAsync(HttpMethod.Put, Roots + "/" + rootId, new RenameLibraryRootDataV1("Stale", 1));
            Assert.AreEqual(HttpStatusCode.BadRequest, stale.StatusCode);

            // Connections in use cannot be removed.
            using var inUse = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/storage/mounts/" + mountId + "/removal", new RemoveStorageMountDataV1(1));
            Assert.AreEqual(HttpStatusCode.BadRequest, inUse.StatusCode);
            StringAssert.Contains(await inUse.Content.ReadAsStringAsync(), "in_use");

            using var deleted = await host.SendAsync(HttpMethod.Delete, Roots + "/" + rootId + "?version=2");
            Assert.AreEqual(HttpStatusCode.OK, deleted.StatusCode, await deleted.Content.ReadAsStringAsync());
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"LibraryRoots\""));

            // MediaManager manages media, not storage.
            await host.Fixture.RunSqlAsync("UPDATE \"Accounts\" SET \"AccountRoleTypeId\" = 3 WHERE \"Id\" = 41");
            using var denied = await host.SendAsync(HttpMethod.Post, Roots, new CreateLibraryRootDataV1("Books", MediaType.Book, mountId, "Books"));
            Assert.AreEqual(HttpStatusCode.Forbidden, denied.StatusCode);
            using var files = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/library/files");
            Assert.AreEqual(HttpStatusCode.OK, files.StatusCode, await files.Content.ReadAsStringAsync());
        }

        [TestMethod]
        public async Task Scan_IndexesAssignsGrowsKnownFoldersAndKeepsInventoryWhenStorageIsOffline()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path);
            var mountId = await CreateMountAsync(host);
            var series = Path.Combine(storage.Path, mountId.ToString(), "Series", "Show (2020)", "Season 1");
            Directory.CreateDirectory(series);
            File.WriteAllText(Path.Combine(series, "Show - S01E01.mkv"), "one");
            File.WriteAllText(Path.Combine(series, "Show - S01E01.de.srt"), "subtitle");
            File.WriteAllText(Path.Combine(series, "Show - S01E02.mkv"), "two");
            File.WriteAllText(Path.Combine(series, "sample.mkv"), "sample");
            File.WriteAllText(Path.Combine(series, "notes.txt"), "ignored");
            var rootId = await CreateRootAsync(host, mountId, "Series", MediaType.Series);

            // Scans run in the background worker.
            await ScanAsync(host, rootId);
            Assert.AreEqual(3L, await host.ScalarAsync("SELECT count(*) FROM \"StoredFiles\""));
            Assert.AreEqual(3L, await host.ScalarAsync("SELECT \"ProcessedCount\" FROM \"Operations\" WHERE \"OperationStatusTypeId\" = 3"));
            using var unmatched = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/library/files");
            var files = (await unmatched.Content.ReadFromJsonAsync<PageResult<LibraryFileDetailsV1>>())!.Items;
            Assert.AreEqual(2, files.Count);
            var first = files.Single(file => file.RelativePath.EndsWith("S01E01.mkv", StringComparison.Ordinal));
            Assert.AreEqual("Show", first.SuggestedTitle);
            Assert.AreEqual(WorkUnitType.Episode, first.SuggestedWorkUnitTypeId);
            Assert.AreEqual(1m, first.SuggestedUnitNumber);
            Assert.AreEqual(1m, first.SuggestedParentUnitNumber);

            // Manual identity takes subtitles along.
            using var assigned = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/library/files/" + first.Id + "/assignment",
                new AssignLibraryFileDataV1(null, "Show", WorkUnitType.Episode, 1m, 1m));
            Assert.AreEqual(HttpStatusCode.OK, assigned.StatusCode, await assigned.Content.ReadAsStringAsync());
            Assert.AreEqual(2L, await host.ScalarAsync("SELECT count(*) FROM \"StoredFiles\" WHERE \"MediaAssetId\" IS NOT NULL"));
            var workId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"Works\""))!;
            using var again = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/library/files/" + first.Id + "/assignment",
                new AssignLibraryFileDataV1(workId, null, WorkUnitType.Episode, 1m, 1m));
            Assert.AreEqual(HttpStatusCode.BadRequest, again.StatusCode);

            // Known folders grow; copies become versions.
            File.WriteAllText(Path.Combine(series, "Show - S01E03.mkv"), "three");
            Directory.CreateDirectory(Path.Combine(series, "Copy"));
            File.WriteAllText(Path.Combine(series, "Copy", "Show - S01E01.mkv"), "copy");
            File.Delete(Path.Combine(series, "Show - S01E02.mkv"));
            await ScanAsync(host, rootId);
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"StoredFiles\" WHERE \"RelativePath\" LIKE '%S01E02%'"));
            Assert.AreEqual(4L, await host.ScalarAsync("SELECT count(*) FROM \"StoredFiles\" WHERE \"MediaAssetId\" IS NOT NULL"));
            Assert.AreEqual(2L, await host.ScalarAsync("SELECT count(*) FROM \"WorkVersions\""));
            Assert.AreEqual(3L, await host.ScalarAsync("SELECT count(*) FROM \"WorkUnits\""));

            // Profiles read stored availability only.
            File.Delete(Path.Combine(series, "Show - S01E01.mkv"));
            await ScanAsync(host, rootId);
            using var availability = await host.SendAsync(HttpMethod.Get, "/api/v1/works/" + workId + "/availability");
            Assert.AreEqual(HttpStatusCode.OK, availability.StatusCode, await availability.Content.ReadAsStringAsync());
            var assets = (await availability.Content.ReadFromJsonAsync<PageResult<WorkAvailabilityV1>>())!.Items;
            Assert.AreEqual(3, assets.Count);
            Assert.AreEqual(1, assets.Count(asset => !asset.IsAvailable));
            Assert.IsTrue(assets.All(asset => asset.ParentUnitNumber == 1m));

            // Offline storage fails the scan, not the inventory.
            Directory.Move(Path.Combine(storage.Path, mountId.ToString(), "Series"), Path.Combine(storage.Path, mountId.ToString(), "Offline"));
            await ScanAsync(host, rootId);
            Assert.AreEqual("storage_unavailable", await host.ScalarAsync("SELECT \"ErrorKey\" FROM \"Operations\" ORDER BY \"Id\" DESC LIMIT 1"));
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"StoredFiles\" WHERE \"MissingSince\" IS NOT NULL"));

            // Unassigning drops empty assets.
            var copyId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"StoredFiles\" WHERE \"RelativePath\" LIKE '%Copy%'"))!;
            using var released = await host.SendAsync(HttpMethod.Delete, "/api/v1/admin/library/files/" + copyId + "/assignment");
            Assert.AreEqual(HttpStatusCode.OK, released.StatusCode, await released.Content.ReadAsStringAsync());
            Assert.AreEqual(2L, await host.ScalarAsync("SELECT count(*) FROM \"MediaAssets\""));
        }

        [TestMethod]
        public async Task LibraryFiles_FilterBySeveralLibrariesAndStates()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path);
            var mountId = await CreateMountAsync(host);
            Directory.CreateDirectory(Path.Combine(storage.Path, mountId.ToString(), "Movies"));
            Directory.CreateDirectory(Path.Combine(storage.Path, mountId.ToString(), "Series"));
            var movies = await CreateRootAsync(host, mountId, "Movies", MediaType.Movie);
            var series = await CreateRootAsync(host, mountId, "Series", MediaType.Series);
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt", "MissingSince") VALUES
                    ({movies}, 'present.mkv', 1, now(), now(), NULL), ({movies}, 'gone.mkv', 1, now(), now(), now()), ({series}, 'show.mkv', 1, now(), now(), now());
                """);

            async Task<string[]> FilesAsync(string query)
            {
                using var response = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/library/files?onlyUnmatched=false" + query);
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
                return [.. (await response.Content.ReadFromJsonAsync<PageResult<LibraryFileDetailsV1>>())!.Items.Select(file => file.RelativePath)];
            }

            CollectionAssert.AreEquivalent(new[] { "present.mkv", "gone.mkv", "show.mkv" }, await FilesAsync("&libraryFileStateTypeIds=Present&libraryFileStateTypeIds=Missing"));
            CollectionAssert.AreEquivalent(new[] { "present.mkv", "gone.mkv", "show.mkv" }, await FilesAsync("&libraryFileStateTypeIds=WithoutWork"));
            CollectionAssert.AreEquivalent(new[] { "gone.mkv" }, await FilesAsync("&libraryRootIds=" + movies + "&libraryFileStateTypeIds=Missing"));
            CollectionAssert.AreEquivalent(new[] { "gone.mkv", "show.mkv" }, await FilesAsync("&libraryRootIds=" + movies + "&libraryRootIds=" + series + "&libraryFileStateTypeIds=Missing"));
            // the single values of before still work
            CollectionAssert.AreEquivalent(new[] { "show.mkv" }, await FilesAsync("&libraryRootId=" + series + "&presence=2"));
        }

        [TestMethod]
        public async Task StoredFiles_SubtitleColumn_MatchesTheFileTypes()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path);
            var rootId = await CreateRootAsync(host, await CreateMountAsync(host), "Movies", MediaType.Movie);
            foreach (var path in new[] { "a.SRT", "b.ass", "c.Ssa", "d.vtt", "e.sub", "f.idx", "g.sup", "h.mkv", "srt.txt", "i.srt.mkv" })
            {
                await host.Fixture.RunSqlAsync($"""INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt") VALUES ({rootId}, '{path}', 1, now(), now())""");
                Assert.AreEqual(LibraryFileTypes.IsSubtitle(path), await host.ScalarAsync($"""SELECT "IsSubtitle" FROM "StoredFiles" WHERE "RelativePath" = '{path}'"""), path);
            }
        }

        [TestMethod]
        public async Task Operations_QueueOncePerRootAndResumeAfterRestart()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path);
            var mountId = await CreateMountAsync(host);
            var rootId = await CreateRootAsync(host, mountId, "Movies", MediaType.Movie);

            using var queued = await host.SendAsync(HttpMethod.Post, Roots + "/" + rootId + "/scans");
            using var duplicate = await host.SendAsync(HttpMethod.Post, Roots + "/" + rootId + "/scans");
            Assert.AreEqual((await queued.Content.ReadFromJsonAsync<QueueLibraryScanResultV1>())!.Id, (await duplicate.Content.ReadFromJsonAsync<QueueLibraryScanResultV1>())!.Id);

            // A crashed worker leaves running work behind.
            await host.Fixture.RunSqlAsync("UPDATE \"Operations\" SET \"OperationStatusTypeId\" = 2, \"StartedAt\" = now()");
            await using var scope = host.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<RequeueOperationsV1>().ExecuteAsync<UpdateResult>(new OperationQueueParametersV1(), default);
            Assert.AreEqual((short)1, await host.ScalarAsync("SELECT \"OperationStatusTypeId\" FROM \"Operations\""));

            using var operations = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/activity?activityTabTypeId=Queue");
            Assert.AreEqual(OperationType.LibraryScan, (await operations.Content.ReadFromJsonAsync<PageResult<ActivityItemV1>>())!.Items.Single().OperationTypeId);
        }

        [TestMethod]
        public async Task Scan_IsQueuedAgainAfterTheIntervalButNotForOfflineStorage()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path);
            var mountId = await CreateMountAsync(host);
            await CreateRootAsync(host, mountId, "Movies", MediaType.Movie);
            async Task<bool> ScheduleAsync()
            {
                await using var scope = host.Services.CreateAsyncScope();
                return (await scope.ServiceProvider.GetRequiredService<ScheduleLibraryScansV1>().ExecuteAsync<UpdateResult>(new LibraryScanScheduleParametersV1(), default,
                    CancellationToken.None)).Success;
            }

            // A recent scan is enough.
            Assert.IsTrue(await ScheduleAsync());
            Assert.IsFalse(await ScheduleAsync());
            await host.Fixture.RunSqlAsync("UPDATE \"Operations\" SET \"CreatedAt\" = now() - interval '25 hours', \"OperationStatusTypeId\" = 3, \"FinishedAt\" = now()");
            Assert.IsTrue(await ScheduleAsync());
            Assert.AreEqual(2L, await host.ScalarAsync("SELECT count(*) FROM \"Operations\" WHERE \"OperationTypeId\" = 1"));

            // A sleeping NAS stays asleep.
            await host.Fixture.RunSqlAsync("UPDATE \"Operations\" SET \"CreatedAt\" = now() - interval '25 hours', \"OperationStatusTypeId\" = 3, \"FinishedAt\" = now()");
            await host.Fixture.RunSqlAsync("INSERT INTO \"StorageMountStates\" (\"StorageMountId\", \"StorageAvailabilityTypeId\", \"CheckedAt\") VALUES (" + mountId + ", 2, now())");
            Assert.IsFalse(await ScheduleAsync());

            // Off in the instance settings, nothing is rescanned; finished history leaves after 30 days.
            await host.Fixture.RunSqlAsync("DELETE FROM \"StorageMountStates\"; UPDATE \"InstanceSettings\" SET \"LibraryScanIntervalHours\" = 0");
            Assert.IsFalse(await ScheduleAsync());
            await host.Fixture.RunSqlAsync("UPDATE \"Operations\" SET \"FinishedAt\" = now() - interval '31 days' WHERE \"Id\" = (SELECT min(\"Id\") FROM \"Operations\")");
            await using var scope = host.Services.CreateAsyncScope();
            Assert.IsTrue((await scope.ServiceProvider.GetRequiredService<PruneOperationsV1>().ExecuteAsync<UpdateResult>(new PruneOperationsParametersV1(), default, CancellationToken.None)).Success);
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"Operations\""));

            // Beyond its room the oldest finished entries leave first.
            await host.Fixture.RunSqlAsync("""
                UPDATE "InstanceSettings" SET "HistoryMegabytes" = 1;
                INSERT INTO "Operations" ("OperationTypeId", "OperationStatusTypeId", "FinishedAt") SELECT 3, 3, now() - make_interval(secs => number) FROM generate_series(1, 20000) AS number;
                """);
            Assert.IsTrue((await scope.ServiceProvider.GetRequiredService<PruneOperationsV1>().ExecuteAsync<UpdateResult>(new PruneOperationsParametersV1(), default, CancellationToken.None)).Success);
            Assert.IsTrue((long)(await host.ScalarAsync("SELECT count(*) FROM \"Operations\""))! < 20000);
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"Operations\" WHERE \"OperationTypeId\" = 3 AND \"FinishedAt\" < now() - interval '19999 seconds'"));
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"Operations\" WHERE \"OperationTypeId\" = 3 AND \"FinishedAt\" = (SELECT max(\"FinishedAt\") FROM \"Operations\" WHERE \"OperationTypeId\" = 3)"));
        }

        [TestMethod]
        public async Task Storage_ConfiguredLocalPath_IsNotAConnectionUntilConnectedAndThenBrowsable()
        {
            using var storage = new TemporaryDirectory();
            Directory.CreateDirectory(System.IO.Path.Combine(storage.Path, "Movies"));
            await using var host = await CreateHostAsync(storage.Path);

            // The deployment offers the path, but it is no connection yet: the folder browser has to offer it and connect it on choosing.
            using var offered = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/storage/local-paths");
            Assert.AreEqual(HttpStatusCode.OK, offered.StatusCode, await offered.Content.ReadAsStringAsync());
            CollectionAssert.Contains((await offered.Content.ReadFromJsonAsync<BaseDataList<StorageLocalPathV1>>())!.Select(path => path.LocalPath).ToArray(), storage.Path);
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"StorageMounts\""));

            // The body the folder browser sends: writable, named like the folder.
            using var created = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/storage/mounts", new
            {
                name = System.IO.Path.GetFileName(storage.Path),
                storageProtocolTypeId = (int)StorageProtocolType.Local,
                host = (string?)null,
                sharePath = storage.Path,
                protocolVersion = (string?)null,
                username = (string?)null,
                domain = (string?)null,
                isReadOnly = false,
                password = (string?)null
            });
            Assert.AreEqual(HttpStatusCode.OK, created.StatusCode, await created.Content.ReadAsStringAsync());
            var mountId = (await created.Content.ReadFromJsonAsync<CreateStorageMountResultV1>())!.Id;
            using var checkedMount = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/storage/mounts/" + mountId + "/check");
            Assert.AreEqual(HttpStatusCode.OK, checkedMount.StatusCode, await checkedMount.Content.ReadAsStringAsync());

            // The connection lists the folders below the path and is writable.
            using var folders = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/storage/mounts/" + mountId + "/directories", new ReadStorageDirectoriesDataV1(""));
            Assert.AreEqual(HttpStatusCode.OK, folders.StatusCode, await folders.Content.ReadAsStringAsync());
            CollectionAssert.AreEqual(new[] { "Movies" }, (await folders.Content.ReadFromJsonAsync<BaseDataList<StorageDirectoryV1>>())!.Select(directory => directory.Name).ToArray());
            Assert.AreEqual(false, await host.ScalarAsync("SELECT \"IsReadOnly\" FROM \"StorageMounts\" WHERE \"Id\" = " + mountId));
        }

        [TestMethod]
        public async Task Storage_LocalPathWhoseNasDropped_IsNotMountedAndNeverScannedOrWritten()
        {
            using var storage = new TemporaryDirectory();
            var library = System.IO.Path.Combine(storage.Path, "media");
            Directory.CreateDirectory(System.IO.Path.Combine(library, "Movies"));
            File.WriteAllText(System.IO.Path.Combine(library, "Movies", "Film (2020).mkv"), "film");
            await using var host = await CreateHostAsync(storage.Path, settings: new Dictionary<string, string> { ["Storage:LocalPaths:2"] = library });
            using var created = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/storage/mounts",
                new SaveStorageMountDataV1("media", StorageProtocolType.Local, null, library, null, null, null, false, null));
            Assert.AreEqual(HttpStatusCode.OK, created.StatusCode, await created.Content.ReadAsStringAsync());
            var mountId = (await created.Content.ReadFromJsonAsync<CreateStorageMountResultV1>())!.Id;
            using var rooted = await host.SendAsync(HttpMethod.Post, Roots, new CreateLibraryRootDataV1("Movies", MediaType.Movie, mountId, ""));
            Assert.AreEqual(HttpStatusCode.OK, rooted.StatusCode, await rooted.Content.ReadAsStringAsync());
            var rootId = (await rooted.Content.ReadFromJsonAsync<CreateLibraryRootResultV1>())!.Id;

            // Online with files: the folder's filesystem is confirmed and the scan finds the film.
            Assert.AreEqual(StorageAvailabilityType.Available, (await CheckAsync()).StorageAvailabilityTypeId);
            var confirmed = await host.ScalarAsync("SELECT \"FilesystemIdentity\" FROM \"StorageMounts\" WHERE \"Id\" = " + mountId) as string;
            Assert.IsNotNull(confirmed);
            await ScanAsync(host, rootId);
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"StoredFiles\" WHERE \"MissingSince\" IS NULL"));

            var filmId = await host.ScalarAsync("SELECT \"Id\" FROM \"StoredFiles\"");
            using var assigned = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/library/files/" + filmId + "/assignment", new AssignLibraryFileDataV1(null, "Film", null, null, null));
            Assert.AreEqual(HttpStatusCode.OK, assigned.StatusCode, await assigned.Content.ReadAsStringAsync());

            // The NAS drops: only the empty mount point stays. Not online, the scan refuses and no file turns missing.
            Directory.Move(library, library + ".nas");
            Directory.CreateDirectory(library);
            var empty = await CheckAsync();
            Assert.AreEqual(StorageAvailabilityType.Offline, empty.StorageAvailabilityTypeId);
            Assert.AreEqual("storage_not_mounted", empty.DiagnosticCode);
            await ScanAsync(host, rootId);
            Assert.AreEqual("storage_not_mounted", await host.ScalarAsync("SELECT \"ErrorKey\" FROM \"Operations\" ORDER BY \"Id\" DESC LIMIT 1"));
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"StoredFiles\" WHERE \"MissingSince\" IS NOT NULL"));
            Assert.AreEqual(confirmed, await host.ScalarAsync("SELECT \"FilesystemIdentity\" FROM \"StorageMounts\" WHERE \"Id\" = " + mountId));

            // Only the library's own folder turns up empty while the storage still answers: nothing turns missing either.
            Directory.CreateDirectory(System.IO.Path.Combine(library, "Movies"));
            await host.Fixture.RunSqlAsync("UPDATE \"LibraryRoots\" SET \"RelativePath\" = 'Movies' WHERE \"Id\" = " + rootId);
            await ScanAsync(host, rootId);
            Assert.AreEqual("storage_not_mounted", await host.ScalarAsync("SELECT \"ErrorKey\" FROM \"Operations\" ORDER BY \"Id\" DESC LIMIT 1"));
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"StoredFiles\" WHERE \"MissingSince\" IS NOT NULL"));
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"StoredFiles\""));
            await host.Fixture.RunSqlAsync("UPDATE \"LibraryRoots\" SET \"RelativePath\" = '' WHERE \"Id\" = " + rootId);
            Directory.Delete(System.IO.Path.Combine(library, "Movies"));

            // Another filesystem than the confirmed one (stray files on the host disk) is no NAS either, also for writes.
            File.WriteAllText(System.IO.Path.Combine(library, "stray.txt"), "host disk");
            await host.Fixture.RunSqlAsync("UPDATE \"StorageMounts\" SET \"FilesystemIdentity\" = 'nfs4:00' WHERE \"Id\" = " + mountId);
            var changed = await CheckAsync();
            Assert.AreEqual("storage_mount_changed", changed.DiagnosticCode);
            await ScanAsync(host, rootId);
            Assert.AreEqual("storage_mount_changed", await host.ScalarAsync("SELECT \"ErrorKey\" FROM \"Operations\" ORDER BY \"Id\" DESC LIMIT 1"));
            Assert.AreEqual(0L, await host.ScalarAsync("SELECT count(*) FROM \"StoredFiles\" WHERE \"MissingSince\" IS NOT NULL"));
            var files = new Jularr.Integrations.Logic.Storage.LocalStorageFiles(library, "nfs4:00");
            var refused = await Assert.ThrowsExactlyAsync<Jularr.Integrations.Data.Nas.NasMountException>(() => files.CreateDirectoryAsync("Movies", CancellationToken.None));
            Assert.AreEqual("storage_mount_changed", refused.Code);
            Assert.IsFalse(Directory.Exists(System.IO.Path.Combine(library, "Movies")));

            // The NAS is back: online again, and saving the connection forgets the confirmed filesystem.
            Directory.Delete(library, true);
            Directory.Move(library + ".nas", library);
            await host.Fixture.RunSqlAsync("UPDATE \"StorageMounts\" SET \"FilesystemIdentity\" = '" + confirmed + "' WHERE \"Id\" = " + mountId);
            Assert.AreEqual(StorageAvailabilityType.Available, (await CheckAsync()).StorageAvailabilityTypeId);
            using var saved = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/storage/mounts/" + mountId,
                new SaveStorageMountDataV1("media", StorageProtocolType.Local, null, library, null, null, null, false, null));
            Assert.AreEqual(HttpStatusCode.OK, saved.StatusCode, await saved.Content.ReadAsStringAsync());
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"FilesystemIdentity\" IS NULL FROM \"StorageMounts\" WHERE \"Id\" = " + mountId));

            async Task<StorageMountStatusV1> CheckAsync()
            {
                using var check = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/storage/mounts/" + mountId + "/check");
                Assert.AreEqual(HttpStatusCode.OK, check.StatusCode, await check.Content.ReadAsStringAsync());
                return (await check.Content.ReadFromJsonAsync<StorageMountStatusV1>())!;
            }
        }

        [TestMethod]
        public async Task Storage_LocalPathsWakeAndBrowsing_StayInsideConfiguredConnections()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path);

            // Local connections only from deployment configuration.
            using var unknown = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/storage/mounts",
                new SaveStorageMountDataV1("Local", StorageProtocolType.Local, null, "/srv/other", null, null, null, true, null));
            Assert.AreEqual(HttpStatusCode.BadRequest, unknown.StatusCode);
            using var local = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/storage/mounts",
                new SaveStorageMountDataV1("Local", StorageProtocolType.Local, null, "/media/library", null, null, null, true, null));
            Assert.AreEqual(HttpStatusCode.OK, local.StatusCode, await local.Content.ReadAsStringAsync());

            // Host-native paths come only from the allowlist; exports stay POSIX.
            using var traversal = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/storage/mounts",
                new SaveStorageMountDataV1("Local", StorageProtocolType.Local, null, "/media/library/../other", null, null, null, true, null));
            Assert.AreEqual(HttpStatusCode.BadRequest, traversal.StatusCode);
            using var windowsExport = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/storage/mounts",
                new SaveStorageMountDataV1("NAS", StorageProtocolType.Nfs, "nas.test", "D:\volume1", "4.1", null, null, true, null));
            Assert.AreEqual(HttpStatusCode.BadRequest, windowsExport.StatusCode);
            if (OperatingSystem.IsWindows())
            {
                using var drive = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/storage/mounts",
                    new SaveStorageMountDataV1("Drive", StorageProtocolType.Local, null, storage.Path, null, null, null, true, null));
                Assert.AreEqual(HttpStatusCode.OK, drive.StatusCode, await drive.Content.ReadAsStringAsync());
            }

            // Wake settings require a device address.
            using var invalidWake = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/storage/mounts",
                new SaveStorageMountDataV1("NAS", StorageProtocolType.Nfs, "nas.test", "/volume1", "4.1", null, null, true, null, null, null, true));
            Assert.AreEqual(HttpStatusCode.BadRequest, invalidWake.StatusCode);
            using var invalidMac = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/storage/mounts",
                new SaveStorageMountDataV1("NAS", StorageProtocolType.Nfs, "nas.test", "/volume1", "4.1", null, null, true, null, "00:11:22:33:44", null, true));
            Assert.AreEqual(HttpStatusCode.BadRequest, invalidMac.StatusCode);
            var mountId = await CreateMountAsync(host);
            using var wake = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/storage/mounts/" + mountId + "/wake");
            Assert.AreEqual(HttpStatusCode.OK, wake.StatusCode, await wake.Content.ReadAsStringAsync());
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"WakeOnDemand\" FROM \"StorageMounts\" WHERE \"Id\" = " + mountId));

            // Directory choices stay below the connection.
            Directory.CreateDirectory(Path.Combine(storage.Path, mountId.ToString(), "Movies"));
            Directory.CreateDirectory(Path.Combine(storage.Path, mountId.ToString(), "Series"));
            using var listed = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/storage/mounts/" + mountId + "/directories", new ReadStorageDirectoriesDataV1(""));
            Assert.AreEqual(HttpStatusCode.OK, listed.StatusCode, await listed.Content.ReadAsStringAsync());
            CollectionAssert.AreEqual(new[] { "Movies", "Series" }, (await listed.Content.ReadFromJsonAsync<StorageDirectoryV1[]>())!.Select(item => item.Name).ToArray());
            using var escaped = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/storage/mounts/" + mountId + "/directories", new ReadStorageDirectoriesDataV1(".."));
            Assert.AreEqual(HttpStatusCode.BadRequest, escaped.StatusCode);
            using var missing = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/storage/mounts/" + mountId + "/directories", new ReadStorageDirectoriesDataV1("Missing"));
            Assert.AreEqual(HttpStatusCode.ServiceUnavailable, missing.StatusCode);

            // Removal without a helper forgets the configuration.
            using var removed = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/storage/mounts/" + mountId + "/removal", new RemoveStorageMountDataV1(1));
            Assert.AreEqual(HttpStatusCode.OK, removed.StatusCode, await removed.Content.ReadAsStringAsync());
        }

        [TestMethod]
        public async Task Razor_StoragePathsAndLibraryIdentity_UseRealForms()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path, razor: true);
            var mountId = await CreateMountAsync(host);
            var movies = Path.Combine(storage.Path, mountId.ToString(), "Movies", "Film (2001)");
            Directory.CreateDirectory(movies);
            File.WriteAllText(Path.Combine(movies, "Film.2001.1080p.mkv"), "film");

            // Paths are chosen through the safe folder browser.
            using var browse = await host.SendAsync(HttpMethod.Get, "/Admin/Storage?storageMountId=" + mountId + "&browse=");
            var html = await browse.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, browse.StatusCode, html);
            StringAssert.Contains(html, "browse=Movies");
            using var added = await host.SendAsync(HttpMethod.Post, "/Admin/Storage?storageMountId=" + mountId + "&handler=Root&browse=Movies", new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = Token(html), ["StorageMountId"] = mountId.ToString(), ["RelativePath"] = "Movies", ["Name"] = "Movies", ["MediaTypeId"] = "1"
            });
            Assert.AreEqual(HttpStatusCode.Redirect, added.StatusCode, await added.Content.ReadAsStringAsync());
            var rootId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"LibraryRoots\""))!;
            await ScanAsync(host, rootId);

            // Identification creates the Work.
            using var overview = await host.SendAsync(HttpMethod.Get, "/Admin/Library");
            html = await overview.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, overview.StatusCode, html);
            StringAssert.Contains(html, "/Admin/Library/Unmatched?root=" + rootId);
            using var rescan = await host.SendAsync(HttpMethod.Post, "/Admin/Library?PageNumber=1&handler=Scan&libraryRootId=" + rootId,
                new Dictionary<string, string> { ["__RequestVerificationToken"] = Token(html) });
            Assert.AreEqual(HttpStatusCode.Redirect, rescan.StatusCode, await rescan.Content.ReadAsStringAsync());
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"Operations\" WHERE \"OperationTypeId\" = 1 AND \"OperationStatusTypeId\" IN (1, 2)"));
            await using (var scope = host.Services.CreateAsyncScope())
            {
                Assert.IsTrue(await OperationWorker.RunNextAsync(scope.ServiceProvider, NullLogger.Instance, OperationType.LibraryScan, CancellationToken.None, CancellationToken.None));
            }
            using var library = await host.SendAsync(HttpMethod.Get, "/Admin/Library/Unmatched");
            html = await library.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, library.StatusCode, html);
            StringAssert.Contains(html, "value=\"Film\"");
            var fileId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"StoredFiles\""))!;
            using var assigned = await host.SendAsync(HttpMethod.Post, "/Admin/Library/Unmatched?PageNumber=1&handler=Assign&storedFileId=" + fileId, new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = Token(html), ["Title"] = "Film"
            });
            Assert.AreEqual(HttpStatusCode.Redirect, assigned.StatusCode, await assigned.Content.ReadAsStringAsync());
            var workId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"Works\" WHERE \"CanonicalTitle\" = 'Film'"))!;

            // The overview counts the identified file, its title and the finished scans.
            using var counted = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/library/overview");
            var shown = (await counted.Content.ReadFromJsonAsync<BaseDataList<LibraryOverviewV1>>())!.Single();
            Assert.AreEqual((1L, 1L, 0L, 0L, false), (shown.WorkCount, shown.FileCount, shown.UnmatchedCount, shown.MissingCount, shown.IsScanning));
            Assert.IsNotNull(shown.LastScanAt);
            using var details = await host.SendAsync(HttpMethod.Get, "/Details/" + workId);
            Assert.AreEqual(HttpStatusCode.OK, details.StatusCode, await details.Content.ReadAsStringAsync());
            StringAssert.Contains(await details.Content.ReadAsStringAsync(), ">Versions<");

            // The tab shows the kept plan; before the worker's first one it offers to plan now.
            using var unplanned = await host.SendAsync(HttpMethod.Get, "/Admin/Library/Rename");
            html = await unplanned.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, unplanned.StatusCode, html);
            StringAssert.Contains(html, "handler=RenamePlan");
            Assert.IsFalse(html.Contains("Film/Film [HDTV-1080p].mkv", StringComparison.Ordinal));
            using var planned = await host.SendAsync(HttpMethod.Post, "/Admin/Library/Rename?PageNumber=1&handler=RenamePlan", new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = Token(html)
            });
            Assert.AreEqual(HttpStatusCode.Redirect, planned.StatusCode, await planned.Content.ReadAsStringAsync());

            // Renaming moves files through the confirmed preview only.
            using var preview = await host.SendAsync(HttpMethod.Get, "/Admin/Library/Rename");
            html = await preview.Content.ReadAsStringAsync();
            Assert.AreEqual(HttpStatusCode.OK, preview.StatusCode, html);
            StringAssert.Contains(html, "Film/Film [HDTV-1080p].mkv");
            using var renamed = await host.SendAsync(HttpMethod.Post, "/Admin/Library/Rename?PageNumber=1&handler=Rename", new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = Token(html), ["Fingerprint"] = Regex.Match(html, "value=\"([0-9a-f]{64})\"").Groups[1].Value
            });
            Assert.AreEqual(HttpStatusCode.Redirect, renamed.StatusCode, await renamed.Content.ReadAsStringAsync());
            Assert.IsTrue(File.Exists(Path.Combine(storage.Path, mountId.ToString(), "Movies", "Film", "Film [HDTV-1080p].mkv")));
            using var done = await host.SendAsync(HttpMethod.Get, renamed.Headers.Location!.OriginalString);
            StringAssert.Contains(await done.Content.ReadAsStringAsync(), "Files renamed: 1. Skipped: 0.");

            // Path pages stay navigable when empty.
            await host.Fixture.RunSqlAsync("INSERT INTO \"LibraryRoots\" (\"Name\", \"MediaTypeId\", \"StorageMountId\", \"RelativePath\") SELECT 'Root ' || n, 1, " + mountId + ", 'Root' || n FROM generate_series(1, 25) AS n");
            using var paths = await host.SendAsync(HttpMethod.Get, "/Admin/Storage?storageMountId=" + mountId + "&rootPageNumber=1");
            StringAssert.Contains(await paths.Content.ReadAsStringAsync(), "rootPageNumber=2");
            using var emptyPaths = await host.SendAsync(HttpMethod.Get, "/Admin/Storage?storageMountId=" + mountId + "&rootPageNumber=3");
            StringAssert.Contains(await emptyPaths.Content.ReadAsStringAsync(), "rootPageNumber=2");
        }

        [TestMethod]
        [DataRow("Show (2020)/Season 2/Show.S02E05.1080p.WEB-DL.mkv", MediaType.Series, "Show", WorkUnitType.Episode, "5", "2")]
        [DataRow("Series Name - tt39551287/Season 1/Series Name - S01E07 tt39551287.mkv", MediaType.Series, "Series Name", WorkUnitType.Episode, "7", "1")]
        [DataRow("Series Name - tvdb-12345/Season 1/Series Name - S01E07.mkv", MediaType.Series, "Series Name", WorkUnitType.Episode, "7", "1")]
        [DataRow("Anime Name/Anime Name - 012 [1080p].mkv", MediaType.Series, "Anime Name", WorkUnitType.Episode, "12", "1")]
        [DataRow("Manga Title/Manga Title v03 c012.5.cbz", MediaType.Book, "Manga Title", WorkUnitType.Chapter, "12.5", "3")]
        [DataRow("Novel/Novel Vol. 4.epub", MediaType.Book, "Novel", WorkUnitType.Volume, "4", null)]
        [DataRow("Album (1999)/03 - Song.flac", MediaType.Music, "Album", WorkUnitType.Track, "3", null)]
        [DataRow("Nintendo Switch/Example Quest (2017)/quest.nsp", MediaType.Game, "Example Quest", null, null, null)]
        [DataRow("Movie.Name.2010.2160p.BluRay.x265.mkv", MediaType.Movie, "Movie Name", null, null, null)]
        public void Parser_CommonLayouts_SuggestTitleAndUnit(string path, MediaType mediaType, string title, WorkUnitType? unitType, string? number, string? parent)
        {
            var parsed = MediaPathParser.Parse(path, mediaType);
            Assert.AreEqual(title, parsed.Title);
            Assert.AreEqual(unitType, parsed.WorkUnitTypeId);
            Assert.AreEqual(number is null ? null : decimal.Parse(number, System.Globalization.CultureInfo.InvariantCulture), parsed.UnitNumber);
            Assert.AreEqual(parent is null ? null : decimal.Parse(parent, System.Globalization.CultureInfo.InvariantCulture), parsed.ParentUnitNumber);
        }

        [TestMethod]
        [DataRow("Series/Season 1/Series - S01E01-E02.mkv")]
        [DataRow("Series/Season 1/Series - S01E01E02.mkv")]
        [DataRow("Series/Season 1/Series - S01E01-02.mkv")]
        [DataRow("Series/Season 1/Series - 1x01-02.mkv")]
        [DataRow("Series/Season 2/Series - S01E07.mkv")]
        [DataRow("Series/Season 1/Series - 2024.10.17.mkv")]
        [DataRow("Series/Season 1/Series - 2024-10-17.mkv")]
        public void Parser_AmbiguousEpisodePaths_NeedManualReview(string path)
        {
            var parsed = MediaPathParser.Parse(path, MediaType.Series);
            Assert.IsNull(parsed.WorkUnitTypeId, path);
        }

        [TestMethod]
        public async Task Scan_MatchesImportedSeriesAndKeepsAmbiguousFilesUnassigned()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path);
            var mountId = await CreateMountAsync(host);
            var folder = Path.Combine(storage.Path, mountId.ToString(), "Series", "Imported Show - tt39551287", "Season 1");
            var ambiguous = Path.Combine(storage.Path, mountId.ToString(), "Series", "Duplicate Show", "Season 1");
            Directory.CreateDirectory(folder);
            Directory.CreateDirectory(ambiguous);
            File.WriteAllText(Path.Combine(folder, "Imported Show - S01E07 HDTV-1080p tt39551287.mkv"), "episode");
            File.WriteAllText(Path.Combine(ambiguous, "Duplicate Show - S01E01.mkv"), "ambiguous");
            var rootId = await CreateRootAsync(host, mountId, "Series", MediaType.Series);
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "Works" ("MediaTypeId", "CanonicalTitle", "IsMediaSubtypeManual")
                VALUES (2, 'Imported Show', FALSE), (2, 'Duplicate Show', FALSE), (2, 'Duplicate Show', FALSE);
                """);

            await host.Fixture.RunSqlAsync("""
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value")
                SELECT "Id", 'imdb', 'tt39551287' FROM "Works" WHERE "CanonicalTitle" = 'Imported Show';
                """);
            await ScanAsync(host, rootId);
            Assert.AreEqual(1L, await host.ScalarAsync("""SELECT count(*) FROM "StoredFiles" WHERE "MediaAssetId" IS NOT NULL AND "RelativePath" LIKE 'Imported Show%' """));
            Assert.AreEqual(1L, await host.ScalarAsync("""SELECT count(*) FROM "StoredFiles" WHERE "MediaAssetId" IS NULL AND "RelativePath" LIKE 'Duplicate Show%' """));
            await ScanAsync(host, rootId);
            Assert.AreEqual(1L, await host.ScalarAsync("""SELECT count(*) FROM "MediaAssets" """));
        }

        [TestMethod]
        public void Parser_MixedSuffixIds_DoNotContaminateTheTitle()
        {
            const string path = "Example Show - tt39551287 - tvdb-24680/Season 1/Example Show - S01E07.mkv";
            Assert.AreEqual("Example Show", MediaPathParser.Parse(path, MediaType.Series).Title);
            Assert.AreEqual("Example Movie", MediaPathParser.Parse("Example Movie - tmdb-603 - tt0133093.mkv", MediaType.Movie).Title);
            Assert.AreEqual("Example Movie", MediaPathParser.Parse("Example Movie - tt0133093 - tmdb-603.mkv", MediaType.Movie).Title);
        }

        [TestMethod]
        public void Parser_PlexMatch_ExplicitInstructionsOverrideFilenameAndSeasonDefaults()
        {
            var parsed = MediaPathParser.Parse("Example Show/Season 1/Example Show - S01E07.mkv", MediaType.Series);
            var wrong = MediaPathParser.ParsePlexMatch("episode: S01E08: Season 1/Example Show - S01E07.mkv");
            var matched = MediaPathParser.ApplyPlexMatch(parsed, "Season 1/Example Show - S01E07.mkv", "Example Show - S01E07.mkv", wrong, MediaPathParser.ParsePlexMatch(""));
            Assert.AreEqual(WorkUnitType.Episode, matched.WorkUnitTypeId);
            Assert.AreEqual((1m, 8m), (matched.ParentUnitNumber, matched.UnitNumber));

            var wrongSeason = MediaPathParser.ParsePlexMatch("Season: 2");
            var mismatchedSeason = MediaPathParser.ApplyPlexMatch(parsed, "Season 1/Example Show - S01E07.mkv", "Example Show - S01E07.mkv",
                MediaPathParser.ParsePlexMatch(""), wrongSeason);
            Assert.AreEqual((2m, 7m), (mismatchedSeason.ParentUnitNumber, mismatchedSeason.UnitNumber));

            var conflicting = MediaPathParser.ParsePlexMatch("episode: S01E09: Example Show - S01E07.mkv");
            Assert.IsNull(MediaPathParser.ApplyPlexMatch(parsed, "Season 1/Example Show - S01E07.mkv", "Example Show - S01E07.mkv", wrong, conflicting).WorkUnitTypeId);
        }

        [TestMethod]
        public void Parser_NfoIdentity_RejectsConflictsAndExternalEntities()
        {
            var (ids, conflicted) = MediaPathParser.ParseNfo(
                """<tvshow><uniqueid type="imdb">tt39551287</uniqueid><tvdbid>24680</tvdbid></tvshow>""", MediaType.Series);
            Assert.IsFalse(conflicted);
            Assert.AreEqual("tt39551287", ids["imdb"]);
            Assert.AreEqual("24680", ids["tvdb"]);
            Assert.IsFalse(MediaPathParser.ParseNfo("\uFEFF" + """<tvshow><imdbid>tt39551287</imdbid></tvshow>""", MediaType.Series).Conflicted);

            Assert.IsTrue(MediaPathParser.ParseNfo(
                """<tvshow><imdbid>tt39551287</imdbid><uniqueid type="imdb">tt12345678</uniqueid></tvshow>""", MediaType.Series).Conflicted);
            Assert.IsTrue(MediaPathParser.ParseNfo(
                """<!DOCTYPE tvshow [<!ENTITY ex SYSTEM "file:///etc/passwd">]><tvshow><imdbid>&ex;</imdbid></tvshow>""", MediaType.Series).Conflicted);
        }

        [TestMethod]
        public async Task Scan_NfoIdentifiesSeriesWithDifferentFolderTitle()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path);
            var mountId = await CreateMountAsync(host);
            var folder = Path.Combine(storage.Path, mountId.ToString(), "Series", "Localized Folder", "Season 1");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(Directory.GetParent(folder)!.FullName, "tvshow.nfo"),
                """<tvshow><uniqueid type="imdb">tt39551287</uniqueid></tvshow>""");
            File.WriteAllText(Path.Combine(folder, "Localized Folder - S01E07.mkv"), "episode");
            var rootId = await CreateRootAsync(host, mountId, "Series", MediaType.Series);
            await host.Fixture.RunSqlAsync("""
                WITH work AS (
                    INSERT INTO "Works" ("MediaTypeId", "CanonicalTitle") VALUES (2, 'Original Name') RETURNING "Id"
                )
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value")
                SELECT "Id", 'imdb', 'tt39551287' FROM work;
                """);

            await ScanAsync(host, rootId);
            Assert.AreEqual(1L, await host.ScalarAsync("""SELECT count(*) FROM "StoredFiles" WHERE "MediaAssetId" IS NOT NULL """));
            Assert.AreEqual(1L, await host.ScalarAsync("""SELECT count(*) FROM "Works" """));
        }

        [TestMethod]
        public void Parser_PlexMatch_ReadsSeriesAndExplicitEpisodeHints()
        {
            var hints = MediaPathParser.ParsePlexMatch("""
                # Series folder
                show: A Different Series Title
                year: 2020
                imdbid: 39551287
                tvdbid: 24680
                ep: S01E07: Season 1/Unusual File.mkv
                """);
            Assert.IsFalse(hints.Conflicted);
            Assert.AreEqual("tt39551287", hints.Ids["imdb"]);
            Assert.AreEqual("24680", hints.Ids["tvdb"]);
            var parsed = MediaPathParser.ApplyPlexMatch(
                MediaPathParser.Parse("Unmatched Folder/Season 1/Unusual File.mkv", MediaType.Series),
                "Season 1/Unusual File.mkv", "Unusual File.mkv", hints, MediaPathParser.ParsePlexMatch(""));
            Assert.AreEqual("A Different Series Title", parsed.Title);
            Assert.AreEqual(2020, parsed.Year);
            Assert.AreEqual(1m, parsed.ParentUnitNumber);
            Assert.AreEqual(7m, parsed.UnitNumber);
            Assert.AreEqual(WorkUnitType.Episode, parsed.WorkUnitTypeId);

            var seasonHint = MediaPathParser.ParsePlexMatch("Season: 2\nEpisode: SP01: Special.mkv");
            var special = MediaPathParser.ApplyPlexMatch(parsed, "Season 2/Special.mkv", "Special.mkv", hints, seasonHint);
            Assert.AreEqual(0m, special.ParentUnitNumber);
            Assert.AreEqual(1m, special.UnitNumber);

            Assert.IsTrue(MediaPathParser.ParsePlexMatch("imdbid: tt39551287\nimdbid: tt12345678").Conflicted);
            Assert.IsTrue(MediaPathParser.ParsePlexMatch("Pattern: Show {se} {ep}").Conflicted);
        }

        [TestMethod]
        public async Task Scan_PlexMatchIdentifiesSeriesAndUnnumberedEpisode()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path);
            var mountId = await CreateMountAsync(host);
            var series = Path.Combine(storage.Path, mountId.ToString(), "Series", "Unrelated Folder");
            var folder = Path.Combine(series, "Season 1");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(series, ".plexmatch"), """
                imdbid: tt39551287
                episode: S01E07: Season 1/Unnumbered.mkv
                """);
            File.WriteAllText(Path.Combine(folder, "Unnumbered.mkv"), "episode");
            var rootId = await CreateRootAsync(host, mountId, "Series", MediaType.Series);
            await host.Fixture.RunSqlAsync("""
                WITH work AS (
                    INSERT INTO "Works" ("MediaTypeId", "CanonicalTitle") VALUES (2, 'Canonical Show') RETURNING "Id"
                )
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value")
                SELECT "Id", 'imdb', 'tt39551287' FROM work;
                """);

            await ScanAsync(host, rootId);
            Assert.AreEqual(1L, await host.ScalarAsync("""SELECT count(*) FROM "StoredFiles" WHERE "MediaAssetId" IS NOT NULL """));
        }

        [TestMethod]
        public async Task Scan_SeasonPlexMatchOverridesUnnumberedEpisode()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path);
            var mountId = await CreateMountAsync(host);
            var folder = Path.Combine(storage.Path, mountId.ToString(), "Series", "Different Title", "Season Two");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, ".plexmatch"), "Season: 2\nTVDBID: 13579\nEP: 07: Episode Seven.mkv");
            File.WriteAllText(Path.Combine(folder, "Episode Seven.mkv"), "episode");
            var rootId = await CreateRootAsync(host, mountId, "Series", MediaType.Series);
            await host.Fixture.RunSqlAsync("""
                WITH work AS (
                    INSERT INTO "Works" ("MediaTypeId", "CanonicalTitle") VALUES (2, 'Canonical Name') RETURNING "Id"
                )
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value")
                SELECT "Id", 'tvdb', '13579' FROM work;
                """);

            await ScanAsync(host, rootId);
            Assert.AreEqual(1L, await host.ScalarAsync("""SELECT count(*) FROM "StoredFiles" WHERE "MediaAssetId" IS NOT NULL """));
        }

        [TestMethod]
        public async Task Scan_UnsupportedPlexMatchPattern_DoesNotGuessAnEpisode()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path);
            var mountId = await CreateMountAsync(host);
            var folder = Path.Combine(storage.Path, mountId.ToString(), "Series", "Canonical Name", "Season 1");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(Directory.GetParent(folder)!.FullName, ".plexmatch"), "Pattern: Show Part {se} - {ep} - *");
            File.WriteAllText(Path.Combine(folder, "Canonical Name - S01E01.mkv"), "episode");
            var rootId = await CreateRootAsync(host, mountId, "Series", MediaType.Series);
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "Works" ("MediaTypeId", "CanonicalTitle") VALUES (2, 'Canonical Name');
                """);

            await ScanAsync(host, rootId);
            Assert.AreEqual(1L, await host.ScalarAsync("""SELECT count(*) FROM "StoredFiles" WHERE "MediaAssetId" IS NULL AND NOT "IsSubtitle" """));
        }

        [TestMethod]
        public async Task Scan_MovieNfoMatchesAnUnrelatedFolderName()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path);
            var mountId = await CreateMountAsync(host);
            var folder = Path.Combine(storage.Path, mountId.ToString(), "Movies", "Arbitrary Folder");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "movie.nfo"), """<movie><uniqueid type="imdb">tt12345678</uniqueid></movie>""");
            File.WriteAllText(Path.Combine(folder, "Unknown Title.mkv"), "movie");
            var rootId = await CreateRootAsync(host, mountId, "Movies", MediaType.Movie);
            await host.Fixture.RunSqlAsync("""
                WITH work AS (
                    INSERT INTO "Works" ("MediaTypeId", "CanonicalTitle") VALUES (1, 'Canonical Film') RETURNING "Id"
                )
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value")
                SELECT "Id", 'imdb', 'tt12345678' FROM work;
                """);

            await ScanAsync(host, rootId);
            Assert.AreEqual(1L, await host.ScalarAsync("""SELECT count(*) FROM "StoredFiles" WHERE "MediaAssetId" IS NOT NULL """));
        }

        [TestMethod]
        public async Task Scan_ConflictingNfoIdentity_DoesNotAssociateMovie()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path);
            var mountId = await CreateMountAsync(host);
            var folder = Path.Combine(storage.Path, mountId.ToString(), "Movies", "Canonical Film - tt12345678");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "movie.nfo"), """<movie><imdbid>tt39551287</imdbid></movie>""");
            File.WriteAllText(Path.Combine(folder, "Canonical Film - tt12345678.mkv"), "movie");
            var rootId = await CreateRootAsync(host, mountId, "Movies", MediaType.Movie);
            await host.Fixture.RunSqlAsync("""
                WITH work AS (
                    INSERT INTO "Works" ("MediaTypeId", "CanonicalTitle") VALUES (1, 'Canonical Film') RETURNING "Id"
                )
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value")
                SELECT "Id", 'imdb', 'tt12345678' FROM work;
                """);

            await ScanAsync(host, rootId);
            Assert.AreEqual(1L, await host.ScalarAsync("""SELECT count(*) FROM "StoredFiles" WHERE "MediaAssetId" IS NULL """));
            Assert.AreEqual(1L, await host.ScalarAsync("""SELECT count(*) FROM "Works" """));
        }

        [TestMethod]
        public async Task Scan_CaseDistinctFolders_KeepTheirOwnNfoIdentity()
        {
            using var storage = new TemporaryDirectory();
            Directory.CreateDirectory(Path.Combine(storage.Path, "CaseProbe"));
            if (Directory.Exists(Path.Combine(storage.Path, "caseprobe")))
            {
                Assert.Inconclusive("This regression needs a case-sensitive filesystem; Linux CI exercises it.");
            }

            await using var host = await CreateHostAsync(storage.Path);
            var mountId = await CreateMountAsync(host);
            foreach (var (folderName, imdb) in new[] { ("Film", "tt12345678"), ("film", "tt39551287") })
            {
                var folder = Path.Combine(storage.Path, mountId.ToString(), "Movies", folderName);
                Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder, "movie.nfo"), "<movie><imdbid>" + imdb + "</imdbid></movie>");
                File.WriteAllText(Path.Combine(folder, "Film.mkv"), "movie");
            }
            var rootId = await CreateRootAsync(host, mountId, "Movies", MediaType.Movie);
            await host.Fixture.RunSqlAsync("""
                WITH work AS (
                    INSERT INTO "Works" ("MediaTypeId", "CanonicalTitle") VALUES (1, 'First Film'), (1, 'Second Film') RETURNING "Id", "CanonicalTitle"
                )
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value")
                SELECT "Id", 'imdb', CASE "CanonicalTitle" WHEN 'First Film' THEN 'tt12345678' ELSE 'tt39551287' END FROM work;
                """);
            await ScanAsync(host, rootId);
            await ScanAsync(host, rootId);
            Assert.AreEqual(2L, await host.ScalarAsync("""
                SELECT count(DISTINCT asset."WorkId") FROM "StoredFiles" AS file JOIN "MediaAssets" AS asset ON asset."Id" = file."MediaAssetId";
                """));
            Assert.AreEqual(2L, await host.ScalarAsync("""SELECT count(*) FROM "MediaAssets" """));
        }

        [TestMethod]
        [DataRow("Series/Season 1/Series - S01E01-E02.mkv", 1, 1, 2)]
        [DataRow("Series/Season 1/Series - S01E01E03.mkv", 1, 1, 3)]
        [DataRow("Series/Season 1/Series - S01E01-03.mkv", 1, 1, 3)]
        [DataRow("Series/Season 1/Series - 1x01-02.mkv", 1, 1, 2)]
        [DataRow("Series/Season 0/Series - S00E01-E02.mkv", 0, 1, 2)]
        public void Parser_EpisodeRange_ProvidesAllContiguousEpisodes(string path, int season, int first, int last)
        {
            var range = MediaPathParser.ParseEpisodeRange(path);
            Assert.IsNotNull(range, path);
            Assert.AreEqual((decimal)season, range.Season);
            CollectionAssert.AreEqual(Enumerable.Range(first, last - first + 1).Select(number => (decimal)number).ToArray(), range.Episodes.ToArray());
            Assert.IsNull(MediaPathParser.Parse(path, MediaType.Series).WorkUnitTypeId, path);
        }

        [TestMethod]
        [DataRow("Series/Season 2/Series - S01E01-E02.mkv")]
        [DataRow("Series/Season 1/Series - S01E00-E02.mkv")]
        [DataRow("Series/Season 1/Series - S01E01-E02-E03.mkv")]
        [DataRow("Series/Season 1/Series - S01E01E02E04.mkv")]
        [DataRow("Series/Season 1/Series - S01E05-E01.mkv")]
        [DataRow("Series/Season 1/Series - S01E01-E09.mkv")]
        [DataRow("Series/Season 1/Series - 1x03-01.mkv")]
        [DataRow("Series/Season 1/Series - 2024-10-17.mkv")]
        public void Parser_EpisodeRange_RejectsContradictionsAndUnboundedSpans(string path)
        {
            Assert.IsNull(MediaPathParser.ParseEpisodeRange(path));
        }

        [TestMethod]
        public async Task MultiEpisodeCoverage_RelationalLinksStayWithinTheirWork()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path);
            await host.Fixture.RunSqlAsync("""
                WITH work AS (
                    INSERT INTO "Works" ("MediaTypeId", "CanonicalTitle") VALUES (2, 'One Show') RETURNING "Id"
                ), season AS (
                    INSERT INTO "WorkUnits" ("WorkId", "WorkUnitTypeId", "Number")
                    SELECT work."Id", 1, 1 FROM work RETURNING "Id", "WorkId"
                )
                INSERT INTO "WorkUnits" ("WorkId", "ParentWorkUnitId", "WorkUnitTypeId", "Number")
                SELECT season."WorkId", season."Id", 2, number
                FROM season CROSS JOIN generate_series(1, 2) AS number;
                """);
            var workId = (long)(await host.ScalarAsync("""SELECT "Id" FROM "Works" WHERE "CanonicalTitle" = 'One Show'"""))!;
            await host.Fixture.RunSqlAsync($"""
                WITH edition AS (
                    INSERT INTO "WorkEditions" ("WorkId") VALUES ({workId}) RETURNING "Id", "WorkId"
                ), version AS (
                    INSERT INTO "WorkVersions" ("WorkId", "WorkEditionId")
                    SELECT "WorkId", "Id" FROM edition RETURNING "Id", "WorkId"
                )
                INSERT INTO "MediaAssets" ("WorkId", "WorkVersionId", "WorkUnitId", "MediaAssetTypeId")
                SELECT version."WorkId", version."Id", episode."Id", 1
                FROM version
                    JOIN "WorkUnits" AS episode ON episode."WorkId" = version."WorkId"
                WHERE episode."WorkUnitTypeId" = 2 AND episode."Number" = 1;
                """);
            Assert.AreEqual(1L, await host.ScalarAsync("""SELECT count(*) FROM "MediaAssetUnitCoverage" """));

            await host.Fixture.RunSqlAsync("""
                INSERT INTO "MediaAssetAdditionalUnits" ("MediaAssetId", "WorkId", "WorkUnitId")
                SELECT asset."Id", asset."WorkId", episode."Id"
                FROM "MediaAssets" AS asset
                    JOIN "WorkUnits" AS episode ON episode."WorkId" = asset."WorkId"
                WHERE episode."WorkUnitTypeId" = 2 AND episode."Number" = 2;
                """);
            Assert.AreEqual(2L, await host.ScalarAsync("""SELECT count(*) FROM "MediaAssetUnitCoverage" """));
            Assert.AreEqual(1L, await host.ScalarAsync("""SELECT count(*) FROM "MediaAssets" """));
            await host.Fixture.RunSqlAsync("""DELETE FROM "MediaAssets";""");
            Assert.AreEqual(0L, await host.ScalarAsync("""SELECT count(*) FROM "MediaAssetAdditionalUnits" """));
            Assert.AreEqual(0L, await host.ScalarAsync("""SELECT count(*) FROM "MediaAssetUnitCoverage" """));
        }

        [TestMethod]
        public async Task Scan_MultiEpisodeFile_CoversEveryEpisodeItHolds()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path);
            var mountId = await CreateMountAsync(host);
            var folder = Path.Combine(storage.Path, mountId.ToString(), "Series", "Example Show - tt39551287", "Season 1");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "Example Show - S01E01.mkv"), "first");
            File.WriteAllText(Path.Combine(folder, "Example Show - S01E01-E02.mkv"), "double");
            var rootId = await CreateRootAsync(host, mountId, "Series", MediaType.Series);
            await host.Fixture.RunSqlAsync("""
                WITH work AS (
                    INSERT INTO "Works" ("MediaTypeId", "CanonicalTitle") VALUES (2, 'Example Show') RETURNING "Id"
                )
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value")
                SELECT "Id", 'imdb', 'tt39551287' FROM work;
                """);

            await ScanAsync(host, rootId);
            // The single episode and the double file: the second file is the primary unit of episode 1 as a further version and covers episode 2.
            Assert.AreEqual(2L, await host.ScalarAsync("""SELECT count(*) FROM "StoredFiles" WHERE "MediaAssetId" IS NOT NULL """));
            Assert.AreEqual(1L, await host.ScalarAsync("""SELECT count(*) FROM "MediaAssetAdditionalUnits" """));
            Assert.AreEqual(2L, await host.ScalarAsync("""SELECT count(DISTINCT "WorkUnitId") FROM "MediaAssetUnitCoverage" """));

            // The double file may replace the single episode, never the other way round: episode 2 would be gone, even when the administrator keeps only one version.
            var single = (long)(await host.ScalarAsync("""SELECT "MediaAssetId" FROM "StoredFiles" WHERE "RelativePath" LIKE '%S01E01.mkv'"""))!;
            var both = (long)(await host.ScalarAsync("""SELECT "MediaAssetId" FROM "StoredFiles" WHERE "RelativePath" LIKE '%S01E01-E02.mkv'"""))!;
            await host.Fixture.RunSqlAsync("""UPDATE "StorageMounts" SET "IsReadOnly" = FALSE;""");
            await using var sql = new SqlContext(host.Fixture.Database);
            await sql.BeginAsync(SqlAccessMode.ReadOnly);
            var context = new LogicContext(sql);
            foreach (var isConfirmed in new[] { false, true })
            {
                Assert.AreEqual(0, (await context.ReadReplacedFilesAsync(new ReplacingAssetsData([single], isConfirmed), default)).Count);
                Assert.AreEqual(1, (await context.ReadReplacedFilesAsync(new ReplacingAssetsData([both], isConfirmed), default)).Count);
            }
        }

        [TestMethod]
        public async Task Scan_UnknownImdbId_ResolvesViaTvdbOnceAndImportsEpisode()
        {
            using var storage = new TemporaryDirectory();
            var source = new FakeTvdbSeries();
            await using var host = await CreateSeriesHostAsync(storage.Path, new FakeTmdbIdentity(), source);

            var mountId = await CreateMountAsync(host);
            var folder = Path.Combine(storage.Path, mountId.ToString(), "Series", "Example Show - tt39551287", "Season 1");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "Example Show - S01E07 - Night tt39551287.mkv"), "episode");
            var rootId = await CreateRootAsync(host, mountId, "Series", MediaType.Series);

            await ScanAsync(host, rootId);
            Assert.AreEqual(1L, await host.ScalarAsync("""
                SELECT count(*)
                FROM "StoredFiles" AS file
                JOIN "MediaAssets" AS asset ON asset."Id" = file."MediaAssetId"
                JOIN "WorkExternalIdentities" AS identity ON identity."WorkId" = asset."WorkId"
                WHERE identity."Namespace" = 'imdb' AND identity."Value" = 'tt39551287';
                """));
            Assert.AreEqual(1, source.RemoteRequests);
            await ScanAsync(host, rootId);
            Assert.AreEqual(1, source.RemoteRequests);
        }

        [TestMethod]
        public async Task Scan_ManyUnknownImdbIds_ResolvesEverySeriesInOneScan()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateSeriesHostAsync(storage.Path, new FakeTmdbSeries());

            var mountId = await CreateMountAsync(host);
            for (var number = 1; number <= 20; number++)
            {
                var folder = Path.Combine(storage.Path, mountId.ToString(), "Series", $"Show {number} - tt{2000000 + number}", "Season 1");
                Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder, $"Show {number} - S01E01 tt{2000000 + number}.mkv"), "episode");
            }

            var rootId = await CreateRootAsync(host, mountId, "Series", MediaType.Series);
            await ScanAsync(host, rootId);
            Assert.AreEqual(20L, await host.ScalarAsync("""SELECT count(*) FROM "StoredFiles" WHERE "MediaAssetId" IS NOT NULL """));
            Assert.AreEqual(0L, await host.ScalarAsync("""SELECT count(*) FROM "Operations" WHERE "OperationTypeId" = 1 AND "OperationStatusTypeId" = 1 """));
        }

        [TestMethod]
        public async Task Scan_OutOfLookupBudget_QueuesTheNextScanForTheRest()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateSeriesHostAsync(storage.Path, new FakeTmdbSeries());

            var mountId = await CreateMountAsync(host);
            for (var number = 1; number <= 3; number++)
            {
                var folder = Path.Combine(storage.Path, mountId.ToString(), "Series", $"Show {number} - tt{2000000 + number}", "Season 1");
                Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder, $"Show {number} - S01E01 tt{2000000 + number}.mkv"), "episode");
            }

            var rootId = await CreateRootAsync(host, mountId, "Series", MediaType.Series);
            var budget = ExecuteLibraryScanV1.LookupBudget;
            ExecuteLibraryScanV1.LookupBudget = TimeSpan.Zero;
            try
            {
                await ScanAsync(host, rootId);
            }
            finally
            {
                ExecuteLibraryScanV1.LookupBudget = budget;
            }

            Assert.AreEqual(1L, await host.ScalarAsync("""SELECT count(*) FROM "StoredFiles" WHERE "MediaAssetId" IS NOT NULL """));
            Assert.AreEqual(1L, await host.ScalarAsync("""SELECT count(*) FROM "Operations" WHERE "OperationTypeId" = 1 AND "OperationStatusTypeId" = 1 """));
        }

        [TestMethod]
        public async Task Scan_WorkKnownByTmdbOnly_GetsItsEpisodesFromTvdbThenTakesTheFile()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateSeriesHostAsync(storage.Path, new FakeTmdbSeries());

            // What a media server sync leaves: the series with its ids, but no seasons or episodes.
            await host.Fixture.RunSqlAsync("""
                WITH work AS (
                    INSERT INTO "Works" ("MediaTypeId", "CanonicalTitle", "ReleaseYear") VALUES (2, 'Show 1', 2020) RETURNING "Id"
                )
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value")
                SELECT "Id", item."Namespace", item."Value" FROM work CROSS JOIN (VALUES ('imdb', 'tt2000001'), ('tmdb_tv', '1')) AS item ("Namespace", "Value");
                """);
            var mountId = await CreateMountAsync(host);
            var folder = Path.Combine(storage.Path, mountId.ToString(), "Series", "Show 1 - tt2000001", "Season 1 - tt2000001");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "Show 1 - S01E01 - Pilot WEBDL-1080p [DE+EN] tt2000001.mkv"), "episode");
            var rootId = await CreateRootAsync(host, mountId, "Series", MediaType.Series);

            await ScanAsync(host, rootId);
            Assert.AreEqual(1L, await host.ScalarAsync("""SELECT count(*) FROM "StoredFiles" WHERE "MediaAssetId" IS NOT NULL """));
            Assert.AreEqual(1L, await host.ScalarAsync("""SELECT count(*) FROM "Works" """));
        }

        [TestMethod]
        public async Task Scan_CatalogLinksAnotherTvdbIdThanTheFolder_TheFolderIdStaysTheWorksOwn()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateSeriesHostAsync(storage.Path, new FakeTmdbSeries());

            // The Work (from a media server) holds the series' TheTVDB id 4001; TMDB links the show to 7777.
            await host.Fixture.RunSqlAsync("""
                WITH work AS (
                    INSERT INTO "Works" ("MediaTypeId", "CanonicalTitle", "ReleaseYear") VALUES (2, 'Show 1', 2020) RETURNING "Id"
                )
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value")
                SELECT "Id", item."Namespace", item."Value" FROM work CROSS JOIN (VALUES ('imdb', 'tt2000001'), ('tvdb', '4001')) AS item ("Namespace", "Value");
                """);
            var mountId = await CreateMountAsync(host);
            var show = Path.Combine(storage.Path, mountId.ToString(), "Series", "Show 1 - tt2000001");
            var folder = Path.Combine(show, "Season 1");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(show, "tvshow.nfo"), "<tvshow><title>Show 1</title><uniqueid type=\"imdb\">tt2000001</uniqueid><uniqueid type=\"tvdb\">4001</uniqueid><uniqueid type=\"tmdb\">1</uniqueid></tvshow>");
            File.WriteAllText(Path.Combine(folder, "Show 1 - S01E01 - Pilot WEBDL-1080p tt2000001.mkv"), "episode");
            var rootId = await CreateRootAsync(host, mountId, "Series", MediaType.Series);

            await ScanAsync(host, rootId);
            Assert.AreEqual(1L, await host.ScalarAsync("""SELECT count(*) FROM "StoredFiles" WHERE "MediaAssetId" IS NOT NULL """));
            Assert.AreEqual(1L, await host.ScalarAsync("""SELECT count(*) FROM "Works" """));
            Assert.AreEqual("4001", await host.ScalarAsync("""SELECT "Value" FROM "WorkExternalIdentities" WHERE "Namespace" = 'tvdb' """));
        }

        [TestMethod]
        public async Task Scan_WorkHoldsTmdbsStaleTvdbId_TakesTheFolderIdAndTheFile()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateSeriesHostAsync(storage.Path, new FakeTmdbSeries());

            // An earlier import stored TMDB's TheTVDB link (7001); the folder, as Sonarr names it, says 4001.
            await host.Fixture.RunSqlAsync("""
                WITH work AS (
                    INSERT INTO "Works" ("MediaTypeId", "CanonicalTitle", "ReleaseYear") VALUES (2, 'Show 1', 2020) RETURNING "Id"
                )
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value")
                SELECT "Id", item."Namespace", item."Value" FROM work CROSS JOIN (VALUES ('tmdb_tv', '1'), ('imdb', 'tt2000001'), ('tvdb', '7001')) AS item ("Namespace", "Value");
                """);
            var mountId = await CreateMountAsync(host);
            var show = Path.Combine(storage.Path, mountId.ToString(), "Series", "Show 1 - tt2000001");
            var folder = Path.Combine(show, "Season 1");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(show, "tvshow.nfo"), "<tvshow><title>Show 1</title><uniqueid type=\"imdb\">tt2000001</uniqueid><uniqueid type=\"tvdb\">4001</uniqueid><uniqueid type=\"tmdb\">1</uniqueid></tvshow>");
            File.WriteAllText(Path.Combine(folder, "Show 1 - S01E01 - Pilot WEBDL-1080p tt2000001.mkv"), "episode");
            var rootId = await CreateRootAsync(host, mountId, "Series", MediaType.Series);

            await ScanAsync(host, rootId);
            Assert.AreEqual(1L, await host.ScalarAsync("""SELECT count(*) FROM "StoredFiles" WHERE "MediaAssetId" IS NOT NULL """));
            Assert.AreEqual(1L, await host.ScalarAsync("""SELECT count(*) FROM "Works" """));
            Assert.AreEqual("4001", await host.ScalarAsync("""SELECT "Value" FROM "WorkExternalIdentities" WHERE "Namespace" = 'tvdb' """));
        }

        [TestMethod]
        public async Task Scan_NoIdTheCatalogKnows_TitleAndYearNameOneEntry_TakeTheFile()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateSeriesHostAsync(storage.Path, new FakeTmdbSeries());

            // The IMDb id in the name is one TMDB does not link; the title and the year name exactly one series.
            var mountId = await CreateMountAsync(host);
            var folder = Path.Combine(storage.Path, mountId.ToString(), "Series", "Show 1 (2020) - tt9999999", "Season 1");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "Show 1 - S01E01 - Pilot WEBDL-1080p tt9999999.mkv"), "episode");
            var rootId = await CreateRootAsync(host, mountId, "Series", MediaType.Series);

            await ScanAsync(host, rootId);
            Assert.AreEqual(1L, await host.ScalarAsync("""SELECT count(*) FROM "StoredFiles" WHERE "MediaAssetId" IS NOT NULL """));
            Assert.AreEqual(1L, await host.ScalarAsync("""SELECT count(*) FROM "Works" """));
        }

        [TestMethod]
        public async Task Scan_FolderIdTheCatalogDoesNotKnowYet_StillTakesTheFileThroughItsOtherIds()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateSeriesHostAsync(storage.Path, new FakeTmdbSeries());

            // A new series: TMDB knows it by its own id and by IMDb, but does not link the TVDB id (9999) yet.
            var mountId = await CreateMountAsync(host);
            var show = Path.Combine(storage.Path, mountId.ToString(), "Series", "Show 1 - tt2000001");
            var folder = Path.Combine(show, "Season 1");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(show, "tvshow.nfo"), "<tvshow><title>Show 1</title><uniqueid type=\"imdb\">tt2000001</uniqueid><uniqueid type=\"tvdb\">9999</uniqueid><uniqueid type=\"tmdb\">1</uniqueid></tvshow>");
            File.WriteAllText(Path.Combine(folder, "Show 1 - S01E01 - Pilot WEBDL-1080p tt2000001.mkv"), "episode");
            var rootId = await CreateRootAsync(host, mountId, "Series", MediaType.Series);

            await ScanAsync(host, rootId);
            Assert.AreEqual(1L, await host.ScalarAsync("""SELECT count(*) FROM "StoredFiles" WHERE "MediaAssetId" IS NOT NULL """));
            Assert.AreEqual(1L, await host.ScalarAsync("""SELECT count(*) FROM "Works" """));
        }

        [TestMethod]
        public async Task Scan_WorkWithoutEpisodes_TakesSeasonsAndEpisodesFromTvdb()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateSeriesHostAsync(storage.Path, new FakeTmdbSeries());

            await host.Fixture.RunSqlAsync("""
                WITH work AS (
                    INSERT INTO "Works" ("MediaTypeId", "CanonicalTitle", "ReleaseYear") VALUES (2, 'Show 1', 2020) RETURNING "Id"
                )
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value")
                SELECT "Id", item."Namespace", item."Value" FROM work CROSS JOIN (VALUES ('imdb', 'tt2000001'), ('tmdb_tv', '1'), ('tvdb', '4001')) AS item ("Namespace", "Value");
                """);
            var mountId = await CreateMountAsync(host);
            var folder = Path.Combine(storage.Path, mountId.ToString(), "Series", "Show 1 - tt2000001", "Season 1 - tt2000001");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "Show 1 - S01E02 - Second WEBDL-1080p tt2000001.mkv"), "episode");
            var rootId = await CreateRootAsync(host, mountId, "Series", MediaType.Series);

            await ScanAsync(host, rootId);
            Assert.AreEqual(1L, await host.ScalarAsync("""SELECT count(*) FROM "StoredFiles" WHERE "MediaAssetId" IS NOT NULL """));
            Assert.AreEqual("Second from TVDB", await host.ScalarAsync("""SELECT "Title" FROM "WorkUnits" WHERE "WorkUnitTypeId" = 2 AND "Number" = 2 """));
            Assert.AreEqual(3L, await host.ScalarAsync("""SELECT count(*) FROM "WorkUnits" WHERE "WorkUnitTypeId" = 2 """));
            Assert.AreEqual(1L, await host.ScalarAsync("""SELECT count(*) FROM "Works" """));
        }

        [TestMethod]
        public async Task Scan_WorkKnowsOnlyOneOfTheFolderIds_StillTakesTheFile()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateSeriesHostAsync(storage.Path, new FakeTmdbSeries());
            await host.Fixture.RunSqlAsync("""
                WITH work AS (
                    INSERT INTO "Works" ("MediaTypeId", "CanonicalTitle", "ReleaseYear") VALUES (2, 'Show 1', 2020) RETURNING "Id"
                )
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") SELECT "Id", 'imdb', 'tt2000001' FROM work;
                """);
            var mountId = await CreateMountAsync(host);
            var show = Path.Combine(storage.Path, mountId.ToString(), "Series", "Show 1 - tt2000001");
            var folder = Path.Combine(show, "Season 1");
            Directory.CreateDirectory(folder);
            // The media server's own file names more ids than the Work stores, one of them (TVmaze) that no catalog here can check.
            File.WriteAllText(Path.Combine(show, "tvshow.nfo"), "<tvshow><title>Show 1</title><uniqueid type=\"imdb\">tt2000001</uniqueid><uniqueid type=\"tvdb\">4001</uniqueid><uniqueid type=\"tmdb\">1</uniqueid><uniqueid type=\"tvmaze\">55350</uniqueid></tvshow>");
            File.WriteAllText(Path.Combine(folder, "Show 1 - S01E02 - Second WEBDL-1080p tt2000001.mkv"), "episode");
            var rootId = await CreateRootAsync(host, mountId, "Series", MediaType.Series);

            await ScanAsync(host, rootId);
            Assert.AreEqual(1L, await host.ScalarAsync("""SELECT count(*) FROM "StoredFiles" WHERE "MediaAssetId" IS NOT NULL """));
            Assert.AreEqual(1L, await host.ScalarAsync("""SELECT count(*) FROM "Works" """));
        }

        // TheTVDB names the series 4001 with a special and two episodes; TMDB would name only one episode.
        // Series scans: TMDB names the series, TheTVDB describes them; both keys are set.
        private static async Task<Host> CreateSeriesHostAsync(string storagePath, HttpMessageHandler tmdb, FakeTvdbSeries? tvdb = null)
        {
            var host = await CreateHostAsync(storagePath, services: services =>
            {
                services.AddHttpClient<TmdbClient>().ConfigurePrimaryHttpMessageHandler(() => tmdb);
                services.AddHttpClient<Jularr.Integrations.Logic.Tvdb.TvdbClient>().ConfigurePrimaryHttpMessageHandler(() => tvdb ?? new FakeTvdbSeries());
            });
            foreach (var key in new[] { "tmdb", "tvdb" })
            {
                var provider = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"Providers\" WHERE \"Key\" = '" + key + "'"))!;
                using var secret = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/providers/" + provider + "/secret", new SaveProviderSecretDataV1("eyJ-library-identity-token"));
                Assert.AreEqual(HttpStatusCode.OK, secret.StatusCode, await secret.Content.ReadAsStringAsync());
            }

            return host;
        }

        // TheTVDB knows Show 1 as 4001 (and as 9999, an id TMDB does not link yet) with a special and two episodes, Show n of FakeTmdbSeries as 7000 + n
        // and Example Show as 24680, each with one episode; it finds a series by its IMDb id and Show 1 by its name.
        private sealed class FakeTvdbSeries : HttpMessageHandler
        {
            public int RemoteRequests { get; private set; }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var path = request.RequestUri!.AbsolutePath;
                if (path.StartsWith("/v4/search/remoteid/", StringComparison.Ordinal)) RemoteRequests++;
                var remote = path.StartsWith("/v4/search/remoteid/tt20000", StringComparison.Ordinal) && int.TryParse(path[^2..], out var show) && show > 1 ? 7000 + show : (int?)null;
                var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
                var id = parts is ["v4", "series", var value, ..] && int.TryParse(value, out var number) ? number : 0;
                var (name, imdb, tmdb) = id switch
                {
                    4001 or 9999 => ("Show 1", "tt2000001", 1),
                    > 7000 and < 7100 => ("Show " + (id - 7000), "tt" + (2000000 + id - 7000), id - 7000),
                    24680 => ("Example Show", "tt39551287", 1399),
                    _ => ((string?)null, (string?)null, 0)
                };
                var json = path switch
                {
                    "/v4/login" => """{"data":{"token":"tvdb-test-token"}}""",
                    "/v4/search/remoteid/tt2000001" => """{"data":[{"series":{"id":4001}}]}""",
                    "/v4/search/remoteid/tt39551287" => """{"data":[{"series":{"id":24680}}]}""",
                    _ when remote is { } found => $$$"""{"data":[{"series":{"id":{{{found}}}}}]}""",
                    "/v4/search" when request.RequestUri!.Query.Contains("Show%201", StringComparison.Ordinal)
                        => """{"data":[{"tvdb_id":"4001","name":"Show 1","year":"2020","type":"series","translations":{"eng":"Show 1"}}]}""",
                    "/v4/search" => """{"data":[]}""",
                    "/v4/series/4001/episodes/default" => """{"data":{"episodes":[{"id":10,"seasonNumber":0,"number":1,"name":"Special from TVDB"},{"id":11,"seasonNumber":1,"number":1,"name":"First from TVDB"},{"id":12,"seasonNumber":1,"number":2,"name":"Second from TVDB"}]},"links":{"next":null}}""",
                    _ when name is null => null,
                    _ when parts is [.., "extended"] => $$$"""{"data":{"id":{{{id}}},"name":"{{{name}}}","firstAired":"2020-01-01","remoteIds":[{"sourceName":"IMDB","id":"{{{imdb}}}"},{"sourceName":"TheMovieDB.com","id":"{{{tmdb}}}"}]}}""",
                    _ when parts is [.., "episodes", "default"] => $$$"""{"data":{"episodes":[{"id":{{{id * 10}}},"seasonNumber":1,"number":{{{(id == 24680 ? 7 : 1)}}},"name":"Pilot"}]},"links":{"next":null}}""",
                    _ => null
                };
                return Task.FromResult(json is null ? new HttpResponseMessage(HttpStatusCode.NotFound) :
                    new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") });
            }
        }

        // Every imdb id 2000001 to 2000099 is a series of its own.
        private sealed class FakeTmdbSeries : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var path = request.RequestUri!.AbsolutePath;
                string? json = null;
                if (path == "/3/search/tv")
                {
                    json = """{"results":[{"id":1,"name":"Show 1","first_air_date":"2020-01-01"}]}""";
                }
                else if (path == "/3/find/4001")
                {
                    json = """{"movie_results":[],"tv_results":[{"id":1}]}""";
                }
                else if (path.StartsWith("/3/find/tt20000", StringComparison.Ordinal))
                {
                    json = $$"""{"movie_results":[],"tv_results":[{"id":{{int.Parse(path[^2..])}}}]}""";
                }
                else if (path.StartsWith("/3/tv/", StringComparison.Ordinal))
                {
                    var id = int.Parse(path["/3/tv/".Length..]);
                    json = $$"""{"id":{{id}},"name":"Show {{id}}","first_air_date":"2020-01-01","external_ids":{"imdb_id":"tt{{2000000 + id}}","tvdb_id":{{7000 + id}}},"seasons":[{"season_number":1,"name":"Season 1","episode_count":1}]}""";
                }

                return Task.FromResult(json is null ? new HttpResponseMessage(HttpStatusCode.NotFound) :
                    new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") });
            }
        }

        [TestMethod]
        public async Task Scan_WithoutProviderId_MatchesUniqueLocalizedTitle()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path);
            var mountId = await CreateMountAsync(host);
            var folder = Path.Combine(storage.Path, mountId.ToString(), "Series", "Deutscher Titel (2020)", "Season 1");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "Deutscher Titel - S01E07.mkv"), "episode");
            var rootId = await CreateRootAsync(host, mountId, "Series", MediaType.Series);
            await host.Fixture.RunSqlAsync("""
                WITH work AS (
                    INSERT INTO "Works" ("MediaTypeId", "CanonicalTitle", "ReleaseYear") VALUES (2, 'Original Title', 2020) RETURNING "Id"
                )
                INSERT INTO "WorkTitles" ("WorkId", "Title", "IsManual")
                SELECT "Id", 'Deutscher Titel', TRUE FROM work;
                """);

            await ScanAsync(host, rootId);
            Assert.AreEqual(1L, await host.ScalarAsync("""SELECT count(*) FROM "StoredFiles" WHERE "MediaAssetId" IS NOT NULL """));
            Assert.AreEqual(1L, await host.ScalarAsync("""SELECT count(*) FROM "Works" """));
        }

        [TestMethod]
        public async Task Scan_WithoutProviderId_PrefersTheLibrarysWork_OverACatalogTitleOfTheSameName()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path);
            var mountId = await CreateMountAsync(host);
            var folder = Path.Combine(storage.Path, mountId.ToString(), "Series", "Same Name (2020)", "Season 1");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "Same Name - S01E01.mkv"), "episode");
            var rootId = await CreateRootAsync(host, mountId, "Series", MediaType.Series);

            // A catalog title of TheTVDB with the same name and year comes first; only the library's Work is wanted.
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle", "ReleaseYear", "CatalogNamespace") VALUES (8001, 2, 'Same Name', 2020, 'tvdb'), (8002, 2, 'Same Name', 2020, NULL);
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") VALUES (8001, 'tvdb', '8001');
                INSERT INTO "WantedItems" ("WorkId") VALUES (8002);
                """);

            await ScanAsync(host, rootId);
            Assert.AreEqual(8002L, await host.ScalarAsync("""SELECT asset."WorkId" FROM "StoredFiles" AS file JOIN "MediaAssets" AS asset ON asset."Id" = file."MediaAssetId" """));
        }

        [TestMethod]
        public async Task Scan_UnknownSecondProviderId_DoesNotGuessFromTheFirst()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path);
            var mountId = await CreateMountAsync(host);
            var folder = Path.Combine(storage.Path, mountId.ToString(), "Series", "Example Show - tt39551287 - tvdb-4444", "Season 1");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "Example Show - S01E07.mkv"), "episode");
            var rootId = await CreateRootAsync(host, mountId, "Series", MediaType.Series);
            await host.Fixture.RunSqlAsync("""
                WITH work AS (
                    INSERT INTO "Works" ("MediaTypeId", "CanonicalTitle") VALUES (2, 'Example Show') RETURNING "Id"
                )
                INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value")
                SELECT "Id", 'imdb', 'tt39551287' FROM work;
                """);

            await ScanAsync(host, rootId);
            Assert.AreEqual(1L, await host.ScalarAsync("""SELECT count(*) FROM "StoredFiles" WHERE "MediaAssetId" IS NULL AND NOT "IsSubtitle" """));
            Assert.AreEqual(1L, await host.ScalarAsync("""SELECT count(*) FROM "Works" """));
        }

        // TMDB gives Example Show's rating.
        private sealed class FakeTmdbIdentity : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var path = request.RequestUri!.AbsolutePath;
                var json = path switch
                {
                    "/3/tv/1399" => """{"id":1399,"name":"Example Show","first_air_date":"2020-01-01","external_ids":{"imdb_id":"tt39551287","tvdb_id":24680},"seasons":[{"season_number":1,"name":"Season 1","episode_count":1}]}""",
                    _ => null
                };
                return Task.FromResult(json is null ? new HttpResponseMessage(HttpStatusCode.NotFound) :
                    new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") });
            }
        }

        [TestMethod]
        public void Parser_ProviderIds_MatchAcrossFoldersAndRejectConflicts()
        {
            const string path = "Series - tt39551287 - tvdb-12345/Season 1/Series - S01E07 tt39551287.mkv";
            var (ids, conflicted) = MediaPathParser.ProviderIds(path, MediaType.Series);
            Assert.IsFalse(conflicted);
            Assert.AreEqual("tt39551287", ids["imdb"]);
            Assert.AreEqual("12345", ids["tvdb"]);

            var mismatched = MediaPathParser.ProviderIds(path.Replace("S01E07 tt39551287", "S01E07 tt12345678", StringComparison.Ordinal), MediaType.Series);
            Assert.IsTrue(mismatched.Conflicted);

            const string plex = "Series [imdbid-tt39551287] [tmdbid-1399] [tvdbid-24680]/Season 1/Series - S01E07.mkv";
            var (plexIds, plexConflict) = MediaPathParser.ProviderIds(plex, MediaType.Series);
            Assert.IsFalse(plexConflict);
            Assert.AreEqual("tt39551287", plexIds["imdb"]);
            Assert.AreEqual("1399", plexIds["tmdb_tv"]);
            Assert.AreEqual("24680", plexIds["tvdb"]);
            Assert.AreEqual("Series", MediaPathParser.Parse(plex, MediaType.Series).Title);

            const string plain = "Movie - imdb-tt1234567.mkv";
            Assert.AreEqual("Movie", MediaPathParser.Parse(plain, MediaType.Movie).Title);
            Assert.AreEqual("tt1234567", MediaPathParser.ProviderIds(plain, MediaType.Movie).Ids["imdb"]);
        }

        [TestMethod]
        public void Probe_FfprobeJson_MapsContainerAndStreams()
        {
            var probe = MediaProbeClient.Parse("""
                {"streams":[{"index":0,"codec_type":"video","codec_name":"hevc","width":3840,"height":2160,"disposition":{"default":1}},
                {"index":1,"codec_type":"audio","codec_name":"eac3","channels":6,"tags":{"language":"ger","title":"Deutsch"}},
                {"index":2,"codec_type":"subtitle","codec_name":"subrip","tags":{"language":"und"},"disposition":{"forced":1}},
                {"index":3,"codec_type":"attachment"}],
                "format":{"format_name":"matroska,webm","duration":"1442.512","bit_rate":"8000000"}}
                """);
            Assert.AreEqual("matroska", probe.Container);
            Assert.AreEqual(1442512L, probe.DurationMs);
            Assert.AreEqual(3, probe.Streams.Count);
            Assert.AreEqual(2160, probe.Streams[0].Height);
            Assert.AreEqual("ger", probe.Streams[1].Language);
            Assert.IsNull(probe.Streams[2].Language);
            Assert.IsTrue(probe.Streams[2].IsForced);
        }

        [TestMethod]
        public void Probe_FfprobeJson_ReadsBitDepthDynamicRangeAndStereo()
        {
            static Jularr.Integrations.Data.Media.MediaProbeStream Video(string stream) => MediaProbeClient.Parse("{\"streams\":[" + stream + "]}").Streams.Single();
            var hdr10 = Video("""{"index":0,"codec_type":"video","codec_name":"hevc","pix_fmt":"yuv420p10le","color_transfer":"smpte2084","color_primaries":"bt2020","side_data_list":[{"side_data_type":"Mastering display metadata"}]}""");
            Assert.AreEqual((10, "HDR10", false), (hdr10.BitDepth, hdr10.DynamicRange, hdr10.Is3D));
            Assert.AreEqual("HDR10Plus", Video("""{"index":0,"codec_type":"video","color_transfer":"smpte2084","side_data_list":[{"side_data_type":"Mastering display metadata"},{"side_data_type":"HDR Dynamic Metadata SMPTE2094-40 (HDR10+)"}]}""").DynamicRange);
            Assert.AreEqual("HLG", Video("""{"index":0,"codec_type":"video","color_transfer":"arib-std-b67"}""").DynamicRange);
            Assert.AreEqual("PQ", Video("""{"index":0,"codec_type":"video","color_transfer":"smpte2084"}""").DynamicRange);
            Assert.AreEqual("DV HDR10", Video("""{"index":0,"codec_type":"video","color_transfer":"smpte2084","side_data_list":[{"side_data_type":"DOVI configuration record","dv_bl_signal_compatibility_id":1}]}""").DynamicRange);
            Assert.AreEqual("DV", Video("""{"index":0,"codec_type":"video","side_data_list":[{"side_data_type":"DOVI configuration record","dv_bl_signal_compatibility_id":0}]}""").DynamicRange);

            // Standard dynamic range at eight bits, a raw sample size wins, and the stereo mode marks 3D.
            var sdr = Video("""{"index":0,"codec_type":"video","pix_fmt":"yuv420p","color_transfer":"bt709"}""");
            Assert.AreEqual((8, (string?)null), (sdr.BitDepth, sdr.DynamicRange));
            Assert.AreEqual(12, Video("""{"index":0,"codec_type":"video","pix_fmt":"yuv420p10le","bits_per_raw_sample":"12"}""").BitDepth);
            Assert.IsTrue(Video("""{"index":0,"codec_type":"video","tags":{"stereo_mode":"1"}}""").Is3D);
            Assert.IsNull(Video("""{"index":1,"codec_type":"audio","codec_name":"dts","channels":6}""").BitDepth);
        }

        // The tracks of a file give the MediaInfo tokens of its name.
        [TestMethod]
        public void Rename_MediaTracks_FillTheMediaInfoTokens()
        {
            var info = LibraryRenameLogic.MediaDetails("""
                [{"MediaTrackTypeId":1,"Codec":"hevc","Language":null,"Channels":null,"BitDepth":10,"DynamicRange":"DV HDR10","Is3D":false},
                {"MediaTrackTypeId":2,"Codec":"dts","Language":"ger","Channels":6},{"MediaTrackTypeId":3,"Codec":"subrip","Language":"eng"}]
                """);
            Assert.AreEqual("10", info["MediaInfo VideoBitDepth"]);
            Assert.AreEqual("HDR", info["MediaInfo VideoDynamicRange"]);
            Assert.AreEqual("DV HDR10", info["MediaInfo VideoDynamicRangeType"]);
            Assert.AreEqual("", info["MediaInfo 3D"]);
            Assert.AreEqual("[EN]", info["MediaInfo SubtitleLanguagesAll"]);
            Assert.AreEqual("", LibraryRenameLogic.MediaDetails("""[{"MediaTrackTypeId":1,"Codec":"h264","DynamicRange":"DV SDR","Is3D":true}]""")["MediaInfo VideoDynamicRange"]);
            Assert.AreEqual("3D", LibraryRenameLogic.MediaDetails("""[{"MediaTrackTypeId":1,"Codec":"h264","Is3D":true}]""")["MediaInfo 3D"]);
        }

        // A scan counts the pages of a comic archive once; only image entries are pages.
        [TestMethod]
        public async Task Scan_CountsThePagesOfAComicArchive_Once()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path);
            var mountId = await CreateMountAsync(host);
            var manga = Path.Combine(storage.Path, mountId.ToString(), "Manga");
            Directory.CreateDirectory(manga);
            using (var archive = System.IO.Compression.ZipFile.Open(Path.Combine(manga, "Volume 1.cbz"), System.IO.Compression.ZipArchiveMode.Create))
            {
                foreach (var name in new[] { "001.jpg", "002.jpg", "003.png", "ComicInfo.xml", "notes.txt" })
                {
                    await using var entry = archive.CreateEntry(name).Open();
                    await entry.WriteAsync(new byte[] { 1, 2, 3 });
                }
            }

            File.WriteAllText(Path.Combine(manga, "Volume 2.epub"), "not a comic");
            var rootId = await CreateRootAsync(host, mountId, "Manga", MediaType.Book, MediaSubtype.Manga);
            await ScanAsync(host, rootId);
            Assert.AreEqual(3, await host.ScalarAsync("SELECT \"PageCount\" FROM \"StoredFiles\" WHERE \"RelativePath\" = 'Volume 1.cbz'"));
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"PagesCheckedAt\" IS NOT NULL FROM \"StoredFiles\" WHERE \"RelativePath\" = 'Volume 1.cbz'"));
            Assert.AreEqual(true, await host.ScalarAsync("SELECT \"PagesCheckedAt\" IS NULL AND \"PageCount\" IS NULL FROM \"StoredFiles\" WHERE \"RelativePath\" = 'Volume 2.epub'"));

            // A changed archive is counted again.
            using (var archive = System.IO.Compression.ZipFile.Open(Path.Combine(manga, "Volume 1.cbz"), System.IO.Compression.ZipArchiveMode.Update))
            {
                await using var entry = archive.CreateEntry("004.jpg").Open();
                await entry.WriteAsync(new byte[] { 1, 2, 3, 4 });
            }

            File.SetLastWriteTimeUtc(Path.Combine(manga, "Volume 1.cbz"), DateTime.UtcNow.AddMinutes(5));
            await ScanAsync(host, rootId);
            Assert.AreEqual(4, await host.ScalarAsync("SELECT \"PageCount\" FROM \"StoredFiles\" WHERE \"RelativePath\" = 'Volume 1.cbz'"));
        }

        [TestMethod]
        public async Task Rename_MovesOnlyTheConfirmedPreviewAndKeepsIdentity()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path);
            var mountId = await CreateMountAsync(host);
            var movies = Path.Combine(storage.Path, mountId.ToString(), "Movies");
            Directory.CreateDirectory(Path.Combine(movies, "Some Folder"));
            Directory.CreateDirectory(Path.Combine(movies, "Example Movie (2020)"));
            File.WriteAllText(Path.Combine(movies, "Some Folder", "movie file [Bluray-1080p].mkv"), "movie");
            File.WriteAllText(Path.Combine(movies, "Some Folder", "movie file [Bluray-1080p].en.srt"), "subtitle");
            File.WriteAllText(Path.Combine(movies, "Example Movie (2020)", "Example Movie (2020) [Bluray-1080p].mkv"), "someone else");
            var rootId = await CreateRootAsync(host, mountId, "Movies", MediaType.Movie);
            await ScanAsync(host, rootId);
            var fileId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"StoredFiles\" WHERE \"RelativePath\" = 'Some Folder/movie file [Bluray-1080p].mkv'"))!;
            using var assigned = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/library/files/" + fileId + "/assignment", new AssignLibraryFileDataV1(null, "Example Movie", null, null, null));
            Assert.AreEqual(HttpStatusCode.OK, assigned.StatusCode, await assigned.Content.ReadAsStringAsync());
            await host.Fixture.RunSqlAsync("UPDATE \"Works\" SET \"ReleaseYear\" = 2020");

            // The tab reads the kept plan: none before its first build.
            using var unbuilt = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/library/renames");
            Assert.AreEqual(HttpStatusCode.OK, unbuilt.StatusCode, await unbuilt.Content.ReadAsStringAsync());
            var none = (await unbuilt.Content.ReadFromJsonAsync<LibraryRenamePlanV1>())!;
            Assert.AreEqual(0, none.Items.Count);
            Assert.IsNull(none.BuiltAt);

            // The preview names every move; a taken name gets a counter; nothing moves yet.
            var plan = await BuildRenamePlanAsync(host);
            Assert.IsNotNull(plan.BuiltAt);
            CollectionAssert.AreEquivalent(new[] { "Example Movie (2020)/Example Movie (2020) [Bluray-1080p] (2).mkv", "Example Movie (2020)/Example Movie (2020) [Bluray-1080p] (2).en.srt" },
                plan.Items.Select(item => item.TargetPath).ToArray());
            Assert.IsTrue(File.Exists(Path.Combine(movies, "Some Folder", "movie file [Bluray-1080p].mkv")));
            Assert.AreEqual(2L, plan.Total);

            // A title's own page sees only its files, and applies only that part.
            var workId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"Works\""))!;
            using var own = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/library/renames?WorkId=" + workId);
            var ownPlan = (await own.Content.ReadFromJsonAsync<LibraryRenamePlanV1>())!;
            Assert.AreEqual(2, ownPlan.Items.Count);
            CollectionAssert.AreEqual(plan.Items.Select(item => item.StoredFileId + " " + item.TargetPath).ToArray(), ownPlan.Items.Select(item => item.StoredFileId + " " + item.TargetPath).ToArray());
            Assert.AreEqual(plan.Fingerprint, ownPlan.Fingerprint);
            using var other = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/library/renames?WorkId=" + (workId + 1000));
            var otherPlan = (await other.Content.ReadFromJsonAsync<LibraryRenamePlanV1>())!;
            Assert.AreEqual(0, otherPlan.Items.Count);
            Assert.AreEqual(0L, otherPlan.Total);
            using var foreign = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/library/renames", new ApplyLibraryRenamesDataV1(plan.Fingerprint, workId + 1000));
            Assert.AreEqual(HttpStatusCode.BadRequest, foreign.StatusCode);
            Assert.IsTrue(File.Exists(Path.Combine(movies, "Some Folder", "movie file [Bluray-1080p].mkv")));

            // Only the exact preview is applied.
            using var changed = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/library/renames", new ApplyLibraryRenamesDataV1(new string('0', 64)));
            Assert.AreEqual(HttpStatusCode.BadRequest, changed.StatusCode);
            StringAssert.Contains(await changed.Content.ReadAsStringAsync(), "library_rename_changed");

            // A kept plan that no longer matches the files is refused, and the tab then shows the current one.
            await host.Fixture.RunSqlAsync("UPDATE \"Works\" SET \"ReleaseYear\" = 2021");
            using var stale = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/library/renames");
            var stalePlan = (await stale.Content.ReadFromJsonAsync<LibraryRenamePlanV1>())!;
            Assert.AreEqual(plan.Fingerprint, stalePlan.Fingerprint);
            using var outdated = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/library/renames", new ApplyLibraryRenamesDataV1(stalePlan.Fingerprint));
            Assert.AreEqual(HttpStatusCode.BadRequest, outdated.StatusCode);
            StringAssert.Contains(await outdated.Content.ReadAsStringAsync(), "library_rename_changed");
            using var current = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/library/renames");
            var currentPlan = (await current.Content.ReadFromJsonAsync<LibraryRenamePlanV1>())!;
            Assert.AreNotEqual(plan.Fingerprint, currentPlan.Fingerprint);
            StringAssert.Contains(currentPlan.Items[0].TargetPath, "(2021)");
            Assert.IsTrue(File.Exists(Path.Combine(movies, "Some Folder", "movie file [Bluray-1080p].mkv")));
            await host.Fixture.RunSqlAsync("UPDATE \"Works\" SET \"ReleaseYear\" = 2020");
            Assert.AreEqual(plan.Fingerprint, (await BuildRenamePlanAsync(host)).Fingerprint);
            using var applied = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/library/renames", new ApplyLibraryRenamesDataV1(plan.Fingerprint));
            Assert.AreEqual(HttpStatusCode.OK, applied.StatusCode, await applied.Content.ReadAsStringAsync());
            var result = (await applied.Content.ReadFromJsonAsync<ApplyLibraryRenamesResultV1>())!;
            Assert.AreEqual(2, result.RenamedCount);
            Assert.AreEqual(0, result.SkippedCount);
            Assert.IsTrue(File.Exists(Path.Combine(movies, "Example Movie (2020)", "Example Movie (2020) [Bluray-1080p] (2).en.srt")));
            Assert.IsFalse(Directory.Exists(Path.Combine(movies, "Some Folder")));
            Assert.AreEqual("Example Movie (2020)/Example Movie (2020) [Bluray-1080p] (2).mkv",
                await host.ScalarAsync("SELECT \"RelativePath\" FROM \"StoredFiles\" WHERE \"Id\" = " + fileId + " AND \"MediaAssetId\" IS NOT NULL"));
            using var empty = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/library/renames");
            Assert.AreEqual(0, (await empty.Content.ReadFromJsonAsync<LibraryRenamePlanV1>())!.Items.Count);

            // A name taken on disk only skips the media file and its subtitles together.
            Directory.CreateDirectory(Path.Combine(movies, "Second"));
            File.WriteAllText(Path.Combine(movies, "Second", "second.mkv"), "second");
            File.WriteAllText(Path.Combine(movies, "Second", "second.en.srt"), "subtitle");
            await ScanAsync(host, rootId);
            var secondId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"StoredFiles\" WHERE \"RelativePath\" = 'Second/second.mkv'"))!;
            using var second = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/library/files/" + secondId + "/assignment", new AssignLibraryFileDataV1(null, "Second Movie", null, null, null));
            Assert.AreEqual(HttpStatusCode.OK, second.StatusCode, await second.Content.ReadAsStringAsync());
            Directory.CreateDirectory(Path.Combine(movies, "Second Movie"));
            File.WriteAllText(Path.Combine(movies, "Second Movie", "Second Movie.mkv"), "unscanned");
            // The assignment asks the worker for a new plan; it builds it when due.
            Assert.IsInstanceOfType<DateTime>(await host.ScalarAsync("SELECT \"RequestedAt\" FROM \"LibraryRenamePlans\""));
            await using (var scope = host.Services.CreateAsyncScope())
            {
                Assert.IsTrue((await scope.ServiceProvider.GetRequiredService<RefreshLibraryRenamePlanV1>().ExecuteAsync<UpdateResult>(new LibraryRenamePlanParametersV1(), default)).Success);
                Assert.IsFalse((await scope.ServiceProvider.GetRequiredService<RefreshLibraryRenamePlanV1>().ExecuteAsync<UpdateResult>(new LibraryRenamePlanParametersV1(), default)).Success);
            }

            using var blockedPreview = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/library/renames");
            var blockedPlan = (await blockedPreview.Content.ReadFromJsonAsync<LibraryRenamePlanV1>())!;
            Assert.AreEqual(DBNull.Value, await host.ScalarAsync("SELECT \"RequestedAt\" FROM \"LibraryRenamePlans\""));
            Assert.AreEqual(2, blockedPlan.Items.Count);
            using var blocked = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/library/renames", new ApplyLibraryRenamesDataV1(blockedPlan.Fingerprint));
            var blockedResult = (await blocked.Content.ReadFromJsonAsync<ApplyLibraryRenamesResultV1>())!;
            Assert.AreEqual(0, blockedResult.RenamedCount);
            Assert.AreEqual(2, blockedResult.SkippedCount);
            Assert.IsTrue(File.Exists(Path.Combine(movies, "Second", "second.en.srt")));
            Assert.AreEqual("unscanned", File.ReadAllText(Path.Combine(movies, "Second Movie", "Second Movie.mkv")));

            // Moving files is the Owner's.
            await host.Fixture.RunSqlAsync("UPDATE \"Accounts\" SET \"AccountRoleTypeId\" = 3 WHERE \"Id\" = 41");
            using var denied = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/library/renames");
            Assert.AreEqual(HttpStatusCode.Forbidden, denied.StatusCode);
        }

        [TestMethod]
        public async Task Rename_WithExcludedFilesLeavesThemWhereTheyAre()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path);
            var mountId = await CreateMountAsync(host);
            var movies = Path.Combine(storage.Path, mountId.ToString(), "Movies");
            Directory.CreateDirectory(Path.Combine(movies, "Some Folder"));
            File.WriteAllText(Path.Combine(movies, "Some Folder", "movie file [Bluray-1080p].mkv"), "movie");
            File.WriteAllText(Path.Combine(movies, "Some Folder", "movie file [Bluray-1080p].en.srt"), "subtitle");
            var rootId = await CreateRootAsync(host, mountId, "Movies", MediaType.Movie);
            await ScanAsync(host, rootId);
            var fileId = (long)(await host.ScalarAsync("SELECT \"Id\" FROM \"StoredFiles\" WHERE \"RelativePath\" = 'Some Folder/movie file [Bluray-1080p].mkv'"))!;
            using var assigned = await host.SendAsync(HttpMethod.Put, "/api/v1/admin/library/files/" + fileId + "/assignment", new AssignLibraryFileDataV1(null, "Example Movie", null, null, null));
            Assert.AreEqual(HttpStatusCode.OK, assigned.StatusCode, await assigned.Content.ReadAsStringAsync());
            await host.Fixture.RunSqlAsync("UPDATE \"Works\" SET \"ReleaseYear\" = 2020");
            var plan = await BuildRenamePlanAsync(host);
            Assert.AreEqual(2, plan.Items.Count);
            var subtitle = plan.Items.Single(item => item.RelativePath.EndsWith(".srt")).StoredFileId;

            // The subtitle is unticked: only the media file moves, the fingerprint is still that of the whole plan (without the list the whole plan moves, as the test above shows).
            using var some = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/library/renames", new ApplyLibraryRenamesDataV1(plan.Fingerprint, null, [subtitle]));
            Assert.AreEqual(HttpStatusCode.OK, some.StatusCode, await some.Content.ReadAsStringAsync());
            var result = (await some.Content.ReadFromJsonAsync<ApplyLibraryRenamesResultV1>())!;
            Assert.AreEqual((1, 0), (result.RenamedCount, result.SkippedCount));
            Assert.IsTrue(File.Exists(Path.Combine(movies, "Example Movie (2020)", "Example Movie (2020) [Bluray-1080p].mkv")));
            Assert.IsTrue(File.Exists(Path.Combine(movies, "Some Folder", "movie file [Bluray-1080p].en.srt")));
        }

        // The Owner plans the renames of all libraries now; the tab then reads that plan.
        internal static async Task<LibraryRenamePlanV1> BuildRenamePlanAsync(Host host)
        {
            using var built = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/library/renames/plan");
            Assert.AreEqual(HttpStatusCode.OK, built.StatusCode, await built.Content.ReadAsStringAsync());
            using var preview = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/library/renames");
            Assert.AreEqual(HttpStatusCode.OK, preview.StatusCode, await preview.Content.ReadAsStringAsync());
            var plan = (await preview.Content.ReadFromJsonAsync<LibraryRenamePlanV1>())!;
            Assert.AreEqual((await built.Content.ReadFromJsonAsync<LibraryRenamePlanBuiltV1>())!.Total, plan.Total);
            return plan;
        }

        [TestMethod]
        public void Rename_Plan_UsesTheImportLayoutPerType()
        {
            static LibraryRenameFileData File(long id, MediaType type, string path, string? title, WorkUnitType? unit = null, decimal? number = null, decimal? parent = null,
                MediaSubtype? subtype = null, string? unitTitle = null, DateTime? missing = null, int? width = null) =>
                new(id, 1, "Library", type, subtype, path, missing, title is null ? null : id, title, 2019, "Artist A, Artist B", unit, number, unitTitle, parent, null, null, null, 1, width);

            var plan = LibraryRenameLogic.Plan([
                File(1, MediaType.Series, "show/s1/ep2 [WEBDL-1080p].mkv", "Show", WorkUnitType.Episode, 2m, 1m),
                File(2, MediaType.Music, "rip/track.flac", "Album", WorkUnitType.Track, 3m, unitTitle: "Song: One"),
                File(3, MediaType.Book, "manga/half.cbz", "Manga", WorkUnitType.Volume, 1.5m, subtype: MediaSubtype.Manga),
                File(4, MediaType.Game, "roms/game.sfc", "Game"),
                File(5, MediaType.Movie, "gone.mkv", "Gone", missing: DateTime.UtcNow),
                File(6, MediaType.Movie, "kept (2019)/KEPT (2019).mkv", "Kept"),
                File(7, MediaType.Book, "loose.epub", "Book"),
                File(8, MediaType.Movie, "wide.mkv", "Wide", width: 1920)], NamingPatternTests.DefaultSet);

            CollectionAssert.AreEqual(new[]
            {
                "Show/Season 01/Show - S01E02 [WEBDL-1080p].mkv", "Artist A, Artist B/Album (2019)/03 - Song - One.flac", "Manga/Manga v01.5.cbz", "Unknown/Game (2019)/game.sfc", "Artist A/Book (2019)/Book.epub",
                "Wide (2019)/Wide (2019) [1080p].mkv"
            }, plan.Select(rename => rename.TargetPath).ToArray());
        }

        [TestMethod]
        public void Rename_Plan_SubtitlesFollowTheLongestStemAndGameFoldersIgnoreCase()
        {
            static LibraryRenameFileData File(long id, long rootId, MediaType type, string path, string? title) =>
                new(id, rootId, "Library", type, null, path, null, title is null ? null : id, title, 2019, null, null, null, null, null, null, null, null, 1, null);

            var plan = LibraryRenameLogic.Plan([
                File(1, 1, MediaType.Movie, "film/a.mkv", "A"),
                File(2, 1, MediaType.Movie, "film/a.part2.mkv", "B"),
                File(3, 1, MediaType.Movie, "film/a.mp4", "C"),
                File(4, 1, MediaType.Movie, "film/a.part2.en.srt", null),
                File(5, 1, MediaType.Movie, "film/a.en.srt", null),
                File(6, 2, MediaType.Game, "roms/game.sfc", "Game"),
                File(7, 2, MediaType.Game, "ROMS/readme.txt", null),
                File(8, 2, MediaType.Game, "single/other.sfc", "Other")], NamingPatternTests.DefaultSet);

            CollectionAssert.AreEqual(new[]
            {
                "1 A (2019)/A (2019).mkv", "5 A (2019)/A (2019).en.srt", "2 B (2019)/B (2019).mkv", "4 B (2019)/B (2019).en.srt", "3 C (2019)/C (2019).mp4", "8 Unknown/Other (2019)/other.sfc"
            }, plan.Select(rename => rename.StoredFileId + " " + rename.TargetPath).ToArray());
        }

        [TestMethod]
        public async Task RenameFiles_AbsoluteNumbers_CountTheTitlesRegularEpisodesOnly()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path);
            var mountId = await CreateMountAsync(host);
            Directory.CreateDirectory(Path.Combine(storage.Path, mountId.ToString(), "Shows"));
            var rootId = await CreateRootAsync(host, mountId, "Shows", MediaType.Series);

            // A catalog series without files, and a library series with specials and a double episode.
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (900001, 2, 'Catalog Show'), (900002, 2, 'Show');
                INSERT INTO "WorkUnits" ("Id", "WorkId", "ParentWorkUnitId", "WorkUnitTypeId", "Number") VALUES
                    (910001, 900001, NULL, 1, 1), (910002, 900001, 910001, 2, 1), (910003, 900001, 910001, 2, 2),
                    (910010, 900002, NULL, 1, 0), (910011, 900002, 910010, 2, 1),
                    (910020, 900002, NULL, 1, 1), (910021, 900002, 910020, 2, 1), (910022, 900002, 910020, 2, 2),
                    (910030, 900002, NULL, 1, 2), (910031, 900002, 910030, 2, 1), (910032, 900002, 910030, 2, 2);
                INSERT INTO "WorkEditions" ("Id", "WorkId") VALUES (920001, 900002);
                INSERT INTO "WorkVersions" ("Id", "WorkId", "WorkEditionId") VALUES (930001, 900002, 920001);
                INSERT INTO "MediaAssets" ("Id", "WorkId", "WorkVersionId", "WorkUnitId", "MediaAssetTypeId") VALUES (940001, 900002, 930001, 910031, 1), (940002, 900002, 930001, 910011, 1);
                INSERT INTO "MediaAssetAdditionalUnits" ("MediaAssetId", "WorkId", "WorkUnitId") VALUES (940001, 900002, 910032);
                INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "MediaAssetId", "LastSeenAt") VALUES
                    ({rootId}, 'double.mkv', 1, now(), 940001, now()), ({rootId}, 'double.en.srt', 1, now(), 940001, now()),
                    ({rootId}, 'loose.mkv', 1, now(), NULL, now()), ({rootId}, 'special.mkv', 1, now(), 940002, now());
                """);

            await using var sql = new SqlContext(host.Fixture.Database);
            await sql.BeginAsync(SqlAccessMode.ReadOnly);
            var files = await new LogicContext(sql).ReadLibraryRenameFilesAsync(null, default);
            await sql.CommitAsync();

            CollectionAssert.AreEqual(new[]
            {
                "double.en.srt 3 [3, 4] [1.000, 2.000]", "double.mkv 3 [3, 4] [1.000, 2.000]", "loose.mkv  [] []", "special.mkv  [] [1.000]"
            }, files.Select(file => file.RelativePath + " " + file.AbsoluteNumber + " " + file.AbsoluteNumbers + " " + file.EpisodeNumbers).ToArray());
        }

        // A catalog that knows no book.
        private sealed class EmptyBookCatalog : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(request.RequestUri!.Host == "openlibrary.org" ? """{"docs":[]}""" : """{"data":{"Page":{"media":[]}}}""", System.Text.Encoding.UTF8, "application/json")
                });
        }

        internal static async Task ScanAsync(Host host, long rootId)
        {
            using var queued = await host.SendAsync(HttpMethod.Post, Roots + "/" + rootId + "/scans");
            Assert.AreEqual(HttpStatusCode.OK, queued.StatusCode, await queued.Content.ReadAsStringAsync());
            await using var scope = host.Services.CreateAsyncScope();
            Assert.IsTrue(await OperationWorker.RunNextAsync(scope.ServiceProvider, NullLogger.Instance, OperationType.LibraryScan, CancellationToken.None, CancellationToken.None));
        }

        internal static async Task<long> CreateMountAsync(Host host)
        {
            using var created = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/storage/mounts",
                new SaveStorageMountDataV1("NAS", StorageProtocolType.Smb, "nas.test", "/media", "3.1.1", "jularr", null, true, "secret", "00:11:22:AA:BB:CC", "127.0.0.1", true, isVolume: true));
            Assert.AreEqual(HttpStatusCode.OK, created.StatusCode, await created.Content.ReadAsStringAsync());
            return (await created.Content.ReadFromJsonAsync<CreateStorageMountResultV1>())!.Id;
        }

        internal static async Task<long> CreateRootAsync(Host host, long mountId, string path, MediaType mediaType, MediaSubtype? subtype = null)
        {
            using var created = await host.SendAsync(HttpMethod.Post, Roots, new CreateLibraryRootDataV1(path, mediaType, mountId, path, subtype));
            Assert.AreEqual(HttpStatusCode.OK, created.StatusCode, await created.Content.ReadAsStringAsync());
            return (await created.Content.ReadFromJsonAsync<CreateLibraryRootResultV1>())!.Id;
        }

        internal static async Task<Host> CreateHostAsync(string mountRoot, bool razor = false, IReadOnlyDictionary<string, string>? settings = null,
            Action<IServiceCollection>? services = null)
        {
            var configuration = new Dictionary<string, string>(settings ?? new Dictionary<string, string>())
            {
                ["Storage:MountRoot"] = mountRoot,
                ["Storage:LocalPaths:0"] = "/media/library",
                ["Storage:LocalPaths:1"] = mountRoot
            };
            // A scan of a book library asks the book catalogs; a test never reaches the real ones (its own handler, registered later, wins).
            var host = await Host.CreateAsync(razor: razor, library: true, settings: configuration, services: collection =>
            {
                collection.AddHttpClient<Jularr.Integrations.Logic.OpenLibrary.OpenLibraryClient>().ConfigurePrimaryHttpMessageHandler(() => new EmptyBookCatalog());
                collection.AddHttpClient<Jularr.Integrations.Logic.AniList.AniListClient>().ConfigurePrimaryHttpMessageHandler(() => new EmptyBookCatalog());
                services?.Invoke(collection);
            });
            using var state = await host.SendAsync(HttpMethod.Get, "/api/v1/auth");
            using var login = await host.SendAsync(HttpMethod.Post, "/api/v1/auth/login", new LoginDataV1("a@example.test", "test-password-123"));
            Assert.AreEqual(HttpStatusCode.OK, login.StatusCode, await login.Content.ReadAsStringAsync());
            return host;
        }

        internal static string Token(string html) =>
            WebUtility.HtmlDecode(Regex.Match(html, "name=\"__RequestVerificationToken\" value=\"([^\"]+)\"").Groups[1].Value);

        internal sealed class TemporaryDirectory : IDisposable
        {
            public string Path { get; } = Directory.CreateTempSubdirectory("jularr-library-").FullName;

            public void Dispose() => Directory.Delete(Path, true);
        }
    }
}
