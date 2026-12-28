using System.Globalization;
using Jularr.Backend.Data.Logic.Offline;
using Jularr.Backend.Data.Logic.Playback;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Service.User.Playback.V1;

namespace Jularr.Backend.Service.User.Offline.V1
{
    internal sealed record OfflineSourcePlace(long StoredFileId, PlayedFilePlace Place);

    internal static class OfflineSources
    {
        // The film or episode file the player would play; anything else is not found.
        public static async Task<OfflineSourceData> FindAsync(LogicContext context, long mediaAssetId, long profileId, CancellationToken ct)
        {
            // Which file, and whether this profile may have it at all, is playback's answer.
            var fileId = await PlaybackAccess.FindPlayedFileAsync(context, mediaAssetId, profileId, null, ct) ?? throw new KeyNotFoundException("The video was not found.");
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    asset."Id" AS "MediaAssetId",
                    work."Id" AS "WorkId",
                    work."MediaTypeId",
                    visible."Title",
                    parent."Number" AS "SeasonNumber",
                    unit."Number" AS "EpisodeNumber",
                    unit."Title" AS "UnitTitle",
                    file."Id" AS "StoredFileId",
                    file."RelativePath",
                    root."RelativePath" AS "RootRelativePath",
                    root."Id" AS "LibraryRootId",
                    mount."Id" AS "StorageMountId",
                    mount."WakeOnDemand",
                    mount."WakeMacAddress",
                    mount."WakeBroadcastAddress",
                    file."DurationMs",
                    video."Codec" AS "VideoCodec",
                    video."BitDepth",
                    video."Width",
                    video."Height",
                    video."DynamicRange",
                    coalesce((
                        SELECT
                            fact."Value"
                        FROM
                            "WorkMetadataFacts" AS fact
                        WHERE
                            fact."WorkId" = work."Id"
                            AND fact."FactKey" = 'Poster'
                        ORDER BY
                            fact."IsManual" DESC
                        LIMIT 1
                    ), work."ImageUrl") AS "PosterUrl"
                FROM
                    "MediaAssets" AS asset
                    JOIN LATERAL (SELECT visible."Title" FROM "ProfileWorks" AS visible WHERE visible."WorkId" = asset."WorkId" AND visible."ProfileId" = @ProfileId OFFSET 0) AS visible ON TRUE
                    JOIN "Works" AS work ON work."Id" = asset."WorkId" AND work."MediaTypeId" IN (1, 2)
                    LEFT JOIN "WorkUnits" AS unit ON unit."Id" = asset."WorkUnitId"
                    LEFT JOIN "WorkUnits" AS parent ON parent."Id" = unit."ParentWorkUnitId"
                    JOIN "StoredFiles" AS file ON file."MediaAssetId" = asset."Id"
                    JOIN "LibraryRoots" AS root ON root."Id" = file."LibraryRootId"
                    JOIN "StorageMounts" AS mount ON mount."Id" = root."StorageMountId"
                    LEFT JOIN LATERAL (
                        SELECT
                            track."Codec",
                            track."BitDepth",
                            track."Width",
                            track."Height",
                            track."DynamicRange"
                        FROM
                            "MediaTracks" AS track
                        WHERE
                            track."StoredFileId" = file."Id"
                            AND track."MediaTrackTypeId" = 1
                        ORDER BY
                            track."StreamIndex"
                        LIMIT 1
                    ) AS video ON TRUE
                WHERE
                    asset."Id" = @MediaAssetId
                    AND asset."MediaAssetTypeId" = 1
                    AND file."Id" = @StoredFileId;
                """;
            sql.Parameters.Add(new PlaybackSourceParameters(mediaAssetId, profileId));
            sql.Parameters.Add(new PlaybackFileChoiceData(fileId));
            return await context.ReadSql.ReadOptionalAsync<OfflineSourceData>(sql, ct) ?? throw new KeyNotFoundException("The video was not found.");
        }

        public static OfflineSourcePlace Place(OfflineSourceData source) => new(source.StoredFileId,
            new(source.StorageMountId, source.RootRelativePath, source.RelativePath, source.LibraryRootId, source.WakeOnDemand, source.WakeMacAddress, source.WakeBroadcastAddress));

        // Strong: another stored file, size or time of change is another tag.
        public static string ETag(long storedFileId, long sizeBytes, DateTime modifiedAt) =>
            "\"" + storedFileId.ToString(CultureInfo.InvariantCulture) + "-" + sizeBytes.ToString(CultureInfo.InvariantCulture) + "-" + modifiedAt.Ticks.ToString(CultureInfo.InvariantCulture) + "\"";
    }
}
