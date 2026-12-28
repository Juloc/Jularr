using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Media;
using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Library;

namespace Jularr.Backend.Logic.Media
{
    internal static class MediaAssetLogic
    {
        public static async Task<MediaAssetIdData> AssignStoredFileAsync(this LogicContext ctx, StoredFileAssignmentData data, CancellationToken ct)
        {
            // Only unassigned media files start an asset.
            var file = await ctx.LockStoredFileAsync(data.StoredFileId, ct);
            // A playlist or gdi sheet starts the game of its file set.
            var assetType = data.AssetType ?? LibraryFileTypes.GetAssetType(file.RelativePath)
                ?? (file.MediaTypeId == MediaType.Game && GameFileSet.HasText(file.RelativePath) ? MediaAssetType.Game : null);
            if (file.MediaAssetId is not null || assetType is null)
            {
                throw new DataValidationException(nameof(StoredFileAssignmentData.StoredFileId), "invalid_transition");
            }

            ValidateUnit(file.MediaTypeId, data);
            var workId = await ctx.ResolveWorkAsync(file.MediaTypeId, file.MediaSubtypeId, data, ct);

            // The default edition serializes assignments per Work; the upsert always returns it.
            var sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "WorkEditions" ("WorkId")
                VALUES
                    (@Id)
                ON CONFLICT ("WorkId", "Name", "LanguageCode", "EditionFormatId") DO UPDATE
                SET
                    "WorkId" = EXCLUDED."WorkId"
                RETURNING
                    "Id";
                """;
            sql.Parameters.Add(new WorkIdData(workId));
            var editionId = (await ctx.ReadRequiredAsync<WorkIdData>(sql, ct)).Id;

            // Structure units are shared by all versions.
            long? unitId = null;
            if (data.WorkUnitTypeId is { } unitType)
            {
                long? parentId = null;
                if (data.ParentUnitNumber is not null && WorkUnitTypes.ParentOf(unitType) is { } type)
                {
                    parentId = await ctx.EnsureWorkUnitAsync(new WorkUnitData(workId, null, type, data.ParentUnitNumber!.Value), ct);
                }

                unitId = await ctx.EnsureWorkUnitAsync(new WorkUnitData(workId, parentId, unitType, data.UnitNumber!.Value), ct);
            }

            var asset = await ctx.CreateMediaAssetAsync(new MediaAssetCreationData(workId, editionId, unitId, assetType.Value, data.IsProtected), ct);

            // Subtitles beside the file follow it.
            sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "StoredFiles" AS file
                SET
                    "MediaAssetId" = @MediaAssetId,
                    "PartNumber" = NULL,
                    "PartTitle" = NULL
                WHERE
                    file."Id" = @StoredFileId
                    OR (file."LibraryRootId" = @LibraryRootId
                        AND file."MediaAssetId" IS NULL
                        AND left(file."RelativePath", length(@Stem) + 1) = @Stem || '.'
                        AND file."IsSubtitle");
                """;
            sql.Parameters.Add(new StoredFileLinkData(file.Id, file.LibraryRootId, Stem(file.RelativePath), asset.Id));
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);

            if (file.MediaTypeId == MediaType.Game)
            {
                var folder = file.RelativePath.Split('/')[0];
                var system = GameRomMatching.Folder(folder) ?? GameRomMatching.System(file.RelativePath);
                await ctx.TagGameReleaseAsync(new GameReleaseData(asset.Id, data.GamePlatformId, folder, system?.IgdbId), ct);
            }

            return asset;
        }

