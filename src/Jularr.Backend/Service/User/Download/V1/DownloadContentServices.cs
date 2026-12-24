using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Data.User.Download.V1;
using Jularr.Backend.Logic.Library;
using Jularr.Backend.Logic.Storage;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Logic.Nas;

namespace Jularr.Backend.Service.User.Download.V1
{
    // The bytes of the file the manifest describes, without a playback session. A download resumed with the entity tag of an older file gets the
    // whole new one.
    [SentByItself]
    [ServiceEndpoint("GET", "/api/v1/downloads/media/{mediaAssetId:long}/content")]
    public sealed class ReadDownloadContentV1 : DownloadService
    {
        internal ReadDownloadContentV1(StorageAccess storage, WakeOnLanClient wake, WorkSignals signals) : base(storage, wake, signals)
        {
        }

        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<DownloadContentV1>()];

        protected override async Task<IServiceOutput> OnExecute()
        {
            var source = await Context.ExecuteBatchAsync((ctx, ct) => DownloadSources.FindAsync(ctx, Parameters.MediaAssetId, Auth.ProfileId!.Value, ct), CancellationToken, SqlAccessMode.ReadOnly);
            var (_, _, content, etag) = await OpenAsync(DownloadSources.Place(source));
            return new DownloadContentV1(content, LibraryFileTypes.GetStream(source.RelativePath).ContentType, etag);
        }
    }
}
