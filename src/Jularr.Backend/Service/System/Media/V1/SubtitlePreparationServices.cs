using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Service;
using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Data.Logic.Playback;
using Jularr.Backend.Data.Logic.Profile;
using Jularr.Backend.Data.System.Media.V1;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Media;
using Jularr.Backend.Logic.Storage;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.User.Library.V1;
using Jularr.Backend.Service.User.Playback.V1;
using Jularr.Integrations.Logic.Storage;
using Microsoft.Extensions.Options;

namespace Jularr.Backend.Service.System.Media.V1
{
    // Puts the embedded subtitles and fonts of one waiting video into the playback cache with the jobs the player uses, so it finds them there;
    // returns whether a request was dealt with. It waits while anything else is converting.
    public sealed class PrepareSubtitlesV1 : SystemService<SubtitlePreparationParametersV1, NoData>
    {
        private readonly SubtitlePreparations _preparations;
        private readonly SubtitleExtractions _extractions;
        private readonly PlaybackSubtitles _subtitles;
        private readonly PlaybackFonts _fonts;
        private readonly StorageAccess _storage;
        private readonly MediaOptions _options;

        internal PrepareSubtitlesV1(SubtitlePreparations preparations, SubtitleExtractions extractions, PlaybackSubtitles subtitles, PlaybackFonts fonts, StorageAccess storage,
            IOptions<MediaOptions> options)
        {
            _options = options.Value;
            _preparations = preparations;
            _extractions = extractions;
            _subtitles = subtitles;
            _fonts = fonts;
            _storage = storage;
        }

        protected override ServiceOperationType GetOperationType() => ServiceOperationType.Execute;
        protected override IReadOnlyList<ServiceResultType> GetResultTypes() => [ServiceResultType.Default<UpdateResult>()];
        protected override ModuleRequirement GetInstanceModules(SubtitlePreparationParametersV1 parameters) => ModuleRequirement.All("Library", "Playback");
        protected override ServicePermission GetPermission(SubtitlePreparationParametersV1 parameters, Type resultType) => new("system.media");

        protected override async Task<IServiceOutput> OnExecute()
        {
            if (!_subtitles.CanConvert || _extractions.IsConverting)
            {
                return new UpdateResult(false);
            }

            if (_preparations.TakeCalm())
            {
                SubtitleCache.Trim(_options.TranscodeCachePath, _options.MaxSubtitleCacheBytes, DateTime.UtcNow);
                _preparations.AddRecent(await ReadRecentAsync());
            }

            if (!_preparations.TryTake(out var item))
            {
                return new UpdateResult(false);
            }

            await PrepareAsync(item);
            return new UpdateResult(true);
        }

        private async Task PrepareAsync(SubtitlePreparation item)
        {
            var (source, media, mount) = await Context.ExecuteBatchAsync(async (ctx, ct) =>
            {
                var source = await ReadSourceAsync(ctx, item, ct);
                return source is null
                    ? default
                    : (source, await PlaybackSubtitleSources.ReadMediaAsync(ctx, _subtitles, source, ct), await ctx.ReadStorageMountAsync(source.StorageMountId, ct));
            }, CancellationToken);
            if (source is null || media!.Outputs.Count == 0 || _preparations.IsFailed(source.StoredFileId))
            {
                return;
            }

            var cacheKey = PlaybackFontSources.CacheKey(source);
            var needsFonts = _fonts.IsAvailable && media.Outputs.Any(x => x.Format == "ass") && !File.Exists(Path.Combine(_fonts.FolderOf(cacheKey), "names.json"));
            var needsSubtitles = media.Outputs.Any(x => !File.Exists(x.Path));
            if (needsSubtitles || needsFonts)
            {
                try
                {
                    var files = _storage.Open(mount!);
                    var path = StoragePath.Combine(source.RootRelativePath, source.RelativePath);
                    if (await files.GetAsync(path, CancellationToken) is not { IsDirectory: false })
                    {
                        _preparations.Failed(source.StoredFileId);
                        return;
                    }

                    if (needsSubtitles)
                    {
                        await _extractions.ExtractAsync(files, path, media, yields: true).WaitAsync(CancellationToken);
                    }

                    if (needsFonts)
                    {
                        await _fonts.ListAsync(files, path, cacheKey, CancellationToken);
                    }
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    _preparations.Failed(source.StoredFileId);
                    return;
                }

                // A conversion that did not work out ends without an exception and without its files.
                if (media.Outputs.Any(x => !File.Exists(x.Path)))
                {
                    _preparations.Failed(source.StoredFileId);
                    return;
                }
            }

            _preparations.Prepared(source.StoredFileId);
        }

