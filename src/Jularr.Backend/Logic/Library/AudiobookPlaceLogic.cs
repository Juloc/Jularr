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
    }
}
