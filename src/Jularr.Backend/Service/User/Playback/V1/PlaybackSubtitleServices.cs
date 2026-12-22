using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Logic.Playback;
using Jularr.Backend.Data.User.Playback.V1;
using Jularr.Backend.Logic.Playback;
using Jularr.Backend.Service.Core;

namespace Jularr.Backend.Service.User.Playback.V1
{
    // How a viewer shifts one subtitle track of one file, kept for their next time.
    [ServiceEndpoint("PUT", "/api/v1/playback/assets/{mediaAssetId:long}/subtitles/{key}/sync")]
    public sealed class SaveSubtitleSyncV1 : UserService<PlaybackSubtitleParametersV1, SubtitleSyncDataV1>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Update;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(PlaybackSubtitleParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(PlaybackSubtitleParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnUpdate()
        {
            var (source, _) = await PlaybackSubtitleSources.FindAsync(sql => Context.ReadSql.ReadOptionalAsync<PlaybackSubtitleSourceData>(sql, CancellationToken),
                Parameters.MediaAssetId, Auth.ProfileId!.Value, Parameters.Key, codec => PlaybackTracks.IsText(codec) || PlaybackTracks.IsPicture(codec));
            await Context.SaveSubtitleSyncAsync(new PlaybackSubtitleSyncData(Auth.ProfileId!.Value, source.StoredFileId, Parameters.Key, Data.OffsetMs, Data.Tempo), CancellationToken);
            return new UpdateResult(true);
        }
    }

    // Back to the track's own timing; nothing remembered is fine.
    [ServiceEndpoint("DELETE", "/api/v1/playback/assets/{mediaAssetId:long}/subtitles/{key}/sync")]
    public sealed class ResetSubtitleSyncV1 : UserService<PlaybackSubtitleParametersV1, NoData>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Delete;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(PlaybackSubtitleParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(PlaybackSubtitleParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnDelete()
        {
            var (source, _) = await PlaybackSubtitleSources.FindAsync(sql => Context.ReadSql.ReadOptionalAsync<PlaybackSubtitleSourceData>(sql, CancellationToken),
                Parameters.MediaAssetId, Auth.ProfileId!.Value, Parameters.Key, codec => PlaybackTracks.IsText(codec) || PlaybackTracks.IsPicture(codec));
            await Context.DeleteSubtitleSyncAsync(new PlaybackSubtitleSyncData(Auth.ProfileId!.Value, source.StoredFileId, Parameters.Key, 0, 1m), CancellationToken);
            return new UpdateResult(true);
        }
    }
}
