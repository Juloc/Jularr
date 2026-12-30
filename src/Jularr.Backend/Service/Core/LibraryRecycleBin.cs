using System.Globalization;
using Jularr.Backend.Data.Enums.Library;
using Jularr.Backend.Data.Logic.Library;
using Jularr.Integrations.Data.Nas;
using Jularr.Integrations.Logic.Storage;
using Microsoft.Extensions.Logging;

namespace Jularr.Backend.Service.Core
{
    // Replaced library files: deleted or moved into a recycle folder, as configured; nothing is lost when a step fails.
    internal static class LibraryRecycleBin
    {
        // Where a file of this library goes; null deletes it. A configured folder that cannot be used keeps the file where it is.
        public static Task<RecycleFolder?> FolderAsync(Func<long, Task<StorageFiles>> open, ReplacementSettingsData settings, ReplacedFileData file, CancellationToken ct) =>
            FolderAsync(open, settings, file.StorageMountId, file.RootPath, ct);

        public static async Task<RecycleFolder?> FolderAsync(Func<long, Task<StorageFiles>> open, ReplacementSettingsData settings, long storageMountId, string rootPath, CancellationToken ct)
        {
            if (settings.RecycleModeId == RecycleMode.Delete)
            {
                return null;
            }

            if (settings.RecycleModeId == RecycleMode.LibraryFolder)
            {
                return await PrepareAsync(await open(storageMountId), storageMountId, StoragePath.Combine(rootPath, StorageFiles.RecycleFolder), ct);
            }

            if (settings is not { RecycleStorageMountId: { } mountId, IsReadOnly: false, RecyclePath: { } path })
            {
                throw new NasMountException("storage_unavailable");
            }

            return await PrepareAsync(await open(mountId), mountId, path, ct);
        }

        // Whether there is nothing left to remove. An absent path counts only when the storage answers and its library folder still holds something (a dropped
        // mount leaves it empty); otherwise the storage is not reachable.
        public static async Task<bool> IsGoneAsync(StorageFiles library, string rootPath, string path, CancellationToken ct)
        {
            if (!await library.IsAbsentAsync(path, ct))
            {
                return false;
            }

            if (!(await library.ProbeAsync(ct)).IsReadable || (await library.ListAsync(rootPath, ct)).Count == 0)
            {
                throw new NasMountException("storage_unavailable");
            }

            return true;
        }

        // The relative path of the moved file inside the folder, "" when deleted; a file that stays says why, in the result and in the log.
        public static async Task<Recycled> RecycleAsync(StorageFiles library, long storageMountId, string source, RecycleFolder? folder, string relativeTarget, ILogger logger,
            CancellationToken ct)
        {
            try
            {
                if (folder is null)
                {
                    // Once it starts it is finished, so what went is known.
                    await library.DeleteFileAsync(source, CancellationToken.None);
                    return new Recycled("", null);
                }

                // An earlier recycled file of that name is kept beside it.
                var target = StoragePath.Combine(folder.FolderPath, relativeTarget);
                if (await folder.Files.ExistsAsync(target, ct))
                {
                    var name = StoragePath.Name(target);
                    var stamp = "." + DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
                    target = StoragePath.Combine(StoragePath.Parent(target), Path.GetFileNameWithoutExtension(name) + stamp + Path.GetExtension(name));
                }

                if (folder.StorageMountId == storageMountId)
                {
                    if (!await library.MoveAsync(source, target, CancellationToken.None)) throw new IOException("The recycle folder already holds that name.");
                }
                else
                {
                    // Another connection gets a copy, published only when complete; the original goes after it.
                    await StorageFileTransfer.PlaceAsync(library, source, folder.Files, target, ct, allowLink: false);
                    await library.DeleteFileAsync(source, CancellationToken.None);
                }

                return new Recycled(target[(folder.FolderPath.Length == 0 ? 0 : folder.FolderPath.Length + 1)..], null);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NasMountException)
            {
                return new Recycled(null, Kept(logger, source, exception));
            }
        }

        // One warning per file that stays, with the reason and the storage's own words; never the connection's address or login.
        public static FileKeptReason Kept(ILogger logger, string path, Exception exception)
        {
            var reason = Reason(exception);
            var cause = exception.InnerException ?? exception;
            logger.LogWarning("{Path} stays; it could not be moved or deleted: {Reason} ({Error}{Code}: {Message})", path, reason, exception.GetType().Name,
                exception is NasMountException mount ? " " + mount.Code : "", cause.Message);
            return reason;
        }

        // The NAS's refusal in plain terms: an SMB status, or the error number of a folder on this host (Linux errno, Windows HRESULT).
        public static FileKeptReason Reason(Exception exception) => exception switch
        {
            NasMountException { Code: NasMountException.AccessDenied } or UnauthorizedAccessException => FileKeptReason.NoPermission,
            NasMountException => FileKeptReason.Unreachable,
            NasStatusException { Status: "STATUS_SHARING_VIOLATION" or "STATUS_FILE_LOCK_CONFLICT" or "STATUS_LOCK_NOT_GRANTED" } => FileKeptReason.InUse,
            NasStatusException { Status: "STATUS_CANNOT_DELETE" or "STATUS_MEDIA_WRITE_PROTECTED" } => FileKeptReason.ReadOnly,
            IOException { HResult: 16 or 26 or unchecked((int)0x80070020) or unchecked((int)0x80070021) } => FileKeptReason.InUse,
            IOException { HResult: 30 or unchecked((int)0x80070013) } => FileKeptReason.ReadOnly,
            _ => FileKeptReason.Other
        };

        // A recycled file leaves with the folders it leaves empty, up to the recycle folder; false when it has to wait, and the log says why.
        // One already gone counts only while its recycle folder is still there.
        public static async Task<bool> DeleteAsync(StorageFiles files, string folderPath, string relativePath, ILogger logger, CancellationToken ct)
        {
            var path = StoragePath.Combine(folderPath, relativePath);
            try
            {
                if (!await files.IsAbsentAsync(path, ct))
                {
                    await files.DeleteFileAsync(path, CancellationToken.None);
                }
                else if (!(await files.ProbeAsync(ct)).IsReadable || await files.GetAsync(folderPath, ct) is not { IsDirectory: true })
                {
                    throw new NasMountException("storage_unavailable");
                }

                await files.DeleteEmptyFoldersAsync(StoragePath.Parent(path), folderPath, ct);
                return true;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NasMountException)
            {
                Kept(logger, path, exception);
                return false;
            }
        }

        // The connection itself must be there before anything is created below it.
        private static async Task<RecycleFolder> PrepareAsync(StorageFiles files, long storageMountId, string folderPath, CancellationToken ct)
        {
            if (await files.GetAsync("", ct) is null)
            {
                throw new NasMountException("storage_unavailable");
            }

            await files.CreateDirectoryAsync(folderPath, ct);
            return new RecycleFolder(files, storageMountId, StoragePath.Check(folderPath));
        }
    }

    internal sealed record RecycleFolder(StorageFiles Files, long StorageMountId, string FolderPath);

    // Where the file went (see RecycleAsync), or why it stays.
    internal readonly record struct Recycled(string? RelativePath, FileKeptReason? KeptReason);
}
