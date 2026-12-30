using System.Globalization;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Storage;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Logic.Storage;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Storage;
using Jularr.Integrations.Data.Nas;
using Jularr.Integrations.Data.Storage;
using Jularr.Integrations.Logic.Storage;

namespace Jularr.Backend.Service.Core
{
    internal sealed class DownloadStorage(StorageAccess storage)
    {
        private readonly DownloadStorageReservations _reservations = new();

        public async Task<DownloadStoragePaths> OpenAsync(LogicContext context, DownloadStorageArea area, CancellationToken ct, bool skipCapacityCheck = false)
        {
            var settings = await context.ExecuteBatchAsync((ctx, token) => ctx.ReadDownloadStorageSettingsAsync(area, token), ct);
            if (!DownloadStorageLogic.IsConfigured(settings))
            {
                throw new ServiceUnavailableException("acquisition_download_path_unconfigured");
            }

            var incompleteId = settings.IncompleteStorageMountId!.Value;
            var completeId = settings.CompleteStorageMountId!.Value;
            var (incomplete, complete) = await context.ExecuteBatchAsync(async (ctx, token) =>
                (await ctx.ReadStorageMountAsync(incompleteId, token), await ctx.ReadStorageMountAsync(completeId, token)), ct);
            try
            {
                if (incomplete.IsReadOnly || complete.IsReadOnly || storage.Open(incomplete) is not LocalStorageFiles source || storage.Open(complete) is not LocalStorageFiles destination)
                {
                    throw new ServiceUnavailableException("download_storage_mount_required");
                }

                var sourceRoot = source.ResolveDirectory(settings.IncompletePath!);
                var destinationRoot = destination.ResolveDirectory(settings.CompletePath!);
                DownloadStoragePaths.CompareIdentity(StorageFileSystem.DownloadFilesystemIdentity(sourceRoot), settings.IncompleteFilesystemIdentity);
                DownloadStoragePaths.CompareIdentity(StorageFileSystem.DownloadFilesystemIdentity(destinationRoot), settings.CompleteFilesystemIdentity);

                if (!skipCapacityCheck) foreach (var path in new[] { sourceRoot, destinationRoot })
                {
                    if (StorageFileSystem.AvailableFreeSpace(path) is not { } available || available < settings.FreeSpaceReserveBytes!.Value)
                    {
                        throw new ServiceUnavailableException("download_storage_reserve");
                    }
                }

                var name = ".jularr-" + settings.WorkspaceId.ToString("N");
                var paths = new DownloadStoragePaths(settings, Path.Combine(sourceRoot, name), Path.Combine(destinationRoot, name), _reservations);
                if (!skipCapacityCheck) paths.CheckCapacity();
                return paths;
            }
            catch (Exception exception) when (exception is NasMountException or IOException or UnauthorizedAccessException)
            {
                throw new ServiceUnavailableException("download_storage_unavailable");
            }
        }
    }

    internal sealed class DownloadStorageReservations
    {
        private readonly object _gate = new();
        private readonly Dictionary<(Guid Workspace, long Operation), long> _writes = [];
        private readonly Dictionary<string, long> _volumes = new(StringComparer.Ordinal);
        private readonly Dictionary<Guid, HashSet<long>> _jobs = [];

        public IDisposable? TryStart(Guid workspace, long operation, int maximumParallelJobs)
        {
            lock (_gate)
            {
                if (!_jobs.TryGetValue(workspace, out var active)) _jobs[workspace] = active = [];
                if (active.Contains(operation) || active.Count >= maximumParallelJobs) return null;
                active.Add(operation);
            }

            return new Reservation(() =>
            {
                lock (_gate)
                {
                    var active = _jobs[workspace];
                    active.Remove(operation);
                    if (active.Count == 0) _jobs.Remove(workspace);
                }
            });
        }

        public IDisposable Reserve(Guid workspace, long operation, string volume, long bytes, Action<long, long> check)
        {
            if (bytes < 0) throw new ArgumentOutOfRangeException(nameof(bytes));
            lock (_gate)
            {
                var jobPending = _writes.GetValueOrDefault((workspace, operation));
                var workspacePending = _writes.Where(item => item.Key.Workspace == workspace).Sum(item => item.Value);
                var volumePending = _volumes.GetValueOrDefault(volume);
                check(workspacePending, volumePending);
                if (bytes == 0) return new Reservation(static () => { });
                _writes[(workspace, operation)] = checked(jobPending + bytes);
                _volumes[volume] = checked(volumePending + bytes);
            }

            return new Reservation(() =>
            {
                lock (_gate)
                {
                    var key = (workspace, operation);
                    var jobRemaining = _writes[key] - bytes;
                    if (jobRemaining == 0) _writes.Remove(key); else _writes[key] = jobRemaining;
                    var volumeRemaining = _volumes[volume] - bytes;
                    if (volumeRemaining == 0) _volumes.Remove(volume); else _volumes[volume] = volumeRemaining;
                }
            });
        }

