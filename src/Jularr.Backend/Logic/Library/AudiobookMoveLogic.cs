using Jularr.Backend.Data.Logic.Library;
using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Infrastructure.Sql;

namespace Jularr.Backend.Logic.Library
{
    // A recording whose narrators, language, format or volume changed lands in another edition or volume: the listening places follow it.
    internal static class AudiobookMoveLogic
    {
        public static async Task FollowAudiobookAsync(this LogicContext ctx, IReadOnlyList<AudiobookEarlierAssetData> earlier, long workId, long editionId, long? unitId, CancellationToken ct)
        {
            var moved = earlier.Where(asset => asset.WorkEditionId != editionId || asset.WorkUnitId != unitId).Select(asset => (asset.WorkEditionId, asset.WorkUnitId)).Distinct();
            foreach (var (earlierEditionId, earlierUnitId) in moved)
            {
                var data = new AudiobookMoveData(earlierEditionId, earlierUnitId, workId, editionId, unitId);
                await ctx.MoveListeningProgressAsync(data, ct);
                await ctx.DeleteEmptiedAudioEditionAsync(new AudiobookIdsData([earlierEditionId]), ct);
            }
        }

        // Only when no file is left there. Where the profile has a place on both sides, the newer one stays.
        private static async Task MoveListeningProgressAsync(this LogicContext ctx, AudiobookMoveData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    asset."Id"
                FROM
                    "MediaAssets" AS asset
                    JOIN "WorkVersions" AS version ON version."Id" = asset."WorkVersionId"
                WHERE
                    version."WorkEditionId" = @EarlierWorkEditionId
                    AND asset."WorkUnitId" IS NOT DISTINCT FROM @EarlierWorkUnitId
                LIMIT 1;
                """;
            sql.Parameters.Add(data);
            if (await ctx.ReadOptionalAsync<WorkIdData>(sql, ct) is not null)
            {
                return;
            }

            sql = new SqlStatement();
            sql.Statement =
                """
                DELETE FROM
                    "ListeningProgress" AS place
                USING
                    "ListeningProgress" AS other
                WHERE
                    place."ProfileId" = other."ProfileId"
                    AND (
                        place."WorkEditionId" = @WorkEditionId AND place."WorkUnitId" IS NOT DISTINCT FROM @WorkUnitId
                        AND other."WorkEditionId" = @EarlierWorkEditionId AND other."WorkUnitId" IS NOT DISTINCT FROM @EarlierWorkUnitId
                        AND place."UpdatedAt" < other."UpdatedAt"
                        OR place."WorkEditionId" = @EarlierWorkEditionId AND place."WorkUnitId" IS NOT DISTINCT FROM @EarlierWorkUnitId
                        AND other."WorkEditionId" = @WorkEditionId AND other."WorkUnitId" IS NOT DISTINCT FROM @WorkUnitId
                        AND place."UpdatedAt" <= other."UpdatedAt"
                    );
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);

            sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "ListeningProgress"
                SET
                    "WorkId" = @WorkId,
                    "WorkEditionId" = @WorkEditionId,
                    "WorkUnitId" = @WorkUnitId
                WHERE
                    "WorkEditionId" = @EarlierWorkEditionId
                    AND "WorkUnitId" IS NOT DISTINCT FROM @EarlierWorkUnitId;
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // An audiobook or audio play edition nothing stands for any more goes; requests and wishes name the work, never an edition.
        private static async Task DeleteEmptiedAudioEditionAsync(this LogicContext ctx, AudiobookIdsData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    COALESCE(array_agg(DISTINCT credit."PersonId"), '{}') AS "Ids"
                FROM
                    "WorkPeople" AS credit
                WHERE
                    credit."WorkEditionId" = ANY(@Ids);
                """;
            sql.Parameters.Add(data);
            var credited = await ctx.ReadRequiredAsync<AudiobookIdsData>(sql, ct);

            sql = new SqlStatement();
            sql.Statement =
                """
                DELETE FROM
                    "WorkEditions" AS edition
                WHERE
                    edition."Id" = ANY(@Ids)
                    AND edition."EditionFormatId" IN (3, 5)
                    AND NOT EXISTS (SELECT 1 FROM "WorkEditionExternalIdentities" AS identity WHERE identity."WorkEditionId" = edition."Id")
                    AND NOT EXISTS (
                        SELECT
                            1
                        FROM
                            "WorkVersions" AS version
                            JOIN "MediaAssets" AS asset ON asset."WorkVersionId" = version."Id"
                        WHERE
                            version."WorkEditionId" = edition."Id"
                    );
                """;
            sql.Parameters.Add(data);
            if (await ctx.ExecuteAsyncForAffectedRows(sql, ct) > 0)
            {
                await ctx.DeleteUncreditedPeopleAsync(credited, ct);
            }
        }
    }
}
