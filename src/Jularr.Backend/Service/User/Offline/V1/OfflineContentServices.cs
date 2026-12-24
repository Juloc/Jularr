using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Data.User.Offline.V1;
using Jularr.Backend.Logic.Library;
using Jularr.Backend.Logic.Storage;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Logic.Nas;

namespace Jularr.Backend.Service.User.Offline.V1
{
    // The bytes of the file the manifest describes, without a playback session. A transfer resumed with the entity tag of an older file gets the
    // whole new one.
    [SentByItself]
    [ExecutesOnGet]
    [ServiceEndpoint("GET", "/api/v1/offline/media/{mediaAssetId:long}/content")]
    public sealed class ReadOfflineContentV1 : OfflineService
    {
        internal ReadOfflineContentV1(StorageAccess storage, WakeOnLanClient wake, WorkSignals signals) : base(storage, wake, signals)
        {
        }

        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<OfflineContentV1>()];

        protected override async Task<IServiceOutput> OnExecute()
        {
            var source = await Context.ExecuteBatchAsync((ctx, ct) => OfflineSources.FindAsync(ctx, Parameters.MediaAssetId, Auth.ProfileId!.Value, ct), CancellationToken, SqlAccessMode.ReadOnly);
            var (_, _, content, etag) = await OpenAsync(OfflineSources.Place(source));
            return new OfflineContentV1(content, LibraryFileTypes.GetStream(source.RelativePath).ContentType, etag);
        }
    }
}