        private sealed class Reservation(Action release) : IDisposable
        {
            private Action? _release = release;
            public void Dispose() => Interlocked.Exchange(ref _release, null)?.Invoke();
        }
    }

    internal sealed class DownloadStoragePaths(DownloadStorageSettingsData settings, string incompleteRoot, string completeRoot, DownloadStorageReservations reservations)
    {
        public DownloadStorageSettingsData Settings { get; } = settings;
        public string IncompleteRoot { get; } = incompleteRoot;
        public string CompleteRoot { get; } = completeRoot;

        public string Incomplete(long operationId, MediaType? mediaType = null, MediaSubtype? subtype = null) =>
            Path.Combine(IncompleteRoot, RelativeJob(IncompleteRoot, operationId, mediaType, subtype));

        public string Complete(long operationId, MediaType? mediaType = null, MediaSubtype? subtype = null) =>
            Path.Combine(CompleteRoot, RelativeJob(CompleteRoot, operationId, mediaType, subtype));

        private static string RelativeJob(string root, long operationId, MediaType? mediaType, MediaSubtype? subtype)
        {
            var legacy = operationId.ToString(CultureInfo.InvariantCulture);
            return mediaType is null || Directory.Exists(Path.Combine(root, legacy))
                ? legacy : DownloadWorkspaceLayout.Relative(operationId, mediaType.Value, subtype);
        }

        private string Pending(long operationId, MediaType? mediaType, MediaSubtype? subtype) =>
            Path.Combine(Path.GetDirectoryName(Complete(operationId, mediaType, subtype))!, "partial-" + DownloadWorkspaceLayout.JobName(operationId));

        public bool IsComplete(long operationId, MediaType? mediaType = null, MediaSubtype? subtype = null) =>
            Directory.Exists(Complete(operationId, mediaType, subtype));
        public IDisposable? TryStartJob(long operationId) => reservations.TryStart(Settings.WorkspaceId, operationId, Settings.MaxParallelJobs);

        // replacedBytes: what the write is a copy of and takes the place of; the workspace limit counts it once.
        public IDisposable ReserveWrite(long operationId, string directory, long bytes, long replacedBytes = 0)
        {
            var volume = StorageFileSystem.DownloadFilesystemIdentity(directory, includeDirectory: false)
                ?? throw new ServiceUnavailableException("download_storage_unavailable");
            return reservations.Reserve(Settings.WorkspaceId, operationId, volume, bytes, (workspacePending, volumePending) =>
            {
                CheckCapacity();
                if (StorageFileSystem.AvailableFreeSpace(directory) is not { } available
                    || bytes > available - Settings.FreeSpaceReserveBytes!.Value - volumePending)
                {
                    throw new ServiceUnavailableException("download_storage_reserve");
                }

                if (Settings.MaxWorkspaceBytes is { } workspaceLimit && bytes > workspaceLimit - UsedBytes(IncompleteRoot) - UsedBytes(CompleteRoot) - workspacePending + replacedBytes)
                {
                    throw new ServiceUnavailableException("download_workspace_limit");
                }
            });
        }

        public async Task<string> PrepareIncompleteAsync(long operationId, CancellationToken ct, MediaType? mediaType = null, MediaSubtype? subtype = null)
        {
            CheckIdentity(IncompleteRoot, Settings.IncompleteFilesystemIdentity);
            await new LocalStorageFiles(Path.GetDirectoryName(IncompleteRoot)!).CreateDirectoryAsync(Path.GetFileName(IncompleteRoot), ct);
            var relative = RelativeJob(IncompleteRoot, operationId, mediaType, subtype);
            await new LocalStorageFiles(IncompleteRoot).CreateDirectoryAsync(relative.Replace(Path.DirectorySeparatorChar, '/'), ct);
            return StorageFileSystem.ResolveDirectory(IncompleteRoot, relative);
        }

        public long MaximumArticleBytes(string articles)
        {
            var maximum = Settings.MaxJobBytes ?? long.MaxValue;
            var current = UsedBytes(articles);
            if (Settings.MaxWorkspaceBytes is { } workspaceLimit)
            {
                maximum = Math.Min(maximum, workspaceLimit - (UsedBytes(IncompleteRoot) + UsedBytes(CompleteRoot) - current));
            }

            return maximum;
        }

        public void CheckCapacity(long additionalBytes = 0)
        {
            foreach (var (root, expected) in new[] { (IncompleteRoot, Settings.IncompleteFilesystemIdentity), (CompleteRoot, Settings.CompleteFilesystemIdentity) })
            {
                var directory = Path.GetDirectoryName(root)!;
                CheckIdentity(root, expected);

                if (StorageFileSystem.AvailableFreeSpace(directory) is not { } available
                    || additionalBytes > available - Settings.FreeSpaceReserveBytes!.Value)
                {
                    throw new ServiceUnavailableException("download_storage_reserve");
                }
            }

            if (Settings.MaxWorkspaceBytes is { } workspaceLimit && additionalBytes > workspaceLimit - UsedBytes(IncompleteRoot) - UsedBytes(CompleteRoot))
            {
                throw new ServiceUnavailableException("download_workspace_limit");
            }
        }

