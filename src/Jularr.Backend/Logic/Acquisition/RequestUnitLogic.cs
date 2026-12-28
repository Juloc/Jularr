using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Logic.Account;
using Jularr.Backend.Data.Logic.Acquisition;
using Jularr.Backend.Infrastructure.Sql;

namespace Jularr.Backend.Logic.Acquisition
{
    // Requests for single seasons or episodes: what they ask for, and what of a title is looked for because of them.
    internal static class RequestUnitLogic
    {
        // The unit, or the season it is in, is asked for by the request "asked".
        private const string IsAskedUnit =
            """
            EXISTS (SELECT 1 FROM "AcquisitionRequestUnits" AS part WHERE part."AcquisitionRequestId" = asked."Id" AND part."WorkUnitId" IN (unit."Id", unit."ParentWorkUnitId"))
            """;

        // The row "episode" is looked for, or a running request of the profile (@ProfileId) asks for it: nobody needs to ask for it again.
        public const string EpisodeIsAsked =
            """
            (episode."IsMonitored" AND EXISTS (SELECT 1 FROM "WantedItems" AS wanted WHERE wanted."WorkId" = episode."WorkId" AND NOT wanted."IsPaused")
                        OR EXISTS (
                            SELECT
                                1
                            FROM
                                "AcquisitionRequests" AS asked
                            WHERE
                                asked."WorkId" = episode."WorkId"
                                AND asked."RequestedByProfileId" = @ProfileId
                                AND asked."AcquisitionRequestStatusTypeId" BETWEEN 1 AND 5
                                AND (NOT asked."IsPartial" OR EXISTS (
                                    SELECT 1 FROM "AcquisitionRequestUnits" AS part WHERE part."AcquisitionRequestId" = asked."Id" AND part."WorkUnitId" IN (episode."Id", episode."ParentWorkUnitId")
                                ))
                        ))
            """;

        // The account row serializes its requests, so two clicks at once do not ask for the same season twice.
        public static async Task LockRequestAccountAsync(this LogicContext ctx, AcquisitionRequestCreationData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement = """SELECT account."Id" FROM "Accounts" AS account WHERE account."Id" = @RequestedByAccountId FOR UPDATE OF account;""";
            sql.Parameters.Add(data);
            _ = await ctx.ReadRequiredAsync<AccountIdData>(sql, ct);
        }

        // The chosen seasons and episodes that no running request of the profile covers yet; a unit of another title is refused.
        public static async Task<long[]> ReadOpenRequestUnitsAsync(this LogicContext ctx, AcquisitionRequestCreationData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                $$"""
                SELECT
                    unit."Id",
                    EXISTS (
                        SELECT
                            1
                        FROM
                            "AcquisitionRequests" AS asked
                        WHERE
                            asked."RequestedByProfileId" = @RequestedByProfileId
                            AND asked."WorkId" = @WorkId
                            AND asked."UiLocaleId" = @UiLocaleId
                            AND asked."IsPartial"
                            AND asked."AcquisitionRequestStatusTypeId" IN (1, 2, 3, 4, 5)
                            AND {{IsAskedUnit}}
                    ) AS "IsAsked"
                FROM
                    "WorkUnits" AS unit
                WHERE
                    unit."WorkId" = @WorkId
                    AND unit."Id" = ANY(@WorkUnitIds)
                    AND unit."WorkUnitTypeId" IN (1, 2);
                """;
            sql.Parameters.Add(data);
            var units = await ctx.ReadSql.ReadListAsync<RequestUnitData>(sql, ct);
            if (units.Count != data.WorkUnitIds!.Distinct().Count())
            {
                throw new DataValidationException(nameof(data.WorkUnitIds), "unknown_reference");
            }

            return [.. units.Where(unit => !unit.IsAsked).Select(unit => unit.Id)];
        }

