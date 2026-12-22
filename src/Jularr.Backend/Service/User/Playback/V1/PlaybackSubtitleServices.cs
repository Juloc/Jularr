using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Logic.Playback;
using Jularr.Backend.Data.User.Playback.V1;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Logic.Playback;
using Jularr.Backend.Service.Core;

namespace Jularr.Backend.Service.User.Playback.V1
{
    // The subtitles a viewer chose, kept for the whole work (every episode of a series) as language, forced and styled, so it fits other files.
    [ServiceEndpoint("PUT", "/api/v1/playback/assets/{mediaAssetId:long}/subtitle-choice")]
    public sealed class SaveSubtitleChoiceV1 : UserService<MediaAssetParametersV1, SubtitleChoiceDataV1>
    {
        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Update;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(MediaAssetParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(MediaAssetParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnUpdate()
        {
            var first = Data.Key is null ? null : await DescribeAsync(Data.Key);
            var second = Data.Key is null || Data.SecondKey is null || Data.SecondKey == Data.Key ? null : await DescribeAsync(Data.SecondKey);
            var choice = new PlaybackSubtitleChoiceData(first is not null, first?.Language, first?.IsForced ?? false, first?.IsStyled ?? false,
                second is not null, second?.Language, second?.IsForced ?? false, second?.IsStyled ?? false);
            var saved = await Context.SaveSubtitleChoiceAsync(new PlaybackSourceParameters(Parameters.MediaAssetId, Auth.ProfileId!.Value), choice, CancellationToken);
            return saved ? new UpdateResult(true) : throw new KeyNotFoundException("The video was not found.");
        }

        // What a track key stands for: the language as two letters, forced or full, styled or plain. A translation has its target language.
        private async Task<(string? Language, bool IsForced, bool IsStyled)?> DescribeAsync(string key)
        {
            var translated = SubtitleTranslationLogic.TryParseKey(key, out var target, out var sourceKey);
            var (source, streamIndex) = await PlaybackSubtitleSources.FindAsync(sql => Context.ReadSql.ReadOptionalAsync<PlaybackSubtitleSourceData>(sql, CancellationToken),
                Parameters.MediaAssetId, Auth.ProfileId!.Value, translated ? sourceKey : key, codec => PlaybackTracks.IsText(codec) || PlaybackTracks.IsPicture(codec));
            var (language, isForced) = streamIndex is null ? PlaybackTracks.Describe(source.RelativePath) : (source.Language, source.IsForced);
            var isStyled = streamIndex is null ? PlaybackTracks.IsStyledFile(source.RelativePath) : PlaybackTracks.IsStyled(source.Codec);
            return translated ? (target, isForced, false) : (LanguageCodes.ToTwoLetter(language), isForced, isStyled);
        }
    }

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