        private static long UsedBytes(string directory)
        {
            if (!Directory.Exists(directory)) return 0;
            var state = new StorageScanState();
            var bytes = StorageFileSystem.EnumerateFiles(directory, null, state, CancellationToken.None, includeHidden: true).Sum(file => file.SizeBytes);
            if (!state.IsComplete) throw new ServiceUnavailableException("download_storage_unavailable");
            return bytes;
        }

        private static void CheckIdentity(string root, string? expected)
        {
            var directory = Path.GetDirectoryName(root)!;
            CompareIdentity(StorageFileSystem.DownloadFilesystemIdentity(directory), expected);
            if (Directory.Exists(root)) StorageFileSystem.ResolveDirectory(directory, Path.GetFileName(root));
        }

        // A folder that cannot be read is unavailable; one on another filesystem than the confirmed one waits for the Owner to confirm it again.
        internal static void CompareIdentity(string? found, string? expected)
        {
            if (found == expected) return;
            throw new ServiceUnavailableException(found is null ? "download_storage_unavailable" : "download_storage_changed");
        }

        public async Task<string> CompleteAsync(long operationId, string source, IReadOnlySet<string>? extensions, CancellationToken ct,
            MediaType? mediaType = null, MediaSubtype? subtype = null)
        {
            CheckCapacity();
            var target = Complete(operationId, mediaType, subtype);
            if (Directory.Exists(target)) return StorageFileSystem.ResolveDirectory(CompleteRoot, Path.GetRelativePath(CompleteRoot, target));
            await new LocalStorageFiles(Path.GetDirectoryName(CompleteRoot)!).CreateDirectoryAsync(Path.GetFileName(CompleteRoot), ct);
            var category = Path.GetRelativePath(CompleteRoot, Path.GetDirectoryName(target)!);
            if (category != ".") await new LocalStorageFiles(CompleteRoot).CreateDirectoryAsync(category, ct);
            var state = new StorageScanState();
            var files = StorageFileSystem.EnumerateFiles(source, extensions, state, ct).ToArray();
            if (!state.IsComplete) throw new ServiceUnavailableException("download_storage_unavailable");
            var bytes = files.Sum(file => file.SizeBytes);
            CheckCapacity();
            var incomplete = Incomplete(operationId, mediaType, subtype);
            source = StorageFileSystem.ResolveDirectory(incomplete, Path.GetRelativePath(incomplete, source));
            var sourceVolume = StorageFileSystem.DownloadFilesystemIdentity(source, includeDirectory: false, includeMountPoint: true);
            if (sourceVolume is not null && sourceVolume == StorageFileSystem.DownloadFilesystemIdentity(CompleteRoot, includeDirectory: false, includeMountPoint: true))
            {
                // Moving on one filesystem needs no second payload copy.
                Directory.Move(source, target);
                return target;
            }

            // Publishing a job directory is atomic on the Complete filesystem.
            var pending = Pending(operationId, mediaType, subtype);
            if (Directory.Exists(pending)) Directory.Delete(StorageFileSystem.ResolveDirectory(CompleteRoot, Path.GetRelativePath(CompleteRoot, pending)), recursive: true);
            // Only the Complete filesystem receives the copy, and in the workspace it replaces the files of Incomplete.
            var root = Path.GetDirectoryName(CompleteRoot)!;
            if (StorageFileSystem.AvailableFreeSpace(root) is not { } available || bytes > available - Settings.FreeSpaceReserveBytes!.Value)
            {
                throw new ServiceUnavailableException("download_storage_reserve");
            }

            Directory.CreateDirectory(pending);
            try
            {
                var destination = new LocalStorageFiles(pending);
                var origin = new LocalStorageFiles(source);
                foreach (var file in files)
                {
                    await StorageFileTransfer.PlaceAsync(origin, file.RelativePath, destination, file.RelativePath, ct, count => ReserveWrite(operationId, pending, count, bytes));
                }

                Directory.Move(pending, target);
            }
            finally
            {
                if (Directory.Exists(pending)) Directory.Delete(pending, recursive: true);
            }

            // Published and verified: as with a move on one filesystem, the copied files leave Incomplete, so they are not held twice.
            foreach (var file in files)
            {
                try
                {
                    File.Delete(Path.Combine(source, file.RelativePath));
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    // It goes with the job's folder after the import.
                }
            }

            return target;
        }

        public void RemoveCompleted(long operationId)
        {
            foreach (var (root, expected) in new[] { (IncompleteRoot, Settings.IncompleteFilesystemIdentity), (CompleteRoot, Settings.CompleteFilesystemIdentity) })
            {
                CheckIdentity(root, expected);
                foreach (var relative in DownloadWorkspaceLayout.ExistingJobCandidates(operationId))
                {
                    if (Directory.Exists(Path.Combine(root, relative))) Directory.Delete(StorageFileSystem.ResolveDirectory(root, relative), recursive: true);
                }
            }
        }
    }
}
