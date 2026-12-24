using Jularr.Backend.Data.Logic.Media;
using Jularr.Backend.Data.User.Media.V1;
using Jularr.Backend.Infrastructure.Sql;

namespace Jularr.Backend.Logic.Media
{
    // The one owner of a profile marking its own progress as watched or unwatched; game play time is not watching and stays.
    internal static class ProgressLogic
    {
        public static async Task MarkWatchedAsync(this LogicContext ctx, ProgressChangeData data, CancellationToken ct)
        {
            await ctx.RequireProgressTargetAsync(data, ct);

            // A progress of video or audio completes; a book's only where the profile has one (it needs a position to continue from).
            var sql = new SqlStatement();
            sql.Statement =
                """
                WITH RECURSIVE targets AS (
                    SELECT
                        unit."Id" AS "WorkUnitId"
                    FROM
                        "WorkUnits" AS unit
                    WHERE
                        unit."WorkId" = @WorkId
                        AND (@WorkUnitId::bigint IS NULL OR unit."Id" = @WorkUnitId)
                    UNION ALL
                    SELECT
                        child."Id"
                    FROM
                        "WorkUnits" AS child
                        JOIN targets ON child."ParentWorkUnitId" = targets."WorkUnitId"
                    WHERE
                        @WorkUnitId::bigint IS NOT NULL
                )
                UPDATE
                    "MediaProgress" AS progress
                SET
                    "IsCompleted" = TRUE,
                    "CompletedAt" = coalesce(progress."CompletedAt", now()),
                    "PositionMs" = CASE WHEN progress."ProgressPositionTypeId" = 1 THEN 0 ELSE progress."PositionMs" END,
                    "Progression" = CASE WHEN progress."ProgressPositionTypeId" = 2 THEN 1 ELSE progress."Progression" END,
                    "UpdatedAt" = now()
                WHERE
                    progress."ProfileId" = @ProfileId
                    AND progress."WorkId" = @WorkId
                    AND progress."ProgressPositionTypeId" IN (1, 2)
                    AND (@WorkUnitId::bigint IS NULL OR progress."WorkUnitId" IN (SELECT "WorkUnitId" FROM targets));
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);

            // Episodes that have aired (or are here) and tracks complete even without a progress; so does the film itself.
            sql = new SqlStatement();
            sql.Statement =
                """
                WITH RECURSIVE targets AS (
                    SELECT
                        unit."Id" AS "WorkUnitId",
                        unit."WorkUnitTypeId",
                        unit."ReleasedOn"
                    FROM
                        "WorkUnits" AS unit
                    WHERE
                        unit."WorkId" = @WorkId
                        AND (@WorkUnitId::bigint IS NULL OR unit."Id" = @WorkUnitId)
                    UNION ALL
                    SELECT
                        child."Id",
                        child."WorkUnitTypeId",
                        child."ReleasedOn"
                    FROM
                        "WorkUnits" AS child
                        JOIN targets ON child."ParentWorkUnitId" = targets."WorkUnitId"
                    WHERE
                        @WorkUnitId::bigint IS NOT NULL
                )
                INSERT INTO
                    "MediaProgress" ("ProfileId", "WorkId", "WorkUnitId", "ProgressPositionTypeId", "PositionMs", "IsCompleted", "CompletedAt")
                SELECT
                    @ProfileId,
                    @WorkId,
                    target."WorkUnitId",
                    1,
                    0,
                    TRUE,
                    now()
                FROM
                    targets AS target
                WHERE
                    target."WorkUnitTypeId" IN (2, 5)
                    AND (
                        coalesce(target."ReleasedOn" <= current_date, TRUE)
                        OR EXISTS (SELECT 1 FROM "MediaAssets" AS asset WHERE asset."WorkUnitId" = target."WorkUnitId")
                    )
                UNION ALL
                SELECT
                    @ProfileId,
                    work."Id",
                    NULL,
                    1,
                    0,
                    TRUE,
                    now()
                FROM
                    "Works" AS work
                WHERE
                    work."Id" = @WorkId
                    AND work."MediaTypeId" = 1
                    AND @WorkUnitId::bigint IS NULL
                ON CONFLICT ("ProfileId", "WorkId", "WorkUnitId") DO NOTHING;
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);

