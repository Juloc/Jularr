using Jularr.Backend.Data.Enums.Library;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.System.Acquisition.V1;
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

        // A copy to another connection that breaks off or is cancelled leaves nothing behind, and the original stays.
        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public async Task Recycle_CopyThatEndsEarly_LeavesNoCutOffFile(bool cancelled)
        {
            using var folders = new LibraryTests.TemporaryDirectory();
            var (library, bin) = TwoFolders(folders.Path);
            using var cancel = new CancellationTokenSource();
            var broken = new BreakingStorage(bin, () =>
            {
                if (!cancelled) return new IOException("disk full");
                cancel.Cancel();
                return new OperationCanceledException(cancel.Token);
            });

            var recycle = LibraryRecycleBin.RecycleAsync(library, 1, "Show/E1.mkv", new RecycleFolder(broken, 2, "Bin"), "Show/E1.mkv", new ListLogger(), cancel.Token);
            if (cancelled)
            {
                await Assert.ThrowsAsync<OperationCanceledException>(() => recycle);
            }
            else
            {
                Assert.IsNull((await recycle).RelativePath);
            }

            Assert.AreEqual(0, Directory.EnumerateFiles(Path.Combine(folders.Path, "bin"), "*", SearchOption.AllDirectories).Count(), "A cut-off file stayed.");
            Assert.AreEqual(3 * 1024 * 1024, new FileInfo(Path.Combine(folders.Path, "library", "Show", "E1.mkv")).Length);
        }

        // A complete copy arrives under its own name and only then the original goes.
        [TestMethod]
        public async Task Recycle_ToAnotherConnection_MovesTheWholeFile()
        {
            using var folders = new LibraryTests.TemporaryDirectory();
            var (library, bin) = TwoFolders(folders.Path);

            var recycled = await LibraryRecycleBin.RecycleAsync(library, 1, "Show/E1.mkv", new RecycleFolder(bin, 2, "Bin"), "Show/E1.mkv", new ListLogger(), CancellationToken.None);

            Assert.AreEqual("Show/E1.mkv", recycled.RelativePath);
            Assert.AreEqual(3 * 1024 * 1024, new FileInfo(Path.Combine(folders.Path, "bin", "Bin", "Show", "E1.mkv")).Length);
            Assert.AreEqual(1, Directory.EnumerateFiles(Path.Combine(folders.Path, "bin"), "*", SearchOption.AllDirectories).Count());
            Assert.IsFalse(File.Exists(Path.Combine(folders.Path, "library", "Show", "E1.mkv")));
        }

        // What cannot leave the recycle bin waits and the log says why; a file counts as gone only while its recycle folder is there.
        [TestMethod]
        public async Task Delete_FromTheBin_SaysWhatWaitsAndWhy()
        {
            using var folders = new LibraryTests.TemporaryDirectory();
            var (library, _) = TwoFolders(folders.Path);
            var logger = new ListLogger();

            // A dropped mount leaves no recycle folder: nothing is forgotten.
            Assert.IsFalse(await LibraryRecycleBin.DeleteAsync(library, ".jularr-recycle", "Show/E1.mkv", logger, CancellationToken.None));
            var warning = logger.Messages.Single();
            Assert.AreEqual(LogLevel.Warning, warning.Level);
            StringAssert.Contains(warning.Text, FileKeptReason.Unreachable.ToString());

            Assert.IsTrue(await LibraryRecycleBin.DeleteAsync(library, "Show", "gone-already.mkv", logger, CancellationToken.None));
            Assert.IsTrue(await LibraryRecycleBin.DeleteAsync(library, "Show", "E1.mkv", logger, CancellationToken.None));
            Assert.IsFalse(File.Exists(Path.Combine(folders.Path, "library", "Show", "E1.mkv")));
            Assert.AreEqual(1, logger.Messages.Count);
        }

        // Taking an import back goes on after a file that cannot be removed and names it in the log.
        [TestMethod]
        public async Task ImportTakenBack_GoesOnAfterAFileThatStays()
        {
            using var folders = new LibraryTests.TemporaryDirectory();
            var (library, _) = TwoFolders(folders.Path);
            var logger = new ListLogger();

            await DownloadImport.RollbackAsync(library, "", [new DownloadImport.ImportedFile("Show/missing.mkv", 1, DateTime.UtcNow, null, null), new DownloadImport.ImportedFile("Show/E1.mkv", 1, DateTime.UtcNow, null, null)], logger);

            Assert.IsFalse(File.Exists(Path.Combine(folders.Path, "library", "Show", "E1.mkv")), "The second file was not tried.");
            StringAssert.Contains(logger.Messages.Single().Text, "Show/missing.mkv");
        }

        private static (LocalStorageFiles Library, LocalStorageFiles Bin) TwoFolders(string root)
        {
            Directory.CreateDirectory(Path.Combine(root, "library", "Show"));
            Directory.CreateDirectory(Path.Combine(root, "bin"));
            File.WriteAllBytes(Path.Combine(root, "library", "Show", "E1.mkv"), new byte[3 * 1024 * 1024]);
            return (new LocalStorageFiles(Path.Combine(root, "library")), new LocalStorageFiles(Path.Combine(root, "bin")));
        }

        // A folder whose written files fail after their first block.
        private sealed class BreakingStorage(StorageFiles inner, Func<Exception> failure) : StorageFiles
        {
            protected override async Task<Stream?> CreateCoreAsync(string path, CancellationToken ct) => await inner.CreateAsync(path, ct) is { } stream ? new BreakingStream(stream, failure) : null;
            protected override Task<StorageEntry?> GetCoreAsync(string path, CancellationToken ct) => inner.GetAsync(path, ct);
            protected override Task<IReadOnlyList<StorageEntry>> ListCoreAsync(string directory, CancellationToken ct) => inner.ListAsync(directory, ct);
            protected override Task<Stream> OpenReadCoreAsync(string path, CancellationToken ct) => inner.OpenReadAsync(path, ct);
            protected override Task<bool> MoveCoreAsync(string source, string target, CancellationToken ct) => inner.MoveAsync(source, target, ct);
            protected override Task DeleteFileCoreAsync(string path, CancellationToken ct) => inner.DeleteFileAsync(path, ct);
            protected override Task<bool> DeleteDirectoryCoreAsync(string path, CancellationToken ct) => inner.DeleteDirectoryAsync(path, ct);
            protected override Task CreateDirectoryCoreAsync(string path, CancellationToken ct) => inner.CreateDirectoryAsync(path, ct);
            protected override Task<StorageProbe> ProbeCoreAsync(CancellationToken ct) => inner.ProbeAsync(ct);
        }

        private sealed class BreakingStream(Stream inner, Func<Exception> failure) : Stream
        {
            private bool _written;

            public override bool CanRead => false;
            public override bool CanSeek => false;
            public override bool CanWrite => true;
            public override long Length => inner.Length;
            public override long Position { get => inner.Position; set => throw new NotSupportedException(); }
            public override void Flush() => inner.Flush();
            public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);
            public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

            public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
            {
                if (_written) throw failure();
                _written = true;
                await inner.WriteAsync(buffer, cancellationToken);
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing) inner.Dispose();
                base.Dispose(disposing);
            }

            public override ValueTask DisposeAsync() => inner.DisposeAsync();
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
