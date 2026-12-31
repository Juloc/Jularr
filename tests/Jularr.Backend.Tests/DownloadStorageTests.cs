using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Data.Admin.Storage.V1;
using Jularr.Backend.Data.Enums.Storage;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Logic.Storage;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Logic.Storage;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Logic.Common;
using Jularr.Integrations.Logic.Storage;
using Jularr.Integrations.Logic.Usenet;
using TemporaryDirectory = Jularr.Backend.Tests.LibraryTests.TemporaryDirectory;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class DownloadStorageTests
    {
        private static readonly string[] AutomountedNas =
        [
            "1897 732 0:80 / / rw,relatime - overlay overlay rw",
            "1908 1897 8:2 /mnt /mnt rw,relatime master:1 - ext4 /dev/sda2 rw",
            "1909 1908 0:41 / /mnt/arr_bay4_media rw,relatime master:20 - autofs systemd-1 rw",
            "1911 1909 0:520 / /mnt/arr_bay4_media rw,relatime master:479 - cifs //nas/media rw"
        ];

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void FilesystemIdentity_AutomountedNas_UsesVisibleCifsRegardlessOfLineOrder(bool reverse)
        {
            var mounts = reverse ? AutomountedNas.Reverse().ToArray() : AutomountedNas;
            var identity = StorageFileSystem.DownloadFilesystemIdentity("/mnt/arr_bay4_media/downloads/incomplete", mounts);
            Assert.IsNotNull(identity);
            Assert.IsTrue(identity.StartsWith("cifs:", StringComparison.Ordinal));
        }

        [TestMethod]
        [DataRow(false, false)]
        [DataRow(false, true)]
        [DataRow(true, false)]
        [DataRow(true, true)]
        public void FilesystemIdentity_AutomountedNas_PreservesExistingFingerprintsAcrossRemounts(bool includeDirectory, bool includeMountPoint)
        {
            var mounted = AutomountedNas.Where(line => !line.StartsWith("1909 ", StringComparison.Ordinal)).ToArray();
            var remounted = AutomountedNas.Select(line => line.Replace("1911 1909", "42 1909", StringComparison.Ordinal)).ToArray();
            const string path = "/mnt/arr_bay4_media/downloads/complete";
            var existing = StorageFileSystem.DownloadFilesystemIdentity(path, mounted, includeDirectory, includeMountPoint);
            Assert.IsNotNull(existing);
            Assert.AreEqual(existing, StorageFileSystem.DownloadFilesystemIdentity(path, AutomountedNas, includeDirectory, includeMountPoint));
            Assert.AreEqual(existing, StorageFileSystem.DownloadFilesystemIdentity(path, remounted, includeDirectory, includeMountPoint));
        }

        [TestMethod]
        public void FilesystemIdentity_UnmountedAutomount_DoesNotFallBackToTheVmDisk()
        {
            Assert.IsNull(StorageFileSystem.DownloadFilesystemIdentity("/mnt/arr_bay4_media/downloads/incomplete", AutomountedNas[..3]));
        }

        [TestMethod]
        [DataRow("tmpfs")]
        [DataRow("overlay")]
        [DataRow("autofs")]
        public void FilesystemIdentity_CoveredCifs_DoesNotAcceptTheHiddenNas(string filesystem)
        {
            string[] mounts = [.. AutomountedNas, $"1912 1911 0:521 / /mnt/arr_bay4_media rw - {filesystem} covered rw"];
            Assert.IsNull(StorageFileSystem.DownloadFilesystemIdentity("/mnt/arr_bay4_media/downloads/incomplete", mounts));
        }

        [TestMethod]
        public void FilesystemIdentity_ChildOfCoveredAutomount_IsNotVisibleThroughCifs()
        {
            string[] mounts = [.. AutomountedNas, "1912 1909 8:3 / /mnt/arr_bay4_media/downloads rw - ext4 /dev/old-disk rw"];
            var path = "/mnt/arr_bay4_media/downloads/incomplete";
            var visible = StorageFileSystem.DownloadFilesystemIdentity(path, AutomountedNas.Where(line => !line.StartsWith("1909 ", StringComparison.Ordinal)).ToArray());
            Assert.IsNotNull(visible);
            Assert.AreEqual(visible, StorageFileSystem.DownloadFilesystemIdentity(path, mounts));
        }

        private static DownloadStoragePaths Paths(string root, long? jobLimit = null, long? workspaceLimit = null)
        {
            var incomplete = Directory.CreateDirectory(Path.Combine(root, "Incomplete")).FullName;
            var complete = Directory.CreateDirectory(Path.Combine(root, "Complete")).FullName;
            return new DownloadStoragePaths(new DownloadStorageSettingsData(DownloadStorageArea.Direct, 1, "Incomplete", StorageFileSystem.DownloadFilesystemIdentity(incomplete),
                1, "Complete", StorageFileSystem.DownloadFilesystemIdentity(complete), 0, jobLimit, workspaceLimit, 2, 1, Guid.NewGuid()),
                Path.Combine(incomplete, "workspace"), Path.Combine(complete, "workspace"), new DownloadStorageReservations());
        }

        // Live: downloads waited with "storage unreachable" although the disk answered. A folder that cannot be read, a mount other than the confirmed one and
        // a reserve above the free space each name their own reason.
        [TestMethod]
        public void WaitingReason_NamesUnreachableChangedMountAndReserveApart()
        {
            using var folder = new TemporaryDirectory();
            var incomplete = Directory.CreateDirectory(Path.Combine(folder.Path, "Incomplete")).FullName;
            var complete = Directory.CreateDirectory(Path.Combine(folder.Path, "Complete")).FullName;
            DownloadStoragePaths Paths(string? identity, long reserve) => new(new DownloadStorageSettingsData(DownloadStorageArea.Direct, 1, "Incomplete", identity,
                1, "Complete", StorageFileSystem.DownloadFilesystemIdentity(complete), reserve, null, null, 2, 1, Guid.NewGuid()),
                Path.Combine(incomplete, "workspace"), Path.Combine(complete, "workspace"), new DownloadStorageReservations());
            string Reason(DownloadStoragePaths paths) => Assert.Throws<ServiceUnavailableException>(() => paths.CheckCapacity()).Code;

            var confirmed = StorageFileSystem.DownloadFilesystemIdentity(incomplete);
            Assert.AreEqual("download_storage_changed", Reason(Paths("ext4:" + new string('0', 64), 0)));
            Assert.AreEqual("download_storage_reserve", Reason(Paths(confirmed, long.MaxValue / 2)));
            Paths(confirmed, 0).CheckCapacity();
            Assert.AreEqual("download_storage_unavailable", Assert.Throws<ServiceUnavailableException>(() => DownloadStoragePaths.CompareIdentity(null, confirmed)).Code);
        }

        [TestMethod]
        public async Task JobWorkspace_MediaAndJobIdAreStableAcrossDownloadAndImport()
        {
            using var folder = new TemporaryDirectory();
            var paths = Paths(folder.Path);
            var book = await paths.PrepareIncompleteAsync(41, CancellationToken.None, MediaType.Book);
            Assert.IsTrue(book.EndsWith(Path.Combine("books", "j-41"), StringComparison.Ordinal));
            File.WriteAllText(Path.Combine(book, "novel.epub"), "ebook");
            var complete = await paths.CompleteAsync(41, book, null, CancellationToken.None, MediaType.Book);
            Assert.IsTrue(complete.EndsWith(Path.Combine("books", "j-41"), StringComparison.Ordinal));
            Assert.IsTrue(File.Exists(Path.Combine(complete, "novel.epub")));
            Assert.IsFalse(Directory.Exists(book));

            var anime = await paths.PrepareIncompleteAsync(42, CancellationToken.None, MediaType.Series, MediaSubtype.Anime);
            Assert.IsTrue(anime.EndsWith(Path.Combine("anime", "j-42"), StringComparison.Ordinal));
            Assert.AreEqual("tv", DownloadWorkspaceLayout.Category(MediaType.Series, null));
            Assert.AreEqual("manga", DownloadWorkspaceLayout.Category(MediaType.Book, MediaSubtype.Manga));

            paths.RemoveCompleted(41);
            paths.RemoveCompleted(42);
            Assert.IsFalse(Directory.Exists(complete));
            Assert.IsFalse(Directory.Exists(anime));
        }

        [TestMethod]
        public async Task JobWorkspace_LegacyNativeJobsRemainResolvableAndCleanable()
        {
            using var folder = new TemporaryDirectory();
            var paths = Paths(folder.Path);
            var legacy = Directory.CreateDirectory(Path.Combine(paths.IncompleteRoot, "123")).FullName;
            var resumed = await paths.PrepareIncompleteAsync(123, CancellationToken.None, MediaType.Book);
            Assert.AreEqual(legacy, resumed);
            File.WriteAllText(Path.Combine(resumed, "book.epub"), "ebook");
            var completed = await paths.CompleteAsync(123, resumed, null, CancellationToken.None, MediaType.Book);
            Assert.IsTrue(File.Exists(Path.Combine(completed, "book.epub")));
            paths.RemoveCompleted(123);
            Assert.IsFalse(Directory.Exists(completed));
        }

        [TestMethod]
        public void FilesystemFreeSpace_UsesContainingMountRatherThanRootDriveEnumeration()
        {
            using var directory = new TemporaryDirectory();
            var path = directory.Path;
            // The same code path also handles a CIFS/NFS mount propagated into a Docker
            // container, where DriveInfo.GetDrives may not enumerate the child mount.
            var mountPath = Path.GetPathRoot(path)!;
            if (OperatingSystem.IsLinux())
            {
                var mount = new DirectoryInfo(path);
                while (mount is not null && !StorageFileSystem.IsMountPoint(mount.FullName)) mount = mount.Parent;
                Assert.IsNotNull(mount);
                mountPath = mount.FullName;
            }
            var drive = new DriveInfo(mountPath);
            // The hosted CI runner writes to the same mount concurrently. Two consecutive
            // statvfs calls need not report byte-identical values even for the same filesystem.
            var before = drive.AvailableFreeSpace;
            var actual = StorageFileSystem.AvailableFreeSpace(path);
            var after = drive.AvailableFreeSpace;
            Assert.IsNotNull(actual);
            const long jitterAllowance = 16L * 1024 * 1024;
            Assert.IsTrue(actual.Value >= Math.Min(before, after) - jitterAllowance
                && actual.Value <= Math.Max(before, after) + jitterAllowance,
                $"Free space should match the containing mount (before {before}, observed {actual.Value}, after {after}).");
        }

        [TestMethod]
        public void Cleanup_PreservesLiveAndRecentFoldersAndNeverTakesForeignNames()
        {
            using var folder = new TemporaryDirectory();
            var paths = Paths(folder.Path);
            var old = Directory.CreateDirectory(paths.Incomplete(101)).FullName;
            var fresh = Directory.CreateDirectory(paths.Incomplete(102)).FullName;
            Directory.CreateDirectory(Path.Combine(paths.IncompleteRoot, "manual-not-a-job"));
            Directory.CreateDirectory(Path.Combine(paths.CompleteRoot, "partial-103"));
            var now = DateTime.UtcNow;
            Directory.SetLastWriteTimeUtc(old, now.AddDays(-8));
            Directory.SetLastWriteTimeUtc(fresh, now);
            Directory.SetLastWriteTimeUtc(Path.Combine(paths.CompleteRoot, "partial-103"), now.AddDays(-8));
            using var cleanup = new DirectDownloadCleanup();
            var found = cleanup.Candidates(paths, now);
            Assert.AreEqual(2, found.Count);
            Assert.IsTrue(found.Any(item => item.OperationId == 101));
            Assert.IsTrue(found.Any(item => item.OperationId == 103));
            Assert.IsFalse(found.Any(item => item.OperationId == 102));
            var candidate = found.Single(item => item.OperationId == 101);
            Assert.IsFalse(DirectDownloadCleanup.CanRemove(candidate, false, false, now), "An active operation is never cleaned.");
            Assert.IsTrue(DirectDownloadCleanup.CanRemove(candidate, true, true, now));
            DirectDownloadCleanup.Remove(paths, candidate, now, isMissing: true);
            Assert.IsFalse(Directory.Exists(old));
            Assert.IsTrue(Directory.Exists(fresh));
            Assert.IsTrue(Directory.Exists(Path.Combine(paths.IncompleteRoot, "manual-not-a-job")));
            Assert.IsTrue(Directory.Exists(Path.Combine(paths.CompleteRoot, "partial-103")));
        }

        [TestMethod]
        public void Cleanup_RejectsRecentFilesInsideOldOperationDirectory()
        {
            using var folder = new TemporaryDirectory();
            var paths = Paths(folder.Path);
            var directory = Directory.CreateDirectory(paths.Incomplete(8)).FullName;
            File.WriteAllText(Path.Combine(directory, "fresh.epub"), "do not remove");
            var now = DateTime.UtcNow;
            Directory.SetLastWriteTimeUtc(directory, now.AddDays(-8));
            var candidate = new DirectDownloadCleanup.Candidate(8, paths.IncompleteRoot, "8", now.AddDays(-8));
            Assert.Throws<InvalidDataException>(() => DirectDownloadCleanup.Remove(paths, candidate, now, isMissing: false));
            Assert.IsTrue(File.Exists(Path.Combine(directory, "fresh.epub")));
        }

        [TestMethod]
        public void Cleanup_RotatesAcrossLargeWorkspaces()
        {
            using var folder = new TemporaryDirectory();
            var paths = Paths(folder.Path);
            var now = DateTime.UtcNow;
            for (var id = 1; id <= 65; id++)
            {
                var directory = Directory.CreateDirectory(paths.Incomplete(id)).FullName;
                Directory.SetLastWriteTimeUtc(directory, now.AddDays(-3));
            }

            using var cleanup = new DirectDownloadCleanup();
            var seen = new HashSet<long>();
            for (var pass = 0; pass < 3; pass++)
            {
                var batch = cleanup.Candidates(paths, now);
                Assert.IsTrue(batch.Count <= 32);
                foreach (var candidate in batch) seen.Add(candidate.OperationId);
            }

            Assert.AreEqual(65, seen.Count);
        }

        [TestMethod]
        public void Cleanup_MissingOperationNeedsLongerGracePeriod()
        {
            var now = DateTime.UtcNow;
            var candidate = new DirectDownloadCleanup.Candidate(9, "/tmp/unused", "9", now.AddDays(-2));
            Assert.IsTrue(DirectDownloadCleanup.CanRemove(candidate, true, false, now));
            Assert.IsFalse(DirectDownloadCleanup.CanRemove(candidate, true, true, now));
            Assert.IsFalse(DirectDownloadCleanup.TryParseName("partial-123.txt", out _));
            Assert.IsFalse(DirectDownloadCleanup.TryParseName("../123", out _));
            Assert.IsFalse(DirectDownloadCleanup.TryParseName("-1", out _));
        }

        // Today's job folders lie below their media type; what Jularr did not name stays.
        [TestMethod]
        public void Cleanup_FindsTheJobFoldersBelowTheirMediaType()
        {
            using var folder = new TemporaryDirectory();
            var paths = Paths(folder.Path);
            var now = DateTime.UtcNow;
            var job = Path.Combine(paths.IncompleteRoot, "movie", "j-101");
            var pending = Path.Combine(paths.CompleteRoot, "tv", "partial-j-102");
            string[] kept =
            [
                Path.Combine(paths.IncompleteRoot, "movie", "103"), Path.Combine(paths.IncompleteRoot, "movie", "my files"),
                Path.Combine(paths.IncompleteRoot, "other", "j-104"), Path.Combine(paths.IncompleteRoot, "j-105")
            ];
            foreach (var path in kept.Append(job).Append(pending))
            {
                Directory.CreateDirectory(path);
                Directory.SetLastWriteTimeUtc(path, now.AddDays(-8));
            }

            using var cleanup = new DirectDownloadCleanup();
            var found = cleanup.Candidates(paths, now);
            CollectionAssert.AreEquivalent(new long[] { 101, 102 }, found.Select(item => item.OperationId).ToArray());
            foreach (var candidate in found)
            {
                Assert.IsTrue(DirectDownloadCleanup.CanRemove(candidate, true, false, now));
                Assert.IsFalse(DirectDownloadCleanup.CanRemove(candidate, true, true, now), "Without its row a job folder is kept.");
                DirectDownloadCleanup.Remove(paths, candidate, now, isMissing: false);
            }
            Assert.IsFalse(Directory.Exists(job));
            Assert.IsFalse(Directory.Exists(pending));
            foreach (var path in kept) Assert.IsTrue(Directory.Exists(path), path);
        }

        // A finished or forgotten download's folder goes; one taken out of the queue may have been ignored with its files, and a running one is never touched.
        [TestMethod]
        public async Task Cleanup_RemovesFinishedJobs_AndKeepsRunningAndTakenOutOnes()
        {
            using var folder = new TemporaryDirectory();
            using var downloads = new TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(folder.Path, settings: new Dictionary<string, string> { ["Storage:LocalPaths:2"] = downloads.Path });
            await ConfigureAsync(host, downloads.Path, DownloadStorageArea.Direct);
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "AcquisitionConnections" ("Id", "Name", "AcquisitionConnectionTypeId", "BaseUrl") VALUES (960, 'Source', 3, 'https://source.example.test');
                INSERT INTO "AcquisitionReleases" ("Id", "ReleaseIdentity", "Title", "AcquisitionReleaseStatusTypeId") SELECT n, 'release-' || n, 'Book ' || n, 1 FROM generate_series(1, 3) AS n;
                INSERT INTO "Operations" ("Id", "OperationTypeId", "OperationStatusTypeId", "AcquisitionReleaseId", "AcquisitionConnectionId", "ErrorKey", "StartedAt", "FinishedAt")
                VALUES (1, 2, 4, 1, 960, 'download_failed', now(), now()), (2, 2, 2, 2, 960, NULL, now(), NULL), (3, 2, 4, 3, 960, 'download_removed', now(), now());
                """);
            var area = Path.Combine(downloads.Path, "Incomplete", ".jularr-" + ((Guid)(await host.ScalarAsync("SELECT \"WorkspaceId\" FROM \"DownloadStorageSettings\" WHERE \"DownloadStorageAreaId\" = 2"))!).ToString("N"), "books");
            // No row is left of download 4 (history cleared or aged out): its folder may still seed or have been kept on purpose.
            string[] jobs = [Path.Combine(area, "j-1"), Path.Combine(area, "j-2"), Path.Combine(area, "j-3"), Path.Combine(area, "j-4")];
            foreach (var job in jobs)
            {
                Directory.CreateDirectory(job);
                Directory.SetLastWriteTimeUtc(job, DateTime.UtcNow.AddDays(-8));
            }

            await using (var scope = host.Services.CreateAsyncScope())
            {
                await scope.ServiceProvider.GetRequiredService<Jularr.Backend.Service.System.Acquisition.V1.ReconcileDirectDownloadFoldersV1>()
                    .ExecuteAsync<Jularr.Backend.Data.Common.UpdateResult>(new Jularr.Backend.Data.System.Acquisition.V1.AcquisitionCycleParametersV1(), default);
            }

            CollectionAssert.AreEqual(new[] { false, true, true, true }, jobs.Select(Directory.Exists).ToArray());
        }

        // Publishing to another filesystem replaces the job's bytes: they count once, and their filesystem needs no room for the copy.
        [TestMethod]
        [DataRow("limit")]
        [DataRow("reserve")]
        public async Task Complete_AcrossFilesystems_CountsTheJobOnce(string bound)
        {
            if (!OperatingSystem.IsLinux() || !Directory.Exists("/dev/shm")) Assert.Inconclusive("Needs a second filesystem.");
            const int size = 8 * 1024 * 1024;
            using var folder = new TemporaryDirectory();
            var incomplete = Directory.CreateDirectory(Path.Combine("/dev/shm", "jularr-test-" + Guid.NewGuid().ToString("N"))).FullName;
            try
            {
                var complete = Directory.CreateDirectory(Path.Combine(folder.Path, "Complete")).FullName;
                var job = Directory.CreateDirectory(Path.Combine(incomplete, "workspace", "1")).FullName;
                File.WriteAllBytes(Path.Combine(job, "book.epub"), new byte[size]);
                // Half the job's size is left above the reserve on the Incomplete filesystem.
                var reserve = bound == "reserve" ? StorageFileSystem.AvailableFreeSpace(incomplete)!.Value - size / 2 : 0;
                long? limit = bound == "limit" ? size + size / 2 : null;
                var paths = new DownloadStoragePaths(new DownloadStorageSettingsData(DownloadStorageArea.Direct, 1, "Incomplete", StorageFileSystem.DownloadFilesystemIdentity(incomplete),
                    1, "Complete", StorageFileSystem.DownloadFilesystemIdentity(complete), reserve, null, limit, 2, 1, Guid.NewGuid()),
                    Path.Combine(incomplete, "workspace"), Path.Combine(complete, "workspace"), new DownloadStorageReservations());

                var target = await paths.CompleteAsync(1, job, null, CancellationToken.None);

                Assert.AreEqual(size, new FileInfo(Path.Combine(target, "book.epub")).Length);
                Assert.IsFalse(File.Exists(Path.Combine(job, "book.epub")), "What is published is no longer held twice.");
                paths.CheckCapacity();
            }
            finally
            {
                Directory.Delete(incomplete, recursive: true);
            }
        }

        [TestMethod]
        public void ParallelJobs_EnforcesConfiguredLimitAndRejectsDuplicateExecution()
        {
            var reservations = new DownloadStorageReservations();
            var workspace = Guid.NewGuid();
            using var first = reservations.TryStart(workspace, 1, 2);
            using var second = reservations.TryStart(workspace, 2, 2);
            Assert.IsNotNull(first);
            Assert.IsNotNull(second);
            Assert.IsNull(reservations.TryStart(workspace, 1, 2));
            Assert.IsNull(reservations.TryStart(workspace, 3, 2));
            first.Dispose();
            using var next = reservations.TryStart(workspace, 3, 2);
            Assert.IsNotNull(next);
            Assert.IsNull(reservations.TryStart(workspace, 4, 1), "Lowering the configured limit must block new starts.");
        }

        [TestMethod]
        public async Task WorkspaceLimit_IncludesConcurrentWritesAndHiddenWorkingFiles()
        {
            using var folder = new TemporaryDirectory();
            var paths = Paths(folder.Path, workspaceLimit: 3_000);
            var first = await paths.PrepareIncompleteAsync(1, CancellationToken.None);
            var second = await paths.PrepareIncompleteAsync(2, CancellationToken.None);
            using (paths.ReserveWrite(1, first, 2_000))
            {
                Assert.Throws<ServiceUnavailableException>(() => paths.ReserveWrite(2, second, 2_000));
            }

            File.WriteAllBytes(Path.Combine(first, ".partial"), new byte[2_000]);
            if (OperatingSystem.IsWindows()) File.SetAttributes(Path.Combine(first, ".partial"), FileAttributes.Hidden);
            Assert.Throws<ServiceUnavailableException>(() => paths.ReserveWrite(2, second, 2_000));
            using var remaining = paths.ReserveWrite(2, second, 1_000);
        }

        [TestMethod]
        public async Task DirectWrite_StopsBeforeExceedingWorkspaceAndPreservesExistingJobs()
        {
            using var folder = new TemporaryDirectory();
            var paths = Paths(folder.Path, workspaceLimit: 100_000);
            var directory = await paths.PrepareIncompleteAsync(1, CancellationToken.None);
            var partial = Path.Combine(directory, "book.part");
            using var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[200_000]) };
            await Assert.ThrowsAsync<ServiceUnavailableException>(() => DirectDownload.SaveAsync(response, partial, null, CancellationToken.None,
                bytes => paths.ReserveWrite(1, directory, bytes)));
            Assert.IsTrue(new FileInfo(partial).Length <= 100_000);
            Assert.IsTrue(new FileInfo(partial).Length > 0);
        }

        [TestMethod]
        public async Task Complete_OnSameFilesystemMovesPayloadWithoutDuplicatingBudget()
        {
            using var folder = new TemporaryDirectory();
            var paths = Paths(folder.Path, jobLimit: 1_000, workspaceLimit: 1_000);
            var directory = await paths.PrepareIncompleteAsync(1, CancellationToken.None);
            File.WriteAllBytes(Path.Combine(directory, "book.epub"), new byte[1_000]);
            var complete = await paths.CompleteAsync(1, directory, null, CancellationToken.None);
            Assert.IsFalse(Directory.Exists(directory));
            Assert.AreEqual(1_000L, new FileInfo(Path.Combine(complete, "book.epub")).Length);
            paths.CheckCapacity();
        }

        [TestMethod]
        public async Task ExpandedPayload_IsIndependentOfDownloadSizeLimitButCountsTowardWorkspace()
        {
            using var folder = new TemporaryDirectory();
            var paths = Paths(folder.Path, jobLimit: 1_000, workspaceLimit: 5_000);
            var incomplete = await paths.PrepareIncompleteAsync(1, CancellationToken.None);
            File.WriteAllBytes(Path.Combine(incomplete, "archive.zip"), new byte[1_000]);
            var output = Directory.CreateDirectory(Path.Combine(incomplete, "output")).FullName;
            File.WriteAllBytes(Path.Combine(output, "book.epub"), new byte[3_000]);
            var complete = await paths.CompleteAsync(1, output, null, CancellationToken.None);
            Assert.AreEqual(3_000L, new FileInfo(Path.Combine(complete, "book.epub")).Length);
            Assert.Throws<ServiceUnavailableException>(() => paths.CheckCapacity(1_001));
        }

        [TestMethod]
        public async Task Extract_StorageViolationStopsAndReapsTheWritingProcess()
        {
            using var folder = new TemporaryDirectory();
            var script = Path.Combine(folder.Path, "x");
            await File.WriteAllTextAsync(script, "import time\nwith open('payload', 'ab', buffering=0) as f:\n while True:\n  f.write(bytes(4096))\n  time.sleep(0.01)\n");
            await File.WriteAllTextAsync(Path.Combine(folder.Path, "l"), "print('Path = payload\\nSize = 4096')\n");      // the listing comes first
            var payload = Path.Combine(folder.Path, "payload");
            var tools = new ArchiveTools { SevenZipPath = Environment.GetEnvironmentVariable("JULARR_TEST_PYTHON") ?? (OperatingSystem.IsWindows() ? "python" : "python3") };
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await Assert.ThrowsAsync<ServiceUnavailableException>(() => tools.ExtractAsync(Path.Combine(folder.Path, "unused"), folder.Path, null, timeout.Token, () =>
            {
                if (File.Exists(payload) && new FileInfo(payload).Length >= 4_096) throw new ServiceUnavailableException("usenet_disk_budget");
            }));
            var stoppedLength = new FileInfo(payload).Length;
            await Task.Delay(100);
            Assert.AreEqual(stoppedLength, new FileInfo(payload).Length);
        }

        internal static async Task ConfigureAsync(Host host, string folder, DownloadStorageArea area, long? maxJobBytes = null)
        {
            Directory.CreateDirectory(Path.Combine(folder, "Incomplete"));
            Directory.CreateDirectory(Path.Combine(folder, "Complete"));
            using var created = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/storage/mounts",
                new SaveStorageMountDataV1("Downloads " + area, StorageProtocolType.Local, null, folder, null, null, null, false, null));
            Assert.AreEqual(HttpStatusCode.OK, created.StatusCode, await created.Content.ReadAsStringAsync());
            var mountId = (await created.Content.ReadFromJsonAsync<CreateStorageMountResultV1>())!.Id;
            using var configured = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/storage/downloads/" + (int)area,
                new SaveDownloadStorageDataV1(mountId, "Incomplete", mountId, "Complete", 0, maxJobBytes, null, 2, 1, true));
            Assert.AreEqual(HttpStatusCode.OK, configured.StatusCode, await configured.Content.ReadAsStringAsync());
        }

        [TestMethod]
        public async Task DirectCleanupStats_IsAvailableToAuthorizedAdminAndStartsEmpty()
        {
            using var folder = new TemporaryDirectory();
            await using var host = await LibraryTests.CreateHostAsync(folder.Path);
            using var response = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/storage/downloads/2/cleanup");
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            var stats = (await response.Content.ReadFromJsonAsync<DirectCleanupStatsV1>())!;
            Assert.AreEqual(0L, stats.Scanned);
            Assert.AreEqual(0L, stats.Deleted);
            Assert.AreEqual(0L, stats.ReclaimedBytes);

            using var wrongArea = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/storage/downloads/1/cleanup");
            Assert.AreEqual(HttpStatusCode.BadRequest, wrongArea.StatusCode);
        }

        [TestMethod]
        public async Task Storage_RequiresExplicitConfirmationAndPersistsSeparateAreas()
        {
            using var folder = new TemporaryDirectory();
            Directory.CreateDirectory(Path.Combine(folder.Path, "Incomplete"));
            Directory.CreateDirectory(Path.Combine(folder.Path, "Complete"));
            await using var host = await LibraryTests.CreateHostAsync(folder.Path);
            using var created = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/storage/mounts",
                new SaveStorageMountDataV1("Downloads", StorageProtocolType.Local, null, folder.Path, null, null, null, false, null));
            Assert.AreEqual(HttpStatusCode.OK, created.StatusCode, await created.Content.ReadAsStringAsync());
            var mountId = (await created.Content.ReadFromJsonAsync<CreateStorageMountResultV1>())!.Id;
            // A native download folder can be created within a configured local mount from the picker.
            using (var createdFolder = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/storage/mounts/" + mountId + "/download-directory",
                new CreateDownloadDirectoryDataV1("", "Picker created")))
            {
                Assert.AreEqual(HttpStatusCode.OK, createdFolder.StatusCode, await createdFolder.Content.ReadAsStringAsync());
                Assert.IsTrue(Directory.Exists(Path.Combine(folder.Path, "Picker created")));
            }
            using (var traversal = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/storage/mounts/" + mountId + "/download-directory",
                new CreateDownloadDirectoryDataV1("", "../outside")))
            {
                Assert.AreEqual(HttpStatusCode.BadRequest, traversal.StatusCode);
                Assert.IsFalse(Directory.Exists(Path.Combine(folder.Path, "..", "outside")));
            }
            const string route = "/api/v1/admin/storage/downloads/1";
            using var empty = await host.SendAsync(HttpMethod.Get, route);
            Assert.AreEqual(HttpStatusCode.OK, empty.StatusCode, await empty.Content.ReadAsStringAsync());
            var initial = (await empty.Content.ReadFromJsonAsync<DownloadStorageSettingsV1>())!;
            Assert.IsFalse(initial.IsConfigured);
            Assert.IsNull(initial.IncompleteStorageMountId);
            Assert.IsNull(initial.FreeSpaceReserveBytes);
            Assert.IsNull(initial.MaxJobBytes);
            Assert.IsNull(initial.MaxWorkspaceBytes);

            using var unconfirmed = await host.SendAsync(HttpMethod.Post, route,
                new SaveDownloadStorageDataV1(mountId, "Incomplete", mountId, "Complete", 0, null, null, 2, initial.Version, false));
            Assert.AreEqual(HttpStatusCode.BadRequest, unconfirmed.StatusCode);
            using var confirmed = await host.SendAsync(HttpMethod.Post, route,
                new SaveDownloadStorageDataV1(mountId, "Incomplete", mountId, "Complete", 0, null, null, 2, initial.Version, true));
            Assert.AreEqual(HttpStatusCode.OK, confirmed.StatusCode, await confirmed.Content.ReadAsStringAsync());
            using var reread = await host.SendAsync(HttpMethod.Get, route);
            var saved = (await reread.Content.ReadFromJsonAsync<DownloadStorageSettingsV1>())!;
            Assert.IsTrue(saved.IsConfigured);
            Assert.AreEqual(mountId, saved.IncompleteStorageMountId);
            Assert.AreEqual("Complete", saved.CompletePath);
            Assert.AreEqual(0L, saved.FreeSpaceReserveBytes);
            Assert.IsFalse(string.IsNullOrEmpty(saved.IncompleteFilesystemIdentity));
            Assert.AreEqual(initial.Version + 1, saved.Version);
            Assert.AreEqual(0, Directory.EnumerateFiles(folder.Path, ".jularr-storage-probe-*", SearchOption.AllDirectories).Count());
            using var mount = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/storage/mounts/" + mountId);
            var connection = (await mount.Content.ReadFromJsonAsync<StorageMountDetailsV1>())!;
            using var removal = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/storage/mounts/" + mountId + "/removal", new RemoveStorageMountDataV1(connection.Version));
            Assert.AreEqual(HttpStatusCode.BadRequest, removal.StatusCode, await removal.Content.ReadAsStringAsync());
            StringAssert.Contains(await removal.Content.ReadAsStringAsync(), "in_use");
            using var direct = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/storage/downloads/2");
            var directSettings = (await direct.Content.ReadFromJsonAsync<DownloadStorageSettingsV1>())!;
            Assert.IsFalse(directSettings.IsConfigured);
            Assert.IsNull(directSettings.IncompleteStorageMountId);

            using var stale = await host.SendAsync(HttpMethod.Post, route,
                new SaveDownloadStorageDataV1(mountId, "Incomplete", mountId, "Complete", 0, null, null, 2, initial.Version, true));
            Assert.AreEqual(HttpStatusCode.BadRequest, stale.StatusCode);
            using var overlap = await host.SendAsync(HttpMethod.Post, route,
                new SaveDownloadStorageDataV1(mountId, "", mountId, "Complete", 0, null, null, 2, saved.Version, true));
            Assert.AreNotEqual(HttpStatusCode.OK, overlap.StatusCode);
        }

        // A running direct download holds the direct area's folders, never the torrent engine's; only the engine's own running jobs do.
        [TestMethod]
        public async Task Storage_TorrentFoldersAreHeldByTheEnginesJobsOnly()
        {
            using var folder = new TemporaryDirectory();
            foreach (var name in new[] { "DirectIncomplete", "DirectComplete", "TorrentIncomplete", "TorrentComplete", "TorrentOther" })
            {
                Directory.CreateDirectory(Path.Combine(folder.Path, name));
            }

            await using var host = await LibraryTests.CreateHostAsync(folder.Path);
            using var created = await host.SendAsync(HttpMethod.Post, "/api/v1/admin/storage/mounts",
                new SaveStorageMountDataV1("Downloads", StorageProtocolType.Local, null, folder.Path, null, null, null, false, null));
            Assert.AreEqual(HttpStatusCode.OK, created.StatusCode, await created.Content.ReadAsStringAsync());
            var mountId = (await created.Content.ReadFromJsonAsync<CreateStorageMountResultV1>())!.Id;
            await host.Fixture.RunSqlAsync("""
                INSERT INTO "AcquisitionConnections" ("Id", "Name", "AcquisitionConnectionTypeId", "BaseUrl") VALUES (902, 'Gutenberg', 3, 'https://gutendex.example.test');
                INSERT INTO "AcquisitionConnections" ("Id", "Name", "AcquisitionConnectionTypeId") VALUES (903, 'Engine', 12);
                INSERT INTO "Works" ("Id", "MediaTypeId", "CanonicalTitle") VALUES (801, 3, 'Queue Book');
                INSERT INTO "WantedItems" ("Id", "WorkId") VALUES (801, 801);
                INSERT INTO "AcquisitionReleases" ("Id", "WantedItemId", "ReleaseIdentity", "Title", "AcquisitionReleaseStatusTypeId") VALUES (1, 801, 'd-1', 'Direct release', 1), (2, 801, 't-1', 'Torrent release', 1);
                INSERT INTO "Operations" ("Id", "OperationTypeId", "OperationStatusTypeId", "AcquisitionReleaseId", "AcquisitionConnectionId") VALUES (1, 2, 2, 1, 902);
                """);

            async Task<HttpResponseMessage> SaveAsync(int area, string incomplete, string complete, int parallel)
            {
                using var current = await host.SendAsync(HttpMethod.Get, "/api/v1/admin/storage/downloads/" + area);
                var version = (await current.Content.ReadFromJsonAsync<DownloadStorageSettingsV1>())!.Version;
                return await host.SendAsync(HttpMethod.Post, "/api/v1/admin/storage/downloads/" + area,
                    new SaveDownloadStorageDataV1(mountId, incomplete, mountId, complete, 0, null, null, parallel, version, true));
            }

            using (var direct = await SaveAsync(2, "DirectIncomplete", "DirectComplete", 2))
            {
                Assert.AreEqual(HttpStatusCode.BadRequest, direct.StatusCode, "The running direct download keeps its area's folders.");
                StringAssert.Contains(await direct.Content.ReadAsStringAsync(), "in_use");
            }

            using (var torrent = await SaveAsync(3, "TorrentIncomplete", "TorrentComplete", 2))
            {
                Assert.AreEqual(HttpStatusCode.OK, torrent.StatusCode, await torrent.Content.ReadAsStringAsync());
            }

            await host.Fixture.RunSqlAsync("""INSERT INTO "Operations" ("Id", "OperationTypeId", "OperationStatusTypeId", "AcquisitionReleaseId", "AcquisitionConnectionId") VALUES (2, 2, 2, 2, 903);""");
            using (var moved = await SaveAsync(3, "TorrentOther", "TorrentComplete", 2))
            {
                Assert.AreEqual(HttpStatusCode.BadRequest, moved.StatusCode, "The engine's own running job keeps its folders.");
                StringAssert.Contains(await moved.Content.ReadAsStringAsync(), "in_use");
            }

            using (var limit = await SaveAsync(3, "TorrentIncomplete", "TorrentComplete", 3))
            {
                Assert.AreEqual(HttpStatusCode.OK, limit.StatusCode, "Other settings change while a job runs.");
            }
        }
    }
}
