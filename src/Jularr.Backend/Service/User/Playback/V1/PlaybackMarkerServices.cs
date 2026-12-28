using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Logic.Playback;
using Jularr.Backend.Data.User.Playback.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Playback;
using Jularr.Backend.Service.Core;

namespace Jularr.Backend.Service.User.Playback.V1
{
    // The skippable stretches of the file the player plays: per kind the one the most trusted source knows.
    [ServiceEndpoint("GET", "/api/v1/playback/assets/{mediaAssetId:long}/markers")]
    public sealed class ReadPlaybackMarkersV1 : UserService<MediaAssetParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<PlaybackMarkerV1>>()];
        protected override ModuleRequirement GetInstanceModules(MediaAssetParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(MediaAssetParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnRead()
        {
            var markers = await PlaybackMarkerSources.ReadMarkersAsync(Context, Parameters.MediaAssetId, Auth.ProfileId!.Value, CancellationToken);
            return new BaseDataList<PlaybackMarkerV1>([.. markers]);
        }
    }

    // The chapters of the played file for the chapter menu.
    [ServiceEndpoint("GET", "/api/v1/playback/assets/{mediaAssetId:long}/chapters")]
    public sealed class ReadPlaybackChaptersV1 : UserService<MediaAssetParametersV1>
    {
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<PlaybackChapterV1>>()];
        protected override ModuleRequirement GetInstanceModules(MediaAssetParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(MediaAssetParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnRead()
        {
            var chapters = await PlaybackMarkerSources.ReadChaptersAsync(Context, Parameters.MediaAssetId, Auth.ProfileId!.Value, CancellationToken);
            return new BaseDataList<PlaybackChapterV1>([.. chapters]);
        }
    }
}