        // The profile's running request that asks for one of the units.
        public static Task<AcquisitionRequestData> ReadRequestOfUnitsAsync(this LogicContext ctx, AcquisitionRequestCreationData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                $$"""
                SELECT
                    asked."Id",
                    asked."WorkId",
                    asked."GamePlatformId"
                FROM
                    "AcquisitionRequests" AS asked
                WHERE
                    asked."RequestedByProfileId" = @RequestedByProfileId
                    AND asked."WorkId" = @WorkId
                    AND asked."UiLocaleId" = @UiLocaleId
                    AND asked."IsPartial"
                    AND asked."AcquisitionRequestStatusTypeId" IN (1, 2, 3, 4, 5)
                    AND EXISTS (SELECT 1 FROM "WorkUnits" AS unit WHERE unit."Id" = ANY(@WorkUnitIds) AND {{IsAskedUnit}})
                ORDER BY
                    asked."Id" DESC
                LIMIT 1;
                """;
            sql.Parameters.Add(data);
            return ctx.ReadRequiredAsync<AcquisitionRequestData>(sql, ct);
        }

        // What a request asks for: the chosen units, and every episode a chosen season has now. Later ones belong to it by their season.
        public static async Task RecordRequestUnitsAsync(this LogicContext ctx, RequestUnitsData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                """
                INSERT INTO "AcquisitionRequestUnits" (
                    "AcquisitionRequestId",
                    "WorkUnitId"
                )
                SELECT
                    @Id,
                    unit."Id"
                FROM
                    "WorkUnits" AS unit
                WHERE
                    unit."Id" = ANY(@WorkUnitIds)
                    OR unit."ParentWorkUnitId" = ANY(@WorkUnitIds)
                ON CONFLICT DO NOTHING;
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // Whether the title is looked for already; a target that only rests since its last request was withdrawn starts anew.
        public static async Task<bool> IsTitleWantedAsync(this LogicContext ctx, AcquisitionRequestData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement = """SELECT EXISTS (SELECT 1 FROM "WantedItems" AS wanted WHERE wanted."WorkId" = @WorkId AND NOT (wanted."IsPaused" AND wanted."IsPausedByWithdrawal"));""";
            sql.Parameters.Add(data);
            return (bool)(await ctx.ReadSql.ExecuteScalarAsync(sql, ct))!;
        }

        // An approved request sets what of its title is looked for. Parts of a title nobody looks for yet are all there is of it; beside another request, or an administrator's
        // choice, they only come on top. A request for the whole title takes back what only parts had left out, not what an administrator left out.
        public static async Task ApplyRequestUnitsAsync(this LogicContext ctx, AcquisitionRequestData data, bool wasWanted, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement = """SELECT request."IsPartial" FROM "AcquisitionRequests" AS request WHERE request."Id" = @Id;""";
            sql.Parameters.Add(data);
            if (!(bool)(await ctx.ReadSql.ExecuteScalarAsync(sql, ct))!)
            {
                await ctx.WidenTargetAsync(data, wasWanted, ct);
                return;
            }

            if (!wasWanted)
            {
                await ctx.NarrowTargetAsync(data, ct);
            }

            sql = new SqlStatement();
            sql.Statement =
                $$"""
                -- Episodes that came to a chosen season while the request waited.
                INSERT INTO "AcquisitionRequestUnits" (
                    "AcquisitionRequestId",
                    "WorkUnitId"
                )
                SELECT
                    @Id,
                    unit."Id"
                FROM
                    "AcquisitionRequestUnits" AS season
                    JOIN "WorkUnits" AS unit ON unit."ParentWorkUnitId" = season."WorkUnitId"
                WHERE
                    season."AcquisitionRequestId" = @Id
                ON CONFLICT DO NOTHING;

                WITH added AS (
                    UPDATE
                        "WorkUnits" AS unit
                    SET
                        "IsMonitored" = TRUE
                    FROM
                        "AcquisitionRequests" AS asked
                    WHERE
                        asked."Id" = @Id
                        AND unit."WorkId" = asked."WorkId"
                        AND NOT unit."IsMonitored"
                        AND {{IsAskedUnit}}
                    RETURNING
                        unit."Id"
                )
                UPDATE
                    "AcquisitionRequestUnits" AS part
                SET
                    "IsAdded" = TRUE
                FROM
                    added
                WHERE
                    part."AcquisitionRequestId" = @Id
                    AND part."WorkUnitId" = added."Id";

                UPDATE
                    "WantedItems" AS wanted
                SET
                    "NextSearchAt" = NULL
                WHERE
                    wanted."WorkId" = @WorkId
                    AND NOT wanted."IsPaused";
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        // A withdrawn request takes back what it had switched on, unless another one asks for it too: that one then stands for it.
        public static async Task RevertRequestUnitsAsync(this LogicContext ctx, AcquisitionRequestData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                $$"""
                UPDATE
                    "AcquisitionRequestUnits" AS part
                SET
                    "IsAdded" = TRUE
                FROM
                    "AcquisitionRequestUnits" AS mine,
                    "AcquisitionRequests" AS other
                WHERE
                    mine."AcquisitionRequestId" = @Id
                    AND mine."IsAdded"
                    AND part."WorkUnitId" = mine."WorkUnitId"
                    AND part."AcquisitionRequestId" = other."Id"
                    AND other."Id" <> @Id
                    AND other."AcquisitionRequestStatusTypeId" BETWEEN 2 AND 6;

                UPDATE
                    "WorkUnits" AS unit
                SET
                    "IsMonitored" = FALSE
                FROM
                    "AcquisitionRequestUnits" AS mine
                WHERE
                    mine."AcquisitionRequestId" = @Id
                    AND mine."IsAdded"
                    AND unit."Id" = mine."WorkUnitId"
                    AND unit."IsMonitored"
                    AND NOT EXISTS (
                        SELECT
                            1
                        FROM
                            "AcquisitionRequests" AS asked
                        WHERE
                            asked."WorkId" = @WorkId
                            AND asked."Id" <> @Id
                            AND asked."AcquisitionRequestStatusTypeId" BETWEEN 2 AND 6
                            AND (NOT asked."IsPartial" OR {{IsAskedUnit}})
                    );
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);

            // The whole title was looked for because of this request: another one for the whole takes its place, else the parts that are still asked for are left.
            sql = new SqlStatement();
            sql.Statement =
                """
                WITH whole AS (
                    SELECT
                        request."Id"
                    FROM
                        "AcquisitionRequests" AS request
                    WHERE
                        request."Id" = @Id
                        AND request."SetsWholeTarget"
                ), heir AS (
                    UPDATE
                        "AcquisitionRequests" AS other
                    SET
                        "SetsWholeTarget" = TRUE
                    WHERE
                        other."Id" = (
                            SELECT
                                min(next."Id")
                            FROM
                                "AcquisitionRequests" AS next
                            WHERE
                                next."WorkId" = @WorkId
                                AND next."Id" <> @Id
                                AND NOT next."IsPartial"
                                AND next."AcquisitionRequestStatusTypeId" BETWEEN 2 AND 6
                        )
                        AND EXISTS (SELECT 1 FROM whole)
                    RETURNING
                        other."Id"
                )
                SELECT
                    EXISTS (SELECT 1 FROM whole)
                    AND NOT EXISTS (SELECT 1 FROM heir)
                    AND EXISTS (
                        SELECT
                            1
                        FROM
                            "AcquisitionRequests" AS part
                        WHERE
                            part."WorkId" = @WorkId
                            AND part."IsPartial"
                            AND part."AcquisitionRequestStatusTypeId" BETWEEN 2 AND 6
                    ) AS "IsNarrowed";
                """;
            sql.Parameters.Add(data);
            if ((await ctx.ReadRequiredAsync<RequestScopeData>(sql, ct)).IsNarrowed)
            {
                await ctx.NarrowTargetAsync(data, ct);
            }
        }

        // Only what the approved partial requests ask for is looked for, and nothing that appears later outside of it.
        private static async Task NarrowTargetAsync(this LogicContext ctx, AcquisitionRequestData data, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                $$"""
                UPDATE
                    "WorkUnits" AS unit
                SET
                    "IsMonitored" = FALSE
                WHERE
                    unit."WorkId" = @WorkId
                    AND unit."WorkUnitTypeId" IN (1, 2)
                    AND unit."IsMonitored"
                    AND NOT EXISTS (
                        SELECT
                            1
                        FROM
                            "AcquisitionRequests" AS asked
                        WHERE
                            asked."WorkId" = @WorkId
                            AND asked."Id" <> @Id
                            AND asked."IsPartial"
                            AND asked."AcquisitionRequestStatusTypeId" BETWEEN 2 AND 6
                            AND {{IsAskedUnit}}
                    );

                UPDATE
                    "WantedItems" AS wanted
                SET
                    "MonitorsNewUnits" = FALSE,
                    "UpdatedAt" = now(),
                    "Version" = wanted."Version" + 1
                WHERE
                    wanted."WorkId" = @WorkId
                    AND wanted."MonitorsNewUnits";
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }

        private static async Task WidenTargetAsync(this LogicContext ctx, AcquisitionRequestData data, bool wasWanted, CancellationToken ct)
        {
            var sql = new SqlStatement();
            sql.Statement =
                $$"""
                WITH narrow AS (
                    SELECT
                        wanted."Id"
                    FROM
                        "WantedItems" AS wanted
                    WHERE
                        wanted."WorkId" = @WorkId
                        AND NOT wanted."MonitorsNewUnits"
                        AND EXISTS (
                            SELECT
                                1
                            FROM
                                "RequestTargets" AS target
                                JOIN "AcquisitionRequests" AS part ON part."Id" = target."AcquisitionRequestId"
                            WHERE
                                target."WantedItemId" = wanted."Id"
                                AND part."IsPartial"
                        )
                        AND NOT EXISTS (
                            SELECT
                                1
                            FROM
                                "AcquisitionRequests" AS other
                            WHERE
                                other."WorkId" = @WorkId
                                AND other."Id" <> @Id
                                AND other."SetsWholeTarget"
                                AND other."AcquisitionRequestStatusTypeId" BETWEEN 2 AND 6
                        )
                ), widened AS (
                    UPDATE
                        "WantedItems" AS wanted
                    SET
                        "MonitorsNewUnits" = TRUE,
                        "NextSearchAt" = CASE WHEN wanted."IsPaused" THEN wanted."NextSearchAt" END,
                        "UpdatedAt" = now(),
                        "Version" = wanted."Version" + 1
                    FROM
                        narrow
                    WHERE
                        wanted."Id" = narrow."Id"
                    RETURNING
                        wanted."Id"
                ), units AS (
                    -- Specials are looked for only where someone asks for them.
                    UPDATE
                        "WorkUnits" AS unit
                    SET
                        "IsMonitored" = TRUE
                    WHERE
                        EXISTS (SELECT 1 FROM widened)
                        AND unit."WorkId" = @WorkId
                        AND NOT unit."IsMonitored"
                        AND (unit."WorkUnitTypeId" = 1 AND unit."Number" > 0
                            OR unit."WorkUnitTypeId" = 2 AND EXISTS (SELECT 1 FROM "WorkUnits" AS season WHERE season."Id" = unit."ParentWorkUnitId" AND season."Number" > 0))
                )
                UPDATE
                    "AcquisitionRequests" AS request
                SET
                    "SetsWholeTarget" = TRUE
                WHERE
                    request."Id" = @Id
                    AND ({{(wasWanted ? "FALSE" : "TRUE")}} OR EXISTS (SELECT 1 FROM widened));
                """;
            sql.Parameters.Add(data);
            await ctx.ExecuteAsyncForAffectedRows(sql, ct);
        }
    }
}
