using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Infrastructure.Sql;

namespace Jularr.Backend.Logic.Media
{
    // The exact moments episodes are broadcast, from AniList's schedule, on the episodes TheTVDB numbers.
    internal static class ReleaseTimeLogic
    {
        // An entry's episode is counted from where the entry starts in the season. A moment more than ten days from the provider's own day means another episode (a mapping that is off), so it is left out:
        // no time is better than a wrong one. Returns how many episodes changed.
        public static Task<int> SaveReleaseTimesAsync(this LogicContext ctx, ReleaseTimeData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "WorkUnits" AS unit
                SET
                    "ReleasedAt" = airing."AirsAt"
                FROM
                    (
                        SELECT DISTINCT ON (episode."Id")
                            episode."Id",
                            item."AirsAt"
                        FROM
                            jsonb_to_recordset(@ReleaseTimes::jsonb) AS item ("AniListId" integer, "Episode" integer, "AirsAt" timestamptz)
                            JOIN "AnimeMappings" AS mapping ON mapping."AniListId" = item."AniListId" AND item."Episode" >= mapping."AniListEpisode"
                            JOIN "WorkExternalIdentities" AS identity ON identity."Namespace" = 'tvdb' AND identity."Value" = mapping."TvdbId"::text
                            JOIN "WorkUnits" AS season ON season."WorkId" = identity."WorkId" AND season."WorkUnitTypeId" = 1 AND season."Number" = mapping."SeasonNumber"
                            JOIN "WorkUnits" AS episode ON episode."ParentWorkUnitId" = season."Id" AND episode."WorkUnitTypeId" = 2
                                AND episode."Number" = mapping."FirstEpisode" + item."Episode" - mapping."AniListEpisode"
                        WHERE
                            (mapping."LastEpisode" IS NULL OR mapping."FirstEpisode" + item."Episode" - mapping."AniListEpisode" <= mapping."LastEpisode")
                            AND (episode."ReleasedOn" IS NULL OR abs(episode."ReleasedOn" - (item."AirsAt" AT TIME ZONE 'Asia/Tokyo')::date) <= 10)
                        ORDER BY
                            episode."Id",
                            abs(episode."ReleasedOn" - (item."AirsAt" AT TIME ZONE 'Asia/Tokyo')::date) NULLS LAST,
                            item."AirsAt"
                    ) AS airing
                WHERE
                    unit."Id" = airing."Id"
                    AND unit."ReleasedAt" IS DISTINCT FROM airing."AirsAt";
                """;
            sql.Parameters.Add(data);
            return ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }
    }
}
