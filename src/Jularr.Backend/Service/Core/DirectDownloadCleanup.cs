using System.Globalization;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Logic.Storage;
using Jularr.Integrations.Logic.Storage;

namespace Jularr.Backend.Service.Core
{
    // Only operation-shaped folders below the configured, UUID-scoped download workspace
    // may ever be cleaned. Scans rotate instead of inspecting the same first 32 entries forever.
    internal sealed class DirectDownloadCleanup : IDisposable
    {
        private const int MaximumPerRoot = 32;
        private static readonly TimeSpan TerminalGrace = TimeSpan.FromDays(1);
        private static readonly TimeSpan MissingGrace = TimeSpan.FromDays(7);
        private long _scanned;
        private long _deleted;
        private long _skipped;
        private long _errors;
        private long _reclaimedBytes;
        private readonly object _cursorGate = new();
        private readonly Dictionary<string, IEnumerator<string>> _cursors = new(StringComparer.Ordinal);

        internal sealed record Candidate(long OperationId, string Root, string Name, DateTime ModifiedAt);

        public (long Scanned, long Deleted, long Skipped, long Errors, long ReclaimedBytes) Stats =>
            (Interlocked.Read(ref _scanned), Interlocked.Read(ref _deleted), Interlocked.Read(ref _skipped),
                Interlocked.Read(ref _errors), Interlocked.Read(ref _reclaimedBytes));

        public void Report(int scanned, int deleted, int skipped, int errors, long reclaimedBytes)
        {
            Interlocked.Add(ref _scanned, scanned);
            Interlocked.Add(ref _deleted, deleted);
            Interlocked.Add(ref _skipped, skipped);
            Interlocked.Add(ref _errors, errors);
            Interlocked.Add(ref _reclaimedBytes, reclaimedBytes);
        }

