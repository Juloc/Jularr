using Jularr.Integrations.Data.Nas;
using Jularr.Integrations.Data.Storage;

namespace Jularr.Integrations.Logic.Storage
{
    // A connection that is a folder on this host: a local path or a Docker volume. Links below it are never followed.
    // A dropped NAS mount on the host leaves its empty folder behind: another filesystem than the one confirmed, or no files where the library
    // knows some, counts as not mounted, so nothing scans or writes onto the host disk.
    internal sealed class LocalStorageFiles(string root, string? confirmedIdentity = null, bool holdsFiles = false) : StorageFiles
    {
        public const string NotMounted = "storage_not_mounted";
        public const string MountChanged = "storage_mount_changed";

        private static readonly EnumerationOptions Options = new()
        {
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint,
            IgnoreInaccessible = true,
            RecurseSubdirectories = false,
            ReturnSpecialDirectories = false
        };

        private readonly string _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));

        // The host path of an existing file, for tools that read files themselves.
        public string ResolveFile(string path)
        {
            var full = Full(path);
            if (!File.Exists(full) || !IsInside(full))
            {
                throw new NasMountException("storage_unavailable");
            }

            return full;
        }

        // The host path of an existing folder.
        public string ResolveDirectory(string path)
        {
            var full = Full(path);
            if (!Directory.Exists(full) || !IsInside(full))
            {
                throw new NasMountException("storage_unavailable");
            }

            return full;
        }

        protected override Task<StorageEntry?> GetCoreAsync(string path, CancellationToken ct) => Run(() =>
        {
            var full = Full(path);
            FileSystemInfo info = Directory.Exists(full) ? new DirectoryInfo(full) : new FileInfo(full);
            if (!info.Exists)
            {
                RequireRoot();
                return null;
            }

            return IsInside(full) ? Entry(info) : null;
        }, ct);

        // Asks for the attributes: unlike Exists it tells a missing file from a folder that may not be read.
        protected override Task<bool> IsAbsentCoreAsync(string path, CancellationToken ct) => Run(() =>
        {
            try
            {
                File.GetAttributes(Full(path));
                return false;
            }
            catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
            {
                RequireRoot();
                return true;
            }
        }, ct);

        protected override Task<IReadOnlyList<StorageEntry>> ListCoreAsync(string directory, CancellationToken ct) => Run<IReadOnlyList<StorageEntry>>(() =>
        {
            var full = ResolveDirectory(directory);
            return new DirectoryInfo(full).GetFileSystemInfos("*", Options).Select(Entry).ToArray();
        }, ct);

        protected override Task<Stream> OpenReadCoreAsync(string path, CancellationToken ct) => Run<Stream>(() =>
            new FileStream(ResolveFile(path), FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous), ct);

        protected override Task<Stream?> CreateCoreAsync(string path, CancellationToken ct) => Run<Stream?>(() =>
        {
            var full = Prepare(path);
            try
            {
                return new FileStream(full, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous);
            }
            catch (IOException) when (File.Exists(full) || Directory.Exists(full))
            {
                return null;
            }
        }, ct);

        protected override Task<bool> MoveCoreAsync(string source, string target, CancellationToken ct) => Run(() =>
        {
            var from = Full(source);
            if (!IsInside(from) || !File.Exists(from) && !Directory.Exists(from))
            {
                throw new NasMountException("storage_unavailable");
            }

            var to = Prepare(target);
            if (File.Exists(to) || Directory.Exists(to))
            {
                return false;
            }

            try
            {
                if (Directory.Exists(from)) Directory.Move(from, to);
                else File.Move(from, to, false);
                return true;
            }
            catch (IOException) when (File.Exists(to) || Directory.Exists(to))
            {
                return false;
            }
        }, ct);

        protected override Task DeleteFileCoreAsync(string path, CancellationToken ct) => Run(() => File.Delete(ResolveFile(path)), ct);

        protected override Task<bool> DeleteDirectoryCoreAsync(string path, CancellationToken ct) => Run(() =>
        {
            var full = Full(path);
            if (!Directory.Exists(full))
            {
                return true;
            }

            if (!IsInside(full) || Directory.EnumerateFileSystemEntries(full).Any())
            {
                return false;
            }

            Directory.Delete(full);
            return true;
        }, ct);

        protected override Task CreateDirectoryCoreAsync(string path, CancellationToken ct) => Run(() =>
        {
            RequireMounted();
            var full = Full(path);
            Directory.CreateDirectory(full);
            if (!IsInside(full)) throw new NasMountException("storage_unavailable");
        }, ct);

        // A hanging mount keeps its thread until it answers; the caller stops waiting after five seconds.
        protected override Task<StorageProbe> ProbeCoreAsync(CancellationToken ct) => Run(Probe, ct);

        private StorageProbe Probe()
        {
            try
            {
                if (!Directory.Exists(_root))
                {
                    return new StorageProbe(false, "storage_unavailable", null, null);
                }

                // One entry proves an answer.
                bool empty;
                using (var entries = Directory.EnumerateFileSystemEntries(_root).GetEnumerator())
                {
                    empty = !entries.MoveNext();
                }

                var identity = Identity();
                if (MountProblem(identity, empty) is { } problem)
                {
                    return new StorageProbe(false, problem, null, null);
                }

                // Only a folder with files confirms its filesystem.
                identity = empty ? null : identity;

                // Windows reports drive roots only.
                try
                {
                    var drive = new DriveInfo(OperatingSystem.IsWindows() ? Path.GetPathRoot(_root)! : _root);
                    return drive.IsReady ? new StorageProbe(true, null, drive.AvailableFreeSpace, drive.TotalSize, identity) : new StorageProbe(true, null, null, null, identity);
                }
                catch (ArgumentException)
                {
                    return new StorageProbe(true, null, null, null, identity);
                }
            }
            catch (UnauthorizedAccessException)
            {
                return new StorageProbe(false, "permission_denied", null, null);
            }
            catch (IOException)
            {
                return new StorageProbe(false, "storage_unavailable", null, null);
            }
        }

        // A blocking call runs on the connection's own threads when StorageAccess opened it, so a hanging mount never holds the thread pool's.
        private Task<T> Run<T>(Func<T> call, CancellationToken ct) =>
            Gate is { } gate ? Task.Factory.StartNew(call, ct, TaskCreationOptions.DenyChildAttach, gate.Threads) : Task.Run(call, ct);

        private Task Run(Action call, CancellationToken ct) =>
            Gate is { } gate ? Task.Factory.StartNew(call, ct, TaskCreationOptions.DenyChildAttach, gate.Threads) : Task.Run(call, ct);

        private string Full(string path)
        {
            var relative = StoragePath.Check(path);
            return relative.Length == 0 ? _root : Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));
        }

        // Every existing step from the root down is a real folder or file, never a link.
        private bool IsInside(string full)
        {
            FileSystemInfo current = Directory.Exists(full) ? new DirectoryInfo(full) : new FileInfo(full);
            while (current.FullName.Length > _root.Length)
            {
                if (current.Exists && current.LinkTarget is not null)
                {
                    return false;
                }

                current = current is FileInfo file ? file.Directory! : ((DirectoryInfo)current).Parent!;
            }

            return current.FullName == _root;
        }

        // The parent folders exist below an existing root.
        private string Prepare(string path)
        {
            RequireMounted();
            var full = Full(path);
            var parent = Path.GetDirectoryName(full)!;
            Directory.CreateDirectory(parent);
            if (!IsInside(parent)) throw new NasMountException("storage_unavailable");
            return full;
        }

        private void RequireRoot()
        {
            if (!Directory.Exists(_root)) throw new NasMountException("storage_unavailable");
        }

        // Writes never land on the host disk below a dropped mount.
        private void RequireMounted()
        {
            RequireRoot();
            if (confirmedIdentity is null && !holdsFiles) return;
            var empty = holdsFiles && !Directory.EnumerateFileSystemEntries(_root).Any();
            if (MountProblem(confirmedIdentity is null ? null : Identity(), empty) is { } problem) throw new NasMountException(problem);
        }

        private string? MountProblem(string? identity, bool empty) =>
            confirmedIdentity is not null && identity != confirmedIdentity ? MountChanged : empty && holdsFiles ? NotMounted : null;

        private string? Identity()
        {
            try
            {
                return StorageFileSystem.DownloadFilesystemIdentity(_root);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        private static StorageEntry Entry(FileSystemInfo info) =>
            new(info.Name, info is DirectoryInfo, info is FileInfo file ? file.Length : 0, info.LastWriteTimeUtc);
    }
}
