using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Infrastructure.Sql;

namespace Jularr.Backend.Logic.Library
{
    internal static class AudiobookPosterLogic
    {
        // The books of a library that only have an audiobook here and no poster at all, not tried within a week: their audiobook's cover is their picture until a provider names one.
        public static Task<IReadOnlyList<AudiobookPosterTargetData>> ReadAudiobookPosterTargetsAsync(this LogicContext ctx, long libraryRootId, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT DISTINCT ON (asset."WorkId")
                    asset."WorkId",
                    file."RelativePath"
                FROM
                    "StoredFiles" AS file
                    JOIN "MediaAssets" AS asset ON asset."Id" = file."MediaAssetId" AND asset."MediaAssetTypeId" = 2
                    JOIN "Works" AS work ON work."Id" = asset."WorkId" AND work."MediaTypeId" = 3
                WHERE
                    file."LibraryRootId" = @Id
                    AND file."MissingSince" IS NULL
                    AND NOT file."IsSubtitle"
                    AND NOT EXISTS (SELECT 1 FROM "MediaAssets" AS book WHERE book."WorkId" = work."Id" AND book."MediaAssetTypeId" IN (3, 4))
                    AND NOT EXISTS (SELECT 1 FROM "WorkMetadataFacts" AS fact WHERE fact."WorkId" = work."Id" AND fact."FactKey" = 'Poster')
                    AND NOT EXISTS (
                        SELECT
                            1
                        FROM
                            "WorkCovers" AS cover
                        WHERE
                            cover."WorkId" = work."Id"
                            AND cover."WorkUnitId" IS NULL
                            AND cover."CoverKindId" = 1
                            AND (cover."StoredAt" IS NOT NULL OR cover."FailedAt" > now() - interval '7 days')
                    )
                ORDER BY
                    asset."WorkId",
                    asset."WorkUnitId" NULLS FIRST,
                    file."PartNumber" NULLS LAST,
                    file."Id"
                LIMIT 100;
                """;
            sql.Parameters.Add(new AudiobookIdData(libraryRootId));
            return ctx.ReadSql.ReadListAsync<AudiobookPosterTargetData>(sql, ct);
        }
    }
}
