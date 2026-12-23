using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Infrastructure.Sql;

namespace Jularr.Backend.Logic.Media
{
    // The exact moments episodes are broadcast, on the episodes TheTVDB numbers. A source replaces its own moments and those of a weaker source (see AirTimeSource), never a better one's.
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
                    "ReleasedAt" = airing."AirsAt",
                    "ReleasedAtSourceId" = 1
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
                    AND (unit."ReleasedAt", unit."ReleasedAtSourceId") IS DISTINCT FROM (airing."AirsAt", 1::smallint);
                """;
            sql.Parameters.Add(data);
            return ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // The series somebody waits for (a monitored target or an open request) that have a TheTVDB or IMDb id and an episode of the last week or the next five without a moment
        // from a better source than TVmaze: nothing else is asked about. The soonest episodes first, a bounded pass.
        public static Task<IReadOnlyList<AirTimeTargetData>> ReadTvMazeTargetsAsync(this LogicContext ctx, AirTimeWindowData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    work."Id" AS "WorkId",
                    tvdb."Value" AS "TvdbId",
                    imdb."Value" AS "ImdbId",
                    tvmaze."Value" AS "TvMazeId"
                FROM
                    "Works" AS work
                    LEFT JOIN "WorkExternalIdentities" AS tvdb ON tvdb."WorkId" = work."Id" AND tvdb."Namespace" = 'tvdb'
                    LEFT JOIN "WorkExternalIdentities" AS imdb ON imdb."WorkId" = work."Id" AND imdb."Namespace" = 'imdb'
                    LEFT JOIN "WorkExternalIdentities" AS tvmaze ON tvmaze."WorkId" = work."Id" AND tvmaze."Namespace" = 'tvmaze'
                    CROSS JOIN LATERAL
                    (
                        SELECT
                            min(episode."ReleasedOn") AS "Next"
                        FROM
                            "WorkUnits" AS episode
                        WHERE
                            episode."WorkId" = work."Id"
                            AND episode."WorkUnitTypeId" = 2
                            AND episode."ReleasedOn" BETWEEN @From::date AND @To::date
                            AND (episode."ReleasedAt" IS NULL OR episode."ReleasedAtSourceId" >= 2)
                    ) AS due
                WHERE
                    work."MediaTypeId" = 2
                    AND (tvdb."Value" IS NOT NULL OR imdb."Value" IS NOT NULL)
                    AND due."Next" IS NOT NULL
                    AND
                    (
                        EXISTS (SELECT 1 FROM "WantedItems" AS wanted WHERE wanted."WorkId" = work."Id" AND NOT wanted."IsPaused")
                        OR EXISTS (SELECT 1 FROM "AcquisitionRequests" AS request WHERE request."WorkId" = work."Id" AND request."AcquisitionRequestStatusTypeId" IN (1, 2, 3, 4, 5))
                    )
                ORDER BY
                    due."Next",
                    work."Id"
                LIMIT 200;
                """;
            sql.Parameters.Add(data);
            return ctx.ReadSql.ReadListAsync<AirTimeTargetData>(sql, ct);
        }

        // A moment more than two days from the episode's own day means another episode (the two number a show differently), so it is left out. Returns how many episodes changed.
        public static Task<int> SaveTvMazeTimesAsync(this LogicContext ctx, TvMazeTimeData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "WorkUnits" AS unit
                SET
                    "ReleasedAt" = item."AirsAt",
                    "ReleasedAtSourceId" = 2
                FROM
                    jsonb_to_recordset(@ReleaseTimes::jsonb) AS item ("Season" integer, "Episode" integer, "AirDate" date, "AirsAt" timestamptz)
                    JOIN "WorkUnits" AS season ON season."WorkId" = @WorkId AND season."WorkUnitTypeId" = 1 AND season."Number" = item."Season"
                    JOIN "WorkUnits" AS episode ON episode."ParentWorkUnitId" = season."Id" AND episode."WorkUnitTypeId" = 2 AND episode."Number" = item."Episode"
                WHERE
                    unit."Id" = episode."Id"
                    AND abs(episode."ReleasedOn" - item."AirDate") <= 2
                    AND (unit."ReleasedAt" IS NULL OR unit."ReleasedAtSourceId" >= 2)
                    AND (unit."ReleasedAt", unit."ReleasedAtSourceId") IS DISTINCT FROM (item."AirsAt", 2::smallint);
                """;
            sql.Parameters.Add(data);
            return ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // TVmaze's id of a Work, kept so it is looked up once; an id TVmaze no longer has is forgotten.
        public static Task<int> SaveTvMazeIdAsync(this LogicContext ctx, TvMazeIdData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement = data.TvMazeId is null
                ? """
                  DELETE FROM "WorkExternalIdentities" WHERE "WorkId" = @WorkId AND "Namespace" = 'tvmaze';
                  """
                : """
                  INSERT INTO "WorkExternalIdentities" ("WorkId", "Namespace", "Value") VALUES (@WorkId, 'tvmaze', @TvMazeId)
                  ON CONFLICT DO NOTHING;
                  """;
            sql.Parameters.Add(data);
            return ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }
    }
}