        // A new asset of the edition and unit, in the edition's first version without one.
        internal static Task<MediaAssetIdData> CreateMediaAssetAsync(this LogicContext ctx, MediaAssetCreationData data, CancellationToken ct)
        {
            // Duplicates of a unit become further versions.
            var sql = new SqlStatement();
            sql.Statement =
                """
                WITH available AS (
                    SELECT
                        version."Id"
                    FROM
                        "WorkVersions" AS version
                    WHERE
                        version."WorkEditionId" = @WorkEditionId
                        AND NOT EXISTS (
                            SELECT
                                1
                            FROM
                                "MediaAssets" AS asset
                            WHERE
                                asset."WorkVersionId" = version."Id"
                                AND asset."WorkUnitId" IS NOT DISTINCT FROM @WorkUnitId
                        )
                    ORDER BY
                        version."Id"
                    LIMIT 1
                ), created AS (
                    INSERT INTO
                        "WorkVersions" ("WorkId", "WorkEditionId")
                    SELECT
                        @WorkId,
                        @WorkEditionId
                    WHERE
                        NOT EXISTS (SELECT 1 FROM available)
                    RETURNING
                        "Id"
                )
                INSERT INTO
                    "MediaAssets" ("WorkId", "WorkVersionId", "WorkUnitId", "MediaAssetTypeId", "IsProtected")
                SELECT
                    @WorkId,
                    COALESCE((SELECT available."Id" FROM available), (SELECT created."Id" FROM created)),
                    @WorkUnitId,
                    @MediaAssetTypeId,
                    @IsProtected
                RETURNING
                    "Id";
                """;
            sql.Parameters.Add(data);
            return ctx.ReadRequiredAsync<MediaAssetIdData>(sql, ct);
        }

        // A file that holds several episodes (S01E12-E13) belongs to the first as its primary unit and covers the others; every covered unit exists
        // before the file counts as playable.
        public static async Task<MediaAssetIdData> AssignStoredFileRangeAsync(this LogicContext ctx, StoredFileAssignmentData data, IReadOnlyList<decimal> furtherEpisodes, CancellationToken ct)
        {
            var asset = await ctx.AssignStoredFileAsync(data, ct);
            var workId = data.WorkId ?? throw new DataValidationException(nameof(StoredFileAssignmentData.WorkId), "required");
            var season = await ctx.EnsureWorkUnitAsync(new WorkUnitData(workId, null, WorkUnitType.Season, data.ParentUnitNumber!.Value), ct);
            foreach (var episode in furtherEpisodes)
            {
                var unit = await ctx.EnsureWorkUnitAsync(new WorkUnitData(workId, season, WorkUnitType.Episode, episode), ct);
                var sql = new SqlStatement();
                sql.Statement =
                    """
                    INSERT INTO
                        "MediaAssetAdditionalUnits" ("MediaAssetId", "WorkId", "WorkUnitId")
                    VALUES
                        (@MediaAssetId, @WorkId, @WorkUnitId)
                    ON CONFLICT DO NOTHING;
                    """;
                sql.Parameters.Add(new MediaAssetCoverageData(asset.Id, workId, unit));
                await ctx.ExecuteAsyncForAffectedRows(sql, ct);
            }

            return asset;
        }

