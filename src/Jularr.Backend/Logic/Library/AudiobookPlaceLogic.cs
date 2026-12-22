using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Data.Logic.Playback;
using Jularr.Backend.Infrastructure.Sql;

namespace Jularr.Backend.Logic.Library
{
    internal static class AudiobookPlaceLogic
    {
        // The parts of an audio asset of a book in playing order, each with the profile's place; no rows for anything else.
        public static SqlStatement PartsStatement(PlaybackSourceParameters data)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    file."Id" AS "StoredFileId",
                    file."PartNumber",
                    file."DurationMs",
                    asset."WorkId",
                    version."WorkEditionId",
                    asset."WorkUnitId",
                    place."PositionMs",
                    COALESCE(place."IsCompleted", FALSE) AS "IsCompleted"
                FROM
                    "MediaAssets" AS asset
                    JOIN "Works" AS work ON work."Id" = asset."WorkId" AND work."MediaTypeId" = 3
                    JOIN "WorkVersions" AS version ON version."Id" = asset."WorkVersionId"
                    JOIN "StoredFiles" AS file ON file."MediaAssetId" = asset."Id" AND file."MissingSince" IS NULL AND NOT file."IsSubtitle"
                    LEFT JOIN "ListeningProgress" AS place ON place."ProfileId" = @ProfileId
                        AND place."WorkEditionId" = version."WorkEditionId"
                        AND place."WorkUnitId" IS NOT DISTINCT FROM asset."WorkUnitId"
                WHERE
                    asset."Id" = @MediaAssetId
                    AND asset."MediaAssetTypeId" = 2
                    AND EXISTS (SELECT 1 FROM "ProfileWorks" AS visible WHERE visible."WorkId" = asset."WorkId" AND visible."ProfileId" = @ProfileId)
                ORDER BY
                    file."PartNumber" NULLS LAST,
                    file."Id";
                """;
            sql.Parameters.Add(data);
            return sql;
        }

        public static AudiobookTimeline Timeline(IReadOnlyList<AudiobookPlaceRowData> parts) => new([.. parts.Select(part => part.DurationMs)]);

        // Writes the place in the whole audiobook for the part the session played.
        public static async Task SaveListeningPlaceAsync(this LogicContext ctx, long storedFileId, PlaybackUpdateData data, IReadOnlyList<AudiobookPlaceRowData> parts, CancellationToken ct)
        {
            var index = parts.Select(part => part.StoredFileId).ToList().IndexOf(storedFileId);
            if (index < 0)
            {
                // The part's file went missing while it played.
                return;
            }

            var timeline = Timeline(parts);
            var (position, isCompleted) = timeline.Place(index, data.PositionMs, data.IsCompleted);
            var sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "ListeningProgress" AS place ("ProfileId", "WorkId", "WorkEditionId", "WorkUnitId", "PositionMs", "DurationMs", "IsCompleted", "CompletedAt")
                VALUES
                    (@ProfileId, @WorkId, @WorkEditionId, @WorkUnitId, @PositionMs, @DurationMs, @IsCompleted, CASE WHEN @IsCompleted THEN now() END)
                ON CONFLICT ("ProfileId", "WorkEditionId", "WorkUnitId") DO UPDATE
                SET
                    "PositionMs" = EXCLUDED."PositionMs",
                    "DurationMs" = EXCLUDED."DurationMs",
                    "IsCompleted" = EXCLUDED."IsCompleted",
                    "CompletedAt" = CASE WHEN EXCLUDED."IsCompleted" THEN COALESCE(place."CompletedAt", EXCLUDED."CompletedAt") END,
                    "UpdatedAt" = now()
                WHERE
                    NOT (place."IsCompleted" AND @KeepsCompleted);
                """;
            sql.Parameters.Add(new ListeningPlaceData(data.ProfileId, parts[index].WorkId, parts[index].WorkEditionId, parts[index].WorkUnitId, position, timeline.TotalMs,
                isCompleted, !isCompleted && timeline.StaysCompleted(position)));
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }
    }
}
