using Jularr.Backend.Data.Logic.Playback;
using Jularr.Backend.Data.User.Playback.V1;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Playback;

namespace Jularr.Backend.Service.User.Playback.V1
{
    // The markers and chapters of the played file, shared by the player's routes and the download manifest.
    internal static class PlaybackMarkerSources
    {
        public static async Task<IReadOnlyList<PlaybackMarkerV1>> ReadMarkersAsync(LogicContext context, long mediaAssetId, long profileId, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    marker."MediaMarkerKindTypeId",
                    marker."MediaMarkerSourceTypeId",
                    marker."StartMs",
                    marker."EndMs",
                    played."DurationMs"
                FROM
                    "MediaAssets" AS asset
                    JOIN LATERAL (
                        SELECT
                            file."Id",
                            file."DurationMs"
                        FROM
                            "StoredFiles" AS file
                        WHERE
                            file."MediaAssetId" = asset."Id"
                            AND file."MissingSince" IS NULL
                            AND NOT file."IsSubtitle"
                        ORDER BY
                            file."PartNumber" NULLS LAST,
                            file."Id"
                        LIMIT 1
                    ) AS played ON TRUE
                    JOIN "MediaMarkers" AS marker ON marker."StoredFileId" = played."Id"
                WHERE
                    asset."Id" = @MediaAssetId
                    AND EXISTS (SELECT 1 FROM "ProfileWorks" AS visible WHERE visible."WorkId" = asset."WorkId" AND visible."ProfileId" = @ProfileId)
                ORDER BY
                    marker."MediaMarkerKindTypeId",
                    marker."MediaMarkerSourceTypeId";
                """;
            sql.Parameters.Add(new PlaybackSourceParameters(mediaAssetId, profileId));
            var rows = await context.ReadSql.ReadListAsync<PlaybackMarkerRowData>(sql, ct);
            // One marker per kind, the most trusted source first; a marker read from chapters that cannot be right is left out (it may be stored from before that rule).
            return [.. rows.Where(row => MediaMarkers.IsUsable(row.MediaMarkerKindTypeId, row.MediaMarkerSourceTypeId, row.StartMs, row.EndMs, row.DurationMs))
                .OrderBy(row => row.MediaMarkerSourceTypeId).GroupBy(row => row.MediaMarkerKindTypeId).Select(group => group.First())
                .Select(row => new PlaybackMarkerV1(row.MediaMarkerKindTypeId, row.StartMs, row.EndMs))
                .OrderBy(marker => marker.StartMs)];
        }

        public static async Task<IReadOnlyList<PlaybackChapterV1>> ReadChaptersAsync(LogicContext context, long mediaAssetId, long profileId, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    chapter."ChapterIndex",
                    chapter."StartMs",
                    chapter."EndMs",
                    chapter."Title"
                FROM
                    "MediaAssets" AS asset
                    JOIN LATERAL (
                        SELECT
                            file."Id"
                        FROM
                            "StoredFiles" AS file
                        WHERE
                            file."MediaAssetId" = asset."Id"
                            AND file."MissingSince" IS NULL
                            AND NOT file."IsSubtitle"
                        ORDER BY
                            file."PartNumber" NULLS LAST,
                            file."Id"
                        LIMIT 1
                    ) AS played ON TRUE
                    JOIN "MediaChapters" AS chapter ON chapter."StoredFileId" = played."Id"
                WHERE
                    asset."Id" = @MediaAssetId
                    AND EXISTS (SELECT 1 FROM "ProfileWorks" AS visible WHERE visible."WorkId" = asset."WorkId" AND visible."ProfileId" = @ProfileId)
                ORDER BY
                    chapter."ChapterIndex";
                """;
            sql.Parameters.Add(new PlaybackSourceParameters(mediaAssetId, profileId));
            var chapters = await context.ReadSql.ReadListAsync<PlaybackChapterV1>(sql, ct);
            // A file whose only chapter is a stretch over the whole episode named "Credits" has no chapters worth listing.
            var usable = MediaMarkers.UsableChapters([.. chapters.Select(chapter => new MediaChapterRow(chapter.ChapterIndex, chapter.StartMs, chapter.EndMs, chapter.Title))]);
            return [.. chapters.Where(chapter => usable.Any(item => item.ChapterIndex == chapter.ChapterIndex))];
        }
    }
}
