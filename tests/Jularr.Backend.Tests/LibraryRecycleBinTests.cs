using Jularr.Backend.Data.Enums.Library;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Data.Nas;
using Jularr.Integrations.Data.Storage;
using Jularr.Integrations.Logic.Storage;
using Microsoft.Extensions.Logging;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class LibraryRecycleBinTests
    {
        // A file the NAS keeps stays with its reason, in the result and in one warning of the log; the storage's own words go along, the login never.
        [TestMethod]
        [DataRow("denied", FileKeptReason.NoPermission, "storage_access_denied")]
        [DataRow("unreachable", FileKeptReason.Unreachable, "storage_unavailable")]
        [DataRow("locked", FileKeptReason.InUse, "STATUS_SHARING_VIOLATION")]
        [DataRow("readonly", FileKeptReason.ReadOnly, "STATUS_CANNOT_DELETE")]
        [DataRow("other", FileKeptReason.Other, "disk on fire")]
        public async Task Recycle_FileTheStorageKeeps_SaysWhyInResultAndLog(string failure, FileKeptReason expected, string detail)
        {
            var storage = new RefusingStorage(failure switch
            {
                "denied" => new NasMountException(NasMountException.AccessDenied),
                "unreachable" => new NasMountException("storage_unavailable"),
                "locked" => new NasStatusException("STATUS_SHARING_VIOLATION"),
                "readonly" => new NasStatusException("STATUS_CANNOT_DELETE"),
                _ => new IOException("disk on fire")
            });
            var logger = new ListLogger();

            var recycled = await LibraryRecycleBin.RecycleAsync(storage, 1, "Series/Friends/S05E01.mkv", null, "Series/Friends/S05E01.mkv", logger, CancellationToken.None);

            Assert.IsNull(recycled.RelativePath);
            Assert.AreEqual(expected, recycled.KeptReason);
            var warning = logger.Messages.Single();
            Assert.AreEqual(LogLevel.Warning, warning.Level);
            StringAssert.Contains(warning.Text, "Series/Friends/S05E01.mkv");
            StringAssert.Contains(warning.Text, expected.ToString());
            StringAssert.Contains(warning.Text, detail);
        }

        // Refused access on a folder of this host reads as missing rights; a deleted file has no reason and no warning.
        [TestMethod]
        public async Task Recycle_LocalRefusalAndSuccess()
        {
            var logger = new ListLogger();
            var refused = await LibraryRecycleBin.RecycleAsync(new RefusingStorage(new UnauthorizedAccessException("Access to the path is denied.")), 1, "a.mkv", null, "a.mkv", logger,
                CancellationToken.None);
            Assert.AreEqual(FileKeptReason.NoPermission, refused.KeptReason);
            StringAssert.Contains(logger.Messages.Single().Text, "Access to the path is denied.");

            var deleted = await LibraryRecycleBin.RecycleAsync(new RefusingStorage(null), 1, "a.mkv", null, "a.mkv", logger, CancellationToken.None);
            Assert.AreEqual("", deleted.RelativePath);
            Assert.IsNull(deleted.KeptReason);
            Assert.AreEqual(1, logger.Messages.Count);
        }

        // Several files that stay name the most frequent reason.
        [TestMethod]
        public void MostFrequent_NamesTheCommonestReason()
        {
            Assert.IsNull(LibraryReplacements.FilesDeleted.MostFrequent([]));
            Assert.AreEqual(FileKeptReason.NoPermission,
                LibraryReplacements.FilesDeleted.MostFrequent([FileKeptReason.Unreachable, FileKeptReason.NoPermission, FileKeptReason.NoPermission]));
        }

        // A storage whose deletion fails with the given error, or succeeds without one.
        private sealed class RefusingStorage(Exception? failure) : StorageFiles
        {
            protected override Task DeleteFileCoreAsync(string path, CancellationToken ct) => failure is null ? Task.CompletedTask : Task.FromException(failure);

            protected override Task<StorageEntry?> GetCoreAsync(string path, CancellationToken ct) => throw new NotSupportedException();
            protected override Task<IReadOnlyList<StorageEntry>> ListCoreAsync(string directory, CancellationToken ct) => throw new NotSupportedException();
            protected override Task<Stream> OpenReadCoreAsync(string path, CancellationToken ct) => throw new NotSupportedException();
            protected override Task<Stream?> CreateCoreAsync(string path, CancellationToken ct) => throw new NotSupportedException();
            protected override Task<bool> MoveCoreAsync(string source, string target, CancellationToken ct) => throw new NotSupportedException();
            protected override Task<bool> DeleteDirectoryCoreAsync(string path, CancellationToken ct) => throw new NotSupportedException();
            protected override Task CreateDirectoryCoreAsync(string path, CancellationToken ct) => throw new NotSupportedException();
            protected override Task<StorageProbe> ProbeCoreAsync(CancellationToken ct) => throw new NotSupportedException();
        }

        private sealed class ListLogger : ILogger
        {
            public List<(LogLevel Level, string Text)> Messages { get; } = [];

            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
                Messages.Add((logLevel, formatter(state, exception)));
        }
    }
}