        public static async Task UnassignStoredFileAsync(this LogicContext ctx, StoredFileParameters data, CancellationToken ct)
        {
            var file = await ctx.LockStoredFileAsync(data.StoredFileId, ct);
            if (file.MediaAssetId is null)
            {
                throw new DataValidationException(nameof(StoredFileParameters.StoredFileId), "invalid_transition");
            }

            // Release the file and its subtitles.
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "StoredFiles" AS file
                SET
                    "MediaAssetId" = NULL,
                    "PartNumber" = NULL,
                    "PartTitle" = NULL
                WHERE
                    file."MediaAssetId" = @MediaAssetId
                    AND (file."Id" = @StoredFileId
                        -- A game's files are one set and leave their game together.
                        OR EXISTS (SELECT 1 FROM "LibraryRoots" AS root WHERE root."Id" = file."LibraryRootId" AND root."MediaTypeId" = 7)
                        OR (left(file."RelativePath", length(@Stem) + 1) = @Stem || '.'
                            AND file."IsSubtitle"));
                """;
            sql.Parameters.Add(new StoredFileLinkData(file.Id, file.LibraryRootId, Stem(file.RelativePath), file.MediaAssetId));
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);

            // Assets without files carry no inventory.
            sql = new SqlStatement();
            sql.Statement =
                """
                DELETE FROM
                    "MediaAssets" AS asset
                WHERE
                    asset."Id" = @MediaAssetId
                    AND NOT EXISTS (
                        SELECT
                            1
                        FROM
                            "StoredFiles" AS file
                        WHERE
                            file."MediaAssetId" = asset."Id"
                    );
                """;
            sql.Parameters.Add(new StoredFileLinkData(file.Id, file.LibraryRootId, Stem(file.RelativePath), file.MediaAssetId));
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        private static void ValidateUnit(MediaType mediaType, StoredFileAssignmentData data)
        {
            // Unit kinds follow the media type.
            if (data.WorkUnitTypeId is null)
            {
                if (data.UnitNumber is not null || data.ParentUnitNumber is not null)
                {
                    throw new DataValidationException(nameof(StoredFileAssignmentData.WorkUnitTypeId), "required");
                }

                return;
            }

            var parent = WorkUnitTypes.ParentOf(data.WorkUnitTypeId.Value);
            var allowed = WorkUnitTypes.For(mediaType).Contains(data.WorkUnitTypeId.Value)
                && (data.ParentUnitNumber is null || parent is not null)
                && (data.WorkUnitTypeId != WorkUnitType.Episode || data.ParentUnitNumber is not null);
            if (!allowed)
            {
                throw new DataValidationException(nameof(StoredFileAssignmentData.WorkUnitTypeId), "unknown_catalog_value");
            }

            if (data.UnitNumber is null)
            {
                throw new DataValidationException(nameof(StoredFileAssignmentData.UnitNumber), "required");
            }
        }

        private static async Task<long> ResolveWorkAsync(this LogicContext ctx, MediaType mediaType, MediaSubtype? subtype, StoredFileAssignmentData data, CancellationToken ct)
        {
            // Exactly one Work source.
            if ((data.WorkId is null) == (data.Title is null))
            {
                throw new DataValidationException(nameof(StoredFileAssignmentData.WorkId), "required");
            }

            if (data.Title is { } title)
            {
                return (await ctx.CreateWorkAsync(new WorkCreationData(mediaType, subtype, false, title), ct)).Id;
            }

            return await ctx.LockWorkAsync(new WorkLookupData(data.WorkId!.Value, mediaType), ct);
        }

        internal static async Task<long> LockWorkAsync(this LogicContext ctx, WorkLookupData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    work."Id"
                FROM
                    "Works" AS work
                WHERE
                    work."Id" = @WorkId
                    AND work."MediaTypeId" = @MediaTypeId
                FOR SHARE;
                """;
            sql.Parameters.Add(data);
            return (await ctx.ReadOptionalAsync<WorkIdData>(sql, ct) ?? throw new DataValidationException(nameof(StoredFileAssignmentData.WorkId), "unknown_reference")).Id;
        }

        internal static async Task<long> EnsureWorkUnitAsync(this LogicContext ctx, WorkUnitData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "WorkUnits" ("WorkId", "ParentWorkUnitId", "WorkUnitTypeId", "Number", "IsMonitored")
                VALUES (
                    @WorkId,
                    @ParentWorkUnitId,
                    @WorkUnitTypeId,
                    @Number,
                    COALESCE((
                        SELECT
                            parent."Number" > 0
                        FROM
                            "WorkUnits" AS parent
                        WHERE
                            parent."Id" = @ParentWorkUnitId
                    ), TRUE) AND (
                        SELECT
                            COALESCE(bool_and(wanted."MonitorsNewUnits"), TRUE)
                        FROM
                            "WantedItems" AS wanted
                        WHERE
                            wanted."WorkId" = @WorkId
                    ))
                ON CONFLICT ("WorkId", "ParentWorkUnitId", "WorkUnitTypeId", "Number") DO UPDATE
                SET
                    "Number" = EXCLUDED."Number"
                RETURNING
                    "Id";
                """;
            sql.Parameters.Add(data);
            return (await ctx.ReadRequiredAsync<WorkIdData>(sql, ct)).Id;
        }

        private static Task<StoredFileLockData> LockStoredFileAsync(this LogicContext ctx, long storedFileId, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    file."Id",
                    file."LibraryRootId",
                    file."RelativePath",
                    file."MediaAssetId",
                    root."MediaTypeId",
                    root."MediaSubtypeId"
                FROM
                    "StoredFiles" AS file
                    JOIN "LibraryRoots" AS root ON root."Id" = file."LibraryRootId"
                WHERE
                    file."Id" = @StoredFileId
                FOR UPDATE OF file;
                """;
            sql.Parameters.Add(new StoredFileParameters(storedFileId));
            return ctx.ReadRequiredAsync<StoredFileLockData>(sql, ct);
        }

        private static string Stem(string relativePath) => relativePath[..^LibraryFileTypes.Extension(relativePath).Length];
    }
}
