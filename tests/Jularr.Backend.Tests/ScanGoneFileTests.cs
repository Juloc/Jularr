using Jularr.Backend.Service.System.Operation.V1;
using Jularr.Integrations.Data.Nas;
using Jularr.Integrations.Data.Storage;
using Jularr.Integrations.Logic.Storage;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class ScanGoneFileTests
    {
        [TestMethod]
        public async Task FilesRemovedSinceTheyWereListed_AreGone_OthersStay()
        {
            using var root = new LibraryTests.TemporaryDirectory();
            Directory.CreateDirectory(Path.Combine(root.Path, "films", "Kept"));
            await File.WriteAllTextAsync(Path.Combine(root.Path, "films", "Kept", "a.mkv"), "a");
            var storage = new LocalStorageFiles(root.Path);

            var gone = await ExecuteLibraryScanV1.FindGoneFilesAsync(storage, "films", ["Kept/a.mkv", "Kept/b.mkv", "Removed/c.mkv"], CancellationToken.None);

            CollectionAssert.AreEquivalent(new[] { "Kept/b.mkv", "Removed/c.mkv" }, gone.ToArray());
        }

        [TestMethod]
        public async Task StorageThatFails_KeepsItsFiles_AndNothingIsAskedWithoutPaths()
        {
            var storage = new FailingStorage();

            var none = await ExecuteLibraryScanV1.FindGoneFilesAsync(storage, "films", [], CancellationToken.None);
            Assert.AreEqual(0, storage.Calls);
            var gone = await ExecuteLibraryScanV1.FindGoneFilesAsync(storage, "films", ["a.mkv", "b.mkv"], CancellationToken.None);

            Assert.AreEqual(0, none.Count + gone.Count);
        }

        private sealed class FailingStorage : StorageFiles
        {
            public int Calls { get; private set; }

            private Exception Fail()
            {
                Calls++;
                return new NasMountException("storage_unavailable");
            }

            protected override Task<StorageEntry?> GetCoreAsync(string path, CancellationToken ct) => throw Fail();
            protected override Task<IReadOnlyList<StorageEntry>> ListCoreAsync(string directory, CancellationToken ct) => throw Fail();
            protected override Task<Stream> OpenReadCoreAsync(string path, CancellationToken ct) => throw Fail();
            protected override Task<Stream?> CreateCoreAsync(string path, CancellationToken ct) => throw Fail();
            protected override Task<bool> MoveCoreAsync(string source, string target, CancellationToken ct) => throw Fail();
            protected override Task DeleteFileCoreAsync(string path, CancellationToken ct) => throw Fail();
            protected override Task<bool> DeleteDirectoryCoreAsync(string path, CancellationToken ct) => throw Fail();
            protected override Task CreateDirectoryCoreAsync(string path, CancellationToken ct) => throw Fail();
            protected override Task<StorageProbe> ProbeCoreAsync(CancellationToken ct) => throw Fail();
        }
    }
}