            // A game is finished on the row of its play time, which keeps the time and when it was last played.
            sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO
                    "MediaProgress" ("ProfileId", "WorkId", "WorkUnitId", "ProgressPositionTypeId", "PositionMs", "IsCompleted", "CompletedAt")
                SELECT
                    @ProfileId,
                    work."Id",
                    NULL,
                    3,
                    0,
                    TRUE,
                    now()
                FROM
                    "Works" AS work
                WHERE
                    work."Id" = @WorkId
                    AND work."MediaTypeId" = 7
                    AND @WorkUnitId::bigint IS NULL
                ON CONFLICT ("ProfileId", "WorkId", "WorkUnitId") DO UPDATE
                SET
                    "IsCompleted" = TRUE,
                    "CompletedAt" = coalesce("MediaProgress"."CompletedAt", now());
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // Nothing watched remains: neither the position nor the completion; a later play begins at the start.
        public static async Task MarkUnwatchedAsync(this LogicContext ctx, ProgressChangeData data, CancellationToken ct)
        {
            await ctx.RequireProgressTargetAsync(data, ct);

            var sql = new SqlStatement();
            sql.Statement =
                """
                WITH RECURSIVE targets AS (
                    SELECT
                        unit."Id" AS "WorkUnitId"
                    FROM
                        "WorkUnits" AS unit
                    WHERE
                        unit."WorkId" = @WorkId
                        AND (@WorkUnitId::bigint IS NULL OR unit."Id" = @WorkUnitId)
                    UNION ALL
                    SELECT
                        child."Id"
                    FROM
                        "WorkUnits" AS child
                        JOIN targets ON child."ParentWorkUnitId" = targets."WorkUnitId"
                    WHERE
                        @WorkUnitId::bigint IS NOT NULL
                )
                DELETE FROM
                    "MediaProgress" AS progress
                WHERE
                    progress."ProfileId" = @ProfileId
                    AND progress."WorkId" = @WorkId
                    AND progress."ProgressPositionTypeId" IN (1, 2)
                    AND (@WorkUnitId::bigint IS NULL OR progress."WorkUnitId" IN (SELECT "WorkUnitId" FROM targets));
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);

            // A game keeps its play time: only the mark goes.
            sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "MediaProgress" AS progress
                SET
                    "IsCompleted" = FALSE,
                    "CompletedAt" = NULL
                WHERE
                    progress."ProfileId" = @ProfileId
                    AND progress."WorkId" = @WorkId
                    AND progress."ProgressPositionTypeId" = 3
                    AND @WorkUnitId::bigint IS NULL;
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // Marks the title, a unit (with everything below it) or, with isUpTo, every unit of its kind up to it, a special only with the specials before it. Everything it finishes has the one moment of the mark, so it can be taken back alone.
        // A volume or chapter needs no reading progress here: it is finished at its start, as an imported AniList list does.
        public static async Task<WorkMarkV1> MarkAsync(this LogicContext ctx, ProgressChangeData data, bool isUpTo, CancellationToken ct)
        {
            await ctx.RequireProgressTargetAsync(data, ct);
            var sql = new SqlStatement { DisableJit = true };
            sql.Statement =
                """
                WITH RECURSIVE places AS (
                    SELECT
                        unit."Id",
                        unit."WorkUnitTypeId",
                        unit."ReleasedOn",
                        coalesce(parent."Number", 0) = 0 AS "IsLoose",
                        ROW(coalesce(parent."Number", 0), coalesce(unit."DiscNumber", 0), unit."Number") AS "Place"
                    FROM
                        "WorkUnits" AS unit
                        LEFT JOIN "WorkUnits" AS parent ON parent."Id" = unit."ParentWorkUnitId"
                    WHERE
                        unit."WorkId" = @WorkId
                ), chosen AS MATERIALIZED (
                    SELECT * FROM places WHERE places."Id" = @WorkUnitId
                ), targets AS (
                    SELECT
                        place."Id",
                        place."WorkUnitTypeId",
                        place."ReleasedOn"
                    FROM
                        places AS place
                    WHERE
                        @WorkUnitId::bigint IS NULL
                        OR place."Id" = @WorkUnitId
                        OR (@IsUpTo AND EXISTS (
                            SELECT
                                1
                            FROM
                                chosen
                            WHERE
                                chosen."WorkUnitTypeId" = place."WorkUnitTypeId"
                                AND chosen."IsLoose" = place."IsLoose"
                                AND place."Place" <= chosen."Place"
                        ))
                    UNION
                    SELECT
                        child."Id",
                        child."WorkUnitTypeId",
                        child."ReleasedOn"
                    FROM
                        "WorkUnits" AS child
                        JOIN targets ON child."ParentWorkUnitId" = targets."Id"
                    WHERE
                        @WorkUnitId::bigint IS NOT NULL
                ), marks AS (
                    -- What has aired or is here; a unit the person names itself always.
                    SELECT
                        target."Id" AS "WorkUnitId",
                        CASE WHEN target."WorkUnitTypeId" IN (3, 4) THEN 2 ELSE 1 END AS "PositionTypeId"
                    FROM
                        targets AS target
                    WHERE
                        target."WorkUnitTypeId" <> 1
                        AND (
                            target."Id" = @WorkUnitId
                            OR (target."WorkUnitTypeId" IN (2, 5) AND coalesce(target."ReleasedOn" <= current_date, TRUE))
                            OR EXISTS (SELECT 1 FROM "MediaAssets" AS asset WHERE asset."WorkUnitId" = target."Id")
                        )
                    UNION ALL
                    -- The title itself where it has no units: a film, a book in one file.
                    SELECT
                        NULL::bigint,
                        CASE WHEN work."MediaTypeId" = 3 AND NOT EXISTS (SELECT 1 FROM "MediaAssets" AS asset WHERE asset."WorkId" = work."Id" AND asset."MediaAssetTypeId" = 2) THEN 2 ELSE 1 END
                    FROM
                        "Works" AS work
                    WHERE
                        work."Id" = @WorkId
                        AND @WorkUnitId::bigint IS NULL
                        AND (work."MediaTypeId" = 1 OR (work."MediaTypeId" = 3 AND NOT EXISTS (SELECT 1 FROM "WorkUnits" AS unit WHERE unit."WorkId" = work."Id")))
                ), started AS MATERIALIZED (
                    SELECT
                        progress."WorkUnitId",
                        progress."PositionMs",
                        progress."Progression"
                    FROM
                        "MediaProgress" AS progress
                        JOIN marks ON marks."WorkUnitId" IS NOT DISTINCT FROM progress."WorkUnitId"
                    WHERE
                        progress."ProfileId" = @ProfileId
                        AND progress."WorkId" = @WorkId
                        AND progress."ProgressPositionTypeId" IN (1, 2)
                        AND NOT progress."IsCompleted"
                    ORDER BY
                        progress."UpdatedAt" DESC
                    LIMIT 1
                ), marked AS (
                    INSERT INTO
                        "MediaProgress" ("ProfileId", "WorkId", "WorkUnitId", "ProgressPositionTypeId", "PositionMs", "Locator", "Progression", "IsCompleted", "CompletedAt")
                    SELECT
                        @ProfileId,
                        @WorkId,
                        marks."WorkUnitId",
                        marks."PositionTypeId",
                        CASE WHEN marks."PositionTypeId" = 1 THEN 0 END,
                        CASE WHEN marks."PositionTypeId" = 2 THEN 's0/b0' END,
                        CASE WHEN marks."PositionTypeId" = 2 THEN 1 END,
                        TRUE,
                        now()
                    FROM
                        marks
                    ON CONFLICT ("ProfileId", "WorkId", "WorkUnitId") DO UPDATE
                    SET
                        "IsCompleted" = TRUE,
                        "CompletedAt" = now(),
                        "PositionMs" = CASE WHEN "MediaProgress"."ProgressPositionTypeId" = 1 THEN 0 ELSE "MediaProgress"."PositionMs" END,
                        "Progression" = CASE WHEN "MediaProgress"."ProgressPositionTypeId" = 2 THEN 1 ELSE "MediaProgress"."Progression" END,
                        "UpdatedAt" = now()
                    WHERE
                        NOT "MediaProgress"."IsCompleted"
                        AND "MediaProgress"."ProgressPositionTypeId" IN (1, 2)
                    RETURNING
                        1
                )
                SELECT
                    now() AS "MarkedAt",
                    EXISTS (SELECT 1 FROM started) AS "HadStarted",
                    (SELECT "WorkUnitId" FROM started) AS "StartedUnitId",
                    (SELECT "PositionMs" FROM started) AS "StartedPositionMs",
                    (SELECT "Progression" FROM started) AS "StartedProgression";
                """;
            sql.Parameters.Add(data);
            sql.Parameters.Add(new ProgressUpToData(isUpTo));
            return await ctx.ReadRequiredAsync<WorkMarkV1>(sql, ct);
        }

        // Only what the mark of that moment finished is taken back: the one that was begun before it is where it was, the others are open.
        public static async Task UndoMarkAsync(this LogicContext ctx, ProgressChangeData data, UndoWorkMarkDataV1 mark, CancellationToken ct)
        {
            await ctx.RequireProgressTargetAsync(data, ct);
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "MediaProgress" AS progress
                SET
                    "IsCompleted" = FALSE,
                    "CompletedAt" = NULL,
                    "PositionMs" = CASE WHEN progress."ProgressPositionTypeId" = 1 THEN coalesce(@StartedPositionMs, 0) ELSE progress."PositionMs" END,
                    "Progression" = CASE WHEN progress."ProgressPositionTypeId" = 2 THEN @StartedProgression ELSE progress."Progression" END,
                    "UpdatedAt" = now()
                WHERE
                    @HadStarted
                    AND progress."ProfileId" = @ProfileId
                    AND progress."WorkId" = @WorkId
                    AND progress."WorkUnitId" IS NOT DISTINCT FROM @WorkUnitId::bigint
                    AND progress."CompletedAt" = @MarkedAt;

                DELETE FROM
                    "MediaProgress" AS progress
                WHERE
                    progress."ProfileId" = @ProfileId
                    AND progress."WorkId" = @WorkId
                    AND progress."ProgressPositionTypeId" IN (1, 2)
                    AND progress."CompletedAt" = @MarkedAt;
                """;
            sql.Parameters.Add(data);
            sql.Parameters.Add(new ProgressMarkData(mark.MarkedAt, mark.HadStarted, mark.StartedPositionMs, mark.StartedProgression));
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // The title leaves the profile's continue rows; its progress is kept, and the next progress write brings it back.
        public static async Task HideContinueAsync(this LogicContext ctx, ProgressChangeData data, CancellationToken ct)
        {
            await ctx.RequireProgressTargetAsync(data, ct);
            var sql = new SqlStatement();
            sql.Statement =
                """
                UPDATE
                    "MediaProgress" AS progress
                SET
                    "ContinueHiddenAt" = now()
                WHERE
                    progress."ProfileId" = @ProfileId
                    AND progress."WorkId" = @WorkId;
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // Only a Work the profile may open, and a unit of that Work.
        private static async Task RequireProgressTargetAsync(this LogicContext ctx, ProgressChangeData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                SELECT
                    work."Id"
                FROM
                    "ProfileWorks" AS visible
                    JOIN "Works" AS work ON work."Id" = visible."WorkId"
                WHERE
                    visible."ProfileId" = @ProfileId
                    AND work."Id" = @WorkId
                    AND (
                        @WorkUnitId::bigint IS NULL
                        OR EXISTS (SELECT 1 FROM "WorkUnits" AS unit WHERE unit."WorkId" = work."Id" AND unit."Id" = @WorkUnitId)
                    )
                FOR SHARE OF work;
                """;
            sql.Parameters.Add(data);
            _ = await ctx.ReadRequiredAsync<ProgressWorkData>(sql, ct);
        }
    }
}