        // The video file the request means, as the player would open it; none on storage that is known to be offline.
        private static async Task<PlaybackSubtitleSourceData?> ReadSourceAsync(LogicContext ctx, SubtitlePreparation item, CancellationToken ct)
        {
            long? assetId = null;
            if (item.Kind != SubtitlePreparationKind.File)
            {
                var asset = new SqlStatement();
                if (item.Kind == SubtitlePreparationKind.Work)
                {
                    asset.Statement =
                        $$"""
                        SELECT
                            preferred."Id"
                        FROM
                            "Works" AS work
                            {{WorkCardDetails.Joins}}
                        WHERE
                            work."Id" = @WorkId
                            AND preferred."Id" IS NOT NULL;
                        """;
                    asset.Parameters.Add(new WorkParametersV1(item.Id));
                    asset.Parameters.Add(new ProfileParameters(item.ProfileId));
                    asset.Parameters.Add(LanguageCodes.Aliases);
                }
                else
                {
                    asset.Statement =
                        $$"""
                        SELECT
                            following."Id"
                        FROM
                            (
                                SELECT
                                    {{PlaybackNextAsset.Sql}} AS "Id"
                                FROM
                                    "MediaAssets" AS asset
                                    LEFT JOIN "WorkUnits" AS unit ON unit."Id" = asset."WorkUnitId"
                                    LEFT JOIN "WorkUnits" AS parent ON parent."Id" = unit."ParentWorkUnitId"
                                WHERE
                                    asset."Id" = @Id
                            ) AS following
                        WHERE
                            following."Id" IS NOT NULL;
                        """;
                    asset.Parameters.Add(new MediaAssetIdData(item.Id));
                    asset.Parameters.Add(new ProfileParameters(item.ProfileId));
                    asset.Parameters.Add(LanguageCodes.Aliases);
                }

                assetId = (await ctx.ReadSql.ReadOptionalAsync<MediaAssetIdData>(asset, ct))?.Id;
                if (assetId is null)
                {
                    return null;
                }
            }

            var sql = new SqlStatement();
            var wanted = assetId is null ? """file."Id" = @Id""" : """asset."Id" = @Id""";
            sql.Statement =
                $$"""
                SELECT
                    file."Id" AS "StoredFileId",
                    file."RelativePath",
                    file."ModifiedAt",
                    root."RelativePath" AS "RootRelativePath",
                    mount."Id" AS "StorageMountId",
                    NULL::varchar AS "Codec",
                    NULL::varchar AS "Language",
                    FALSE AS "IsForced"
                FROM
                    "StoredFiles" AS file
                    JOIN "MediaAssets" AS asset ON asset."Id" = file."MediaAssetId" AND asset."MediaAssetTypeId" = 1
                    JOIN "LibraryRoots" AS root ON root."Id" = file."LibraryRootId"
                    JOIN "StorageMounts" AS mount ON mount."Id" = root."StorageMountId"
                    LEFT JOIN "StorageMountStates" AS state ON state."StorageMountId" = mount."Id"
                WHERE
                    {{wanted}}
                    AND file."MissingSince" IS NULL
                    AND NOT file."IsSubtitle"
                    AND coalesce(state."StorageAvailabilityTypeId", 1) = 1
                ORDER BY
                    file."PartNumber" NULLS LAST,
                    file."Id"
                LIMIT 1;
                """;
            sql.Parameters.Add(assetId is { } id ? new MediaAssetIdData(id) : new StoredFileIdData(item.Id));
            return await ctx.ReadSql.ReadOptionalAsync<PlaybackSubtitleSourceData>(sql, ct);
        }

        // Videos with embedded subtitles added in the last week, newest first; only the latest files of the library are looked at.
        private async Task<IEnumerable<long>> ReadRecentAsync()
        {
            var files = await Context.ExecuteBatchAsync((ctx, ct) =>
            {
                var sql = new SqlStatement();
                sql.Statement =
                    """
                    SELECT
                        file."Id"
                    FROM
                        (SELECT newest."Id" FROM "StoredFiles" AS newest ORDER BY newest."Id" DESC LIMIT 500) AS latest
                        JOIN "StoredFiles" AS file ON file."Id" = latest."Id"
                        JOIN "MediaAssets" AS asset ON asset."Id" = file."MediaAssetId" AND asset."MediaAssetTypeId" = 1
                    WHERE
                        file."CreatedAt" >= now() - interval '7 days'
                        AND file."MissingSince" IS NULL
                        AND NOT file."IsSubtitle"
                        AND EXISTS (SELECT 1 FROM "MediaTracks" AS track WHERE track."StoredFileId" = file."Id" AND track."MediaTrackTypeId" = 3)
                    ORDER BY
                        file."CreatedAt" DESC,
                        file."Id" DESC
                    LIMIT 32;
                    """;
                return ctx.ReadSql.ReadListAsync<StoredFileIdData>(sql, ct);
            }, CancellationToken);
            return files.Select(x => x.Id);
        }
    }
}
