using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Data.Logic.Playback;
using Jularr.Backend.Data.User.Playback.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Library;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Logic.Playback;
using Jularr.Backend.Logic.Storage;
using Jularr.Backend.Service.Core;
using Jularr.Integrations.Logic.Storage;

namespace Jularr.Backend.Service.User.Playback.V1
{
    // A picture subtitle (PGS, VobSub) alone as Matroska, for a player that draws the pictures itself.
    [ServiceEndpoint("GET", "/api/v1/playback/assets/{mediaAssetId:long}/subtitles/{key}/pictures")]
    public sealed class ReadPlaybackSubtitlePicturesV1 : UserService<PlaybackSubtitleParametersV1>
    {
        private readonly StorageAccess _storage;
        private readonly PlaybackSubtitles _subtitles;

        internal ReadPlaybackSubtitlePicturesV1(StorageAccess storage, PlaybackSubtitles subtitles)
        {
            _storage = storage;
            _subtitles = subtitles;
        }

        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<PlaybackStreamV1>()];
        protected override ModuleRequirement GetInstanceModules(PlaybackSubtitleParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(PlaybackSubtitleParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnRead()
        {
            // Only a picture stream of the played file; a subtitle file beside it is text.
            var (source, streamIndex) = await PlaybackSubtitleSources.FindAsync(sql => Context.ReadSql.ReadOptionalAsync<PlaybackSubtitleSourceData>(sql, CancellationToken),
                Parameters.MediaAssetId, Auth.ProfileId!.Value, Parameters.Key, PlaybackTracks.IsPicture);
            if (streamIndex is not { } stream)
            {
                throw new KeyNotFoundException("The subtitle was not found.");
            }

            var mount = await Context.ReadStorageMountAsync(source.StorageMountId, CancellationToken);
            await Context.EndReadAsync(CancellationToken);
            var files = _storage.Open(mount);
            var cached = await _subtitles.CachePicturesAsync(files, StoragePath.Combine(source.RootRelativePath, source.RelativePath), stream,
                PlaybackSubtitleSources.ConversionKey(source, stream), CancellationToken);
            return new PlaybackStreamV1(File.OpenRead(cached), "video/x-matroska");
        }
    }

    // An account asks the subtitle providers for its own film or episode, and takes one of those offers.
    [ServiceEndpoint("POST", "/api/v1/playback/assets/{mediaAssetId:long}/subtitle-search")]
    public sealed class SearchPlaybackSubtitlesV1 : UserService<MediaAssetParametersV1, SubtitleSearchDataV1>
    {
        private readonly SubtitleHandSearch _search;
        private readonly SubtitleSearchBudget _budget;

        internal SearchPlaybackSubtitlesV1(SubtitleHandSearch search, SubtitleSearchBudget budget)
        {
            _search = search;
            _budget = budget;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<BaseDataList<PlaybackSubtitleOfferV1>>()];
        protected override ModuleRequirement GetInstanceModules(MediaAssetParametersV1 parameters) => ModuleRequirement.All("Library", "Playback", "Subtitles");
        protected override ServicePermission GetPermission(MediaAssetParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnExecute()
        {
            var file = await PlayedFileAsync(Context, Parameters.MediaAssetId, Auth.ProfileId!.Value, CancellationToken);
            _budget.Spend("search", Auth.AccountId!.Value);
            var found = await _search.SearchAsync(Context, file, Data.Language, CacheKey(Auth.AccountId!.Value, file), CancellationToken);
            return new BaseDataList<PlaybackSubtitleOfferV1>([.. found.Select(item => new PlaybackSubtitleOfferV1(item.Id, item.ProviderName, item.Language,
                item.Offer.ReleaseName, item.Offer.IsHearingImpaired, item.Offer.Downloads))]);
        }

        // The video file this profile plays for the asset; none it may not open.
        internal static async Task<long> PlayedFileAsync(LogicContext context, long mediaAssetId, long profileId, CancellationToken ct) =>
            (await context.ExecuteBatchAsync((ctx, token) => PlaybackFontSources.FindAsync(sql => ctx.ReadSql.ReadOptionalAsync<PlaybackSubtitleSourceData>(sql, token), mediaAssetId, profileId), ct)).StoredFileId;

        internal static string CacheKey(long accountId, long storedFileId) =>
            "subtitles.offers." + accountId.ToString(global::System.Globalization.CultureInfo.InvariantCulture) + "." + storedFileId.ToString(global::System.Globalization.CultureInfo.InvariantCulture);
    }

    [ServiceEndpoint("POST", "/api/v1/playback/assets/{mediaAssetId:long}/subtitle-downloads")]
    public sealed class DownloadPlaybackSubtitleV1 : UserService<MediaAssetParametersV1, SubtitleDownloadDataV1>
    {
        private readonly SubtitleHandSearch _search;
        private readonly SubtitleSearchBudget _budget;

        internal DownloadPlaybackSubtitleV1(SubtitleHandSearch search, SubtitleSearchBudget budget)
        {
            _search = search;
            _budget = budget;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<SubtitleDownloadV1>()];
        protected override ModuleRequirement GetInstanceModules(MediaAssetParametersV1 parameters) => ModuleRequirement.All("Library", "Playback", "Subtitles");
        protected override ServicePermission GetPermission(MediaAssetParametersV1 parameters, Type resultType) => new("profile.playback");

        protected override async Task<IServiceOutput> OnExecute()
        {
            var file = await SearchPlaybackSubtitlesV1.PlayedFileAsync(Context, Parameters.MediaAssetId, Auth.ProfileId!.Value, CancellationToken);
            var chosen = _search.Find(SearchPlaybackSubtitlesV1.CacheKey(Auth.AccountId!.Value, file), Data.OfferId);
            _budget.Spend("download", Auth.AccountId!.Value);
            var saved = await _search.DownloadAsync(Context, file, chosen, Auth.AccountId, CancellationToken);
            var stored = await Context.ExecuteBatchAsync((ctx, token) => ctx.ReadStoredFileIdAsync(new LibraryFilePathData(saved.LibraryRootId, saved.RelativePath), token), CancellationToken)
                ?? throw new KeyNotFoundException("The subtitle was not found.");
            return new SubtitleDownloadV1(PlaybackTracks.FileKey(stored.Id), saved.IsNew);
        }
    }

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