        public IReadOnlyList<Candidate> Candidates(DownloadStoragePaths paths, DateTime now)
        {
            // Keep lazy directory enumerators, not an unbounded array of folder names.
            // Each maintenance pass reads at most 32 entries per workspace root and per media folder below it.
            lock (_cursorGate)
            {
                // Jobs lie below their media type; older ones directly in the workspace root.
                var folders = new[] { paths.IncompleteRoot, paths.CompleteRoot }
                    .SelectMany(root => DownloadWorkspaceLayout.Categories.Prepend("")
                        .Select(category => (Root: root, Category: category, Folder: Path.Combine(root, category))))
                    .ToArray();
                foreach (var obsolete in _cursors.Keys.Except(folders.Select(item => item.Folder), StringComparer.Ordinal).ToArray())
                    Reset(obsolete);

                var found = new List<Candidate>();
                foreach (var (root, category, folder) in folders)
                {
                    var container = new DirectoryInfo(folder);
                    if (!container.Exists || (container.Attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        Reset(folder);
                        continue;
                    }

                    if (!_cursors.TryGetValue(folder, out var cursor))
                    {
                        cursor = Directory.EnumerateDirectories(folder).GetEnumerator();
                        _cursors[folder] = cursor;
                    }

                    try
                    {
                        for (var inspected = 0; inspected < MaximumPerRoot; inspected++)
                        {
                            if (!cursor.MoveNext())
                            {
                                Reset(folder);
                                break;
                            }

                            var path = cursor.Current;
                            var name = Path.Combine(category, Path.GetFileName(path));
                            if (!TryParseName(name, out var operationId)) continue;
                            var entry = new DirectoryInfo(path);
                            if (!entry.Exists || (entry.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                            if (entry.LastWriteTimeUtc > now - TerminalGrace) continue;
                            found.Add(new Candidate(operationId, root, name, entry.LastWriteTimeUtc));
                        }
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                    {
                        Reset(folder);
                        throw;
                    }
                }

                return found;
            }
        }

        private void Reset(string root)
        {
            if (_cursors.Remove(root, out var cursor)) cursor.Dispose();
        }

        public void Dispose()
        {
            lock (_cursorGate)
            {
                foreach (var root in _cursors.Keys.ToArray()) Reset(root);
            }
        }

        // Only the names Jularr gives: "j-<id>" below a media folder, "<id>" from older versions and the half-published "partial-" copy of either. Anything else stays.
        public static bool TryParseName(string name, out long operationId)
        {
            operationId = 0;
            var parts = name.Split(Path.DirectorySeparatorChar);
            if (parts.Length > 2 || parts.Length == 2 && !DownloadWorkspaceLayout.Categories.Contains(parts[0], StringComparer.Ordinal)) return false;
            var id = parts[^1];
            var isPartial = id.StartsWith("partial-", StringComparison.Ordinal);
            if (isPartial) id = id[8..];
            var isNamed = id.StartsWith("j-", StringComparison.Ordinal);
            if (isNamed) id = id[2..];
            // At the root a job is named by its number alone; below a media folder only by "j-".
            if (parts.Length == 2 ? !isNamed : isNamed && !isPartial) return false;
            return id.Length > 0 && id.Length <= 19 && id.All(char.IsAsciiDigit)
                && long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out operationId) && operationId > 0;
        }

        // A "j-" folder goes only while its row says it is finished: rows also leave with the history, and the folder may then still seed or be kept on purpose.
        // Only the old layout, a bare number, is taken as forgotten without its row.
        public static bool CanRemove(Candidate candidate, bool isFinished, bool isMissing, DateTime now) =>
            isFinished && !(isMissing && Path.GetFileName(candidate.Name).Contains("j-", StringComparison.Ordinal)) && now - candidate.ModifiedAt >= (isMissing ? MissingGrace : TerminalGrace);

        public static long Remove(DownloadStoragePaths paths, Candidate candidate, DateTime now, bool isMissing)
        {
            var root = candidate.Root;
            var expected = root == paths.IncompleteRoot ? paths.Settings.IncompleteFilesystemIdentity
                : root == paths.CompleteRoot ? paths.Settings.CompleteFilesystemIdentity : null;
            if (expected is null || !TryParseName(candidate.Name, out _))
                throw new InvalidDataException("The directory is outside the direct download workspace.");

            // Verify mount identity and symlink safety again immediately before deletion.
            var mount = Path.GetDirectoryName(root)!;
            if (StorageFileSystem.DownloadFilesystemIdentity(mount) != expected)
                throw new ServiceUnavailableException("download_storage_unavailable");
            var safeRoot = StorageFileSystem.ResolveDirectory(mount, Path.GetFileName(root));
            var directory = StorageFileSystem.ResolveDirectory(safeRoot, candidate.Name);
            if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Symbolic links are never cleaned.");

            // Do not erase freshly written nested files just because the directory timestamp is old.
            // Inspect at most 10,000 entries in this candidate and fail closed on links or oversized trees.
            var grace = isMissing ? MissingGrace : TerminalGrace;
            var deadline = now - grace;
            var remaining = new Stack<string>();
            remaining.Push(directory);
            var entries = 0;
            long bytes = 0;
            while (remaining.TryPop(out var current))
            {
                foreach (var item in Directory.EnumerateFileSystemEntries(current))
                {
                    if (++entries > 10_000) throw new InvalidDataException("The orphaned folder is too large for safe cleanup.");
                    var attributes = File.GetAttributes(item);
                    if ((attributes & FileAttributes.ReparsePoint) != 0 || File.GetLastWriteTimeUtc(item) > deadline)
                        throw new InvalidDataException("The orphaned folder contains a link or a newer entry.");
                    if ((attributes & FileAttributes.Directory) != 0)
                        remaining.Push(item);
                    else
                        bytes = checked(bytes + new FileInfo(item).Length);
                }
            }

            Directory.Delete(directory, recursive: true);
            return bytes;
        }
    }
}
