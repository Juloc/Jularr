using System.Globalization;
using Jularr.Backend.Data.Logic.Download;
using Jularr.Backend.Data.Logic.Playback;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Service.User.Playback.V1;

namespace Jularr.Backend.Service.User.Download.V1
{
    internal sealed record DownloadSourcePlace(long StoredFileId, PlayedFilePlace Place);

    internal static class DownloadSources
    {
        // The film or episode file the player would play, only of a title the profile may open; anything else is not found.
        public static async Task<DownloadSourceData> FindAsync(LogicContext context, long mediaAssetId, long profileId, CancellationToken ct)
        {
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
                    AND file."MissingSince" IS NULL
                    AND NOT file."IsSubtitle"
                ORDER BY
                    file."PartNumber" NULLS LAST,
                    file."Id"
                LIMIT 1;
                """;
            sql.Parameters.Add(new PlaybackSourceParameters(mediaAssetId, profileId));
            return await context.ReadSql.ReadOptionalAsync<DownloadSourceData>(sql, ct) ?? throw new KeyNotFoundException("The video was not found.");
        }

        public static DownloadSourcePlace Place(DownloadSourceData source) => new(source.StoredFileId,
            new(source.StorageMountId, source.RootRelativePath, source.RelativePath, source.LibraryRootId, source.WakeOnDemand, source.WakeMacAddress, source.WakeBroadcastAddress));

        // Strong: another stored file, size or time of change is another tag.
        public static string ETag(long storedFileId, long sizeBytes, DateTime modifiedAt) =>
            "\"" + storedFileId.ToString(CultureInfo.InvariantCulture) + "-" + sizeBytes.ToString(CultureInfo.InvariantCulture) + "-" + modifiedAt.Ticks.ToString(CultureInfo.InvariantCulture) + "\"";
    }
}
