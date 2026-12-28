using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Logic.Operation;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Library;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Logic.Operation;
using Jularr.Backend.Logic.Storage;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Data.Nas;
using Jularr.Integrations.Data.Storage;
using Jularr.Integrations.Logic.Media;
using Jularr.Integrations.Logic.Nas;
using Jularr.Integrations.Logic.Storage;
using OperationKind = Jularr.Backend.Data.Enums.Operation.OperationType;

namespace Jularr.Backend.Service.User.Playback.V1
{
    // Where a library file lies and how its storage is woken.
    internal sealed record PlayedFilePlace(long StorageMountId, string RootRelativePath, string RelativePath, long LibraryRootId, bool WakeOnDemand, string? WakeMacAddress, string? WakeBroadcastAddress);

    // Opens the storage of a file and checks that the file is there: a sleeping disk is woken and answers storage_waking, a file gone from a readable
    // library folder answers playback_file_missing and queues a scan. Only for services that work in short batches (no transaction is open).
    internal static class PlaybackSourceFiles
    {
        public static async Task<(StorageFiles Files, string Path, StorageEntry Entry)> OpenCheckedAsync(LogicContext context, StorageAccess storage, WakeOnLanClient wake, WorkSignals signals,
            PlayedFilePlace place, CancellationToken ct)
        {
            var path = StoragePath.Combine(place.RootRelativePath, place.RelativePath);
            StorageFiles files;
            StorageEntry? entry = null;
            try
            {
                var mount = await context.ExecuteBatchAsync((ctx, token) => ctx.ReadStorageMountAsync(place.StorageMountId, token), ct);
                files = storage.Open(mount);
                if (await files.GetAsync(path, ct) is { IsDirectory: false } found)
                {
                    entry = found;
                }
                else if (await files.GetAsync(place.RootRelativePath, ct) is not { IsDirectory: true })
                {
                    // With the library folder there, the storage answers and only the file is gone.
                    throw new NasMountException("storage_unavailable");
                }
            }
            catch (NasMountException exception) when (exception.Code != NasMountException.AccessDenied && place is { WakeOnDemand: true, WakeMacAddress: { } macAddress })
            {
                await wake.SendAsync(macAddress, place.WakeBroadcastAddress, ct);
                throw new ServiceUnavailableException("storage_waking");
            }

            if (entry is null)
            {
                // A scan removes the stale entry without anybody asking for it.
                if (await context.ExecuteBatchAsync((ctx, token) => ctx.QueueMissingFileScanAsync(new OperationCreationData(OperationKind.LibraryScan, place.LibraryRootId, null), token), ct) > 0)
                {
                    signals.Scans.Notify();
                }

                throw new ServiceMissingException("playback_file_missing");
            }

            return (files, path, entry);
        }
    }
}
