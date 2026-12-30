using System.Net;
using System.Net.Http.Json;
using Jularr.Backend.Data.Admin.Library.V1;
using Jularr.Backend.Data.Enums.Library;
using Jularr.Backend.Data.Enums.Media;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static Jularr.Backend.Tests.LibraryTests;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;

namespace Jularr.Backend.Tests
{
    // Deleting never loses track of a file: what left the storage is recorded, what may still be there keeps its row.
    [TestClass]
    public sealed class DeletionKeepsTrackTests
    {
        private const string Deletion = "/api/v1/admin/library/files/deletion";

        // A request that is cancelled stops between two files: what already went is recorded.
        [TestMethod]
        public async Task CancelledDeletion_RecordsWhatAlreadyWent()
        {
            if (OperatingSystem.IsWindows()) return;
            using var storage = new TemporaryDirectory();
            using var cancel = new CancellationTokenSource();
            await using var host = await CreateHostAsync(storage.Path, services: services => services.AddSingleton<ILoggerProvider>(new CancelOnKept(cancel)));
            var (root, ids) = await CreateFilesAsync(host, storage.Path, "One/a.mkv", "Two/b.mkv", "Three/c.mkv");
            var locked = Path.Combine(root, "Two");
            File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            try
            {
                await Assert.ThrowsAsync<OperationCanceledException>(() => host.SendAsync(HttpMethod.Post, Deletion, new DeleteLibraryFilesDataV1(ids), ct: cancel.Token));
            }
            finally
            {
                File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }

            Assert.IsFalse(File.Exists(Path.Combine(root, "One", "a.mkv")));
            Assert.IsTrue(File.Exists(Path.Combine(root, "Three", "c.mkv")));
            CollectionAssert.AreEqual(ids[1..], (long[])(await host.ScalarAsync("SELECT array_agg(\"Id\" ORDER BY \"Id\") FROM \"StoredFiles\""))!, "A file that is gone is still listed.");
        }

        // A file removed outside Jularr counts as gone; a storage that does not answer, or whose folder turned empty, keeps the row.
        [TestMethod]
        public async Task DeletingAFileThatIsAlreadyGone_ForgetsIt_OnlyWhenTheStorageAnswers()
        {
            using var storage = new TemporaryDirectory();
            await using var host = await CreateHostAsync(storage.Path);
            var (root, ids) = await CreateFilesAsync(host, storage.Path, "One/a.mkv", "Two/b.mkv");

            File.Delete(Path.Combine(root, "One", "a.mkv"));
            Assert.AreEqual((1, 0), await DeleteAsync(host, ids[0]));
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"StoredFiles\""));

            // As a dropped mount leaves it: the library folder is there and empty.
            var aside = root + "-aside";
            Directory.Move(root, aside);
            Directory.CreateDirectory(root);
            Assert.AreEqual((0, 1), await DeleteAsync(host, ids[1]));

            Directory.Delete(root);
            Assert.AreEqual((0, 1), await DeleteAsync(host, ids[1]));
            Assert.AreEqual(1L, await host.ScalarAsync("SELECT count(*) FROM \"StoredFiles\""));
        }

        private static async Task<(int Deleted, int Kept)> DeleteAsync(Host host, long id)
        {
            using var response = await host.SendAsync(HttpMethod.Post, Deletion, new DeleteLibraryFilesDataV1([id]));
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            var result = (await response.Content.ReadFromJsonAsync<DeleteLibraryFilesResultV1>())!;
            return (result.DeletedCount, result.KeptCount);
        }

        // A writable movie library holding these files, on disk and listed in this order.
        private static async Task<(string Root, long[] Ids)> CreateFilesAsync(Host host, string storage, params string[] paths)
        {
            var mountId = await CreateMountAsync(host);
            await host.Fixture.RunSqlAsync("UPDATE \"StorageMounts\" SET \"IsReadOnly\" = FALSE");
            var root = Path.Combine(storage, mountId.ToString(System.Globalization.CultureInfo.InvariantCulture), "Movies");
            Directory.CreateDirectory(root);
            await CreateRootAsync(host, mountId, "Movies", MediaType.Movie);
            foreach (var path in paths)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(root, path))!);
                File.WriteAllBytes(Path.Combine(root, path), new byte[10]);
                await host.Fixture.RunSqlAsync($"""
                    INSERT INTO "StoredFiles" ("LibraryRootId", "RelativePath", "SizeBytes", "ModifiedAt", "LastSeenAt")
                    SELECT "Id", '{path}', 10, now(), now() FROM "LibraryRoots" WHERE "RelativePath" = 'Movies';
                    """);
            }

            return (root, (long[])(await host.ScalarAsync("SELECT array_agg(\"Id\" ORDER BY \"Id\") FROM \"StoredFiles\""))!);
        }

        // Cancels the request at the moment a file is reported as staying.
        private sealed class CancelOnKept(CancellationTokenSource cancel) : ILoggerProvider, ILogger
        {
            public ILogger CreateLogger(string categoryName) => this;

            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                if (formatter(state, exception).Contains(" stays; ", StringComparison.Ordinal)) cancel.Cancel();
            }

            public void Dispose()
            {
            }
        }
    }
}
