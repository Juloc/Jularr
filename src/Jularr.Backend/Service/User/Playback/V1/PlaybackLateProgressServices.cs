using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Logic.Playback;
using Jularr.Backend.Data.User.Playback.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Playback;
using Jularr.Backend.Service.Core;

namespace Jularr.Backend.Service.User.Playback.V1
{
    // A film or episode watched without a network: the same progress a playback session writes, when it is newer than what the server has.
    // The copy may be older than a change of the account's right to download, so only playing is asked for. The app sends it by itself.
    [SentByItself]
    [ServiceEndpoint("PUT", "/api/v1/playback/assets/{mediaAssetId:long}/progress")]
    public sealed class ReportLatePlaybackProgressV1 : UserService<MediaAssetParametersV1, LatePlaybackProgressDataV1>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Update;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<LatePlaybackProgressResultV1>()];
        protected override ModuleRequirement GetInstanceModules(MediaAssetParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(MediaAssetParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnUpdate()
        {
            // A film or episode the profile may open; its file may be gone by now.
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    asset."Id"
                FROM
                    "MediaAssets" AS asset
                    JOIN "Works" AS work ON work."Id" = asset."WorkId" AND work."MediaTypeId" IN (1, 2)
                WHERE
                    asset."Id" = @MediaAssetId
                    AND asset."MediaAssetTypeId" = 1
                    AND EXISTS (SELECT 1 FROM "ProfileWorks" AS visible WHERE visible."WorkId" = asset."WorkId" AND visible."ProfileId" = @ProfileId);
                """;
            sql.Parameters.Add(new PlaybackSourceParameters(Parameters.MediaAssetId, Auth.ProfileId!.Value));
            _ = await Context.ReadOptionalAsync<MediaAssetIdData>(sql, CancellationToken) ?? throw new KeyNotFoundException("The video was not found.");

            var report = new MediaProgressData(Parameters.MediaAssetId, Auth.ProfileId!.Value, Data.PositionMs, Data.DurationMs, Data.IsCompleted, Data.WatchedAt, Data.SentAt);
            return new LatePlaybackProgressResultV1(await Context.SaveLateMediaProgressAsync(report, CancellationToken));
        }
    }
}
