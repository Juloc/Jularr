using System.Data;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.User.Playback.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Storage;
using Jularr.Backend.Service.User.Playback.V1;
using Jularr.Integrations.Data.Storage;
using Jularr.Integrations.Logic.Media;
using Jularr.Integrations.Logic.Nas;
using Jularr.Integrations.Logic.Storage;

namespace Jularr.Backend.Service.User.Offline.V1
{
    // What both offline routes share: a profile that may play, the account's switch for keeping titles on a device checked on every request, and the file behind the
    // asset. They work in short batches, so a sleeping disk can be woken and a gone file queued for a scan, as when playback starts.
    public abstract class OfflineService : UserService<MediaAssetParametersV1, NoData>
    {
        private readonly StorageAccess _storage;
        private readonly WakeOnLanClient _wake;
        private readonly WorkSignals _signals;

        private protected OfflineService(StorageAccess storage, WakeOnLanClient wake, WorkSignals signals)
        {
            _storage = storage;
            _wake = wake;
            _signals = signals;
        }

        protected sealed override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected sealed override ModuleRequirement GetInstanceModules(MediaAssetParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected sealed override ServicePermission GetPermission(MediaAssetParametersV1 parameters, Type resultType) => new("profile.playback");

        protected sealed override async Task ValidatePermissions(MediaAssetParametersV1 parameters)
        {
            if (!await Context.ExecuteBatchAsync((ctx, ct) => OfflineRight.ReadAsync(ctx, Auth.AccountId!.Value, ct), CancellationToken, SqlAccessMode.ReadOnly))
            {
                throw new ServiceForbiddenException("offline_not_allowed");
            }
        }

        // The file on its storage, its size and time of change as they are now, and the entity tag made of them.
        private protected async Task<(StorageFiles Files, string Path, Stream Content, string ETag)> OpenAsync(OfflineSourcePlace source)
        {
            var (files, path, entry) = await PlaybackSourceFiles.OpenCheckedAsync(Context, _storage, _wake, _signals, source.Place, CancellationToken);
            var content = await files.OpenReadAsync(path, CancellationToken);
            return (files, path, content, OfflineSources.ETag(source.StoredFileId, content.Length, entry.ModifiedAt));
        }
    }
}
